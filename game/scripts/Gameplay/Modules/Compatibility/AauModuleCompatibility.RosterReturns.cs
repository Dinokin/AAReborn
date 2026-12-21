using System.Security.Cryptography;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Campus;
using ModuleMember = AAReborn.Gameplay.Modules.AauModuleSession.ModuleMember;

namespace AAReborn.Gameplay.Modules.Compatibility;

internal sealed record AauRosterReturnCard(Guid CharacterId, string FileName, bool Female, string SourceFingerprint);

internal sealed partial class AauModuleCompatibility
{
    private const string ReturnCountKey = "UndyingCount";
    internal const string RosterReturnsStorageKey = "\0AAReborn.RosterReturns";
    private const string SourceFingerprintKey = "\0AAReborn.SourceCard";

    private IReadOnlyList<AauStoredValue> PendingRosterReturns => _classStorage.GetValueOrDefault(RosterReturnsStorageKey).List ?? [];

    internal void CaptureRosterReturn(int seat, ModuleMember departing, int previous)
    {
        // The supplemental companion's queue is written by the trigger before its card is removed.
        for (int index = LegacyReturnCount(); index > previous; index--)
        {
            if (_classStorage.GetValueOrDefault(FormattableString.Invariant($"UndyingSeat{index}")) is not { Type: AauValueKind.Integer } queuedSeat || queuedSeat.Integer != seat || _classStorage.GetValueOrDefault(FormattableString.Invariant($"UndyingFileName{index}")) is not { Type: AauValueKind.String, String.Length: > 0 } file || _classStorage.GetValueOrDefault(FormattableString.Invariant($"UndyingGender{index}")) is not { Type: AauValueKind.Integer } gender)
                continue;

            QueueRosterReturn(seat, departing, file.String, gender.Integer != 0);

            break;
        }
    }

    private void QueueRosterReturn(int seat, ModuleMember departing, string fileName, bool female)
    {
        var queue = PendingRosterReturns.Where(entry => !IsRosterReturnForSeat(entry, seat)).ToList();

        queue.Add(new AauStoredValue(new Dictionary<string, AauStoredValue>(StringComparer.Ordinal)
        {
            ["seat"] = new AauValue(seat),
            ["character"] = new AauValue(departing.CharacterId.ToString("N")),
            ["file"] = new AauValue(fileName),
            ["female"] = new AauValue(female),
            ["storage"] = new(new Dictionary<string, AauStoredValue>(departing.Storage, StringComparer.Ordinal)),
            ["globals"] = new(AauModuleSession.StoreScalars(departing.Globals)),
            ["modifiers"] = new(AauModuleSession.StoreScalars(departing.Modifiers)),
            ["style"] = new AauValue(departing.Style)
        }));

        _classStorage[RosterReturnsStorageKey] = new AauStoredValue(queue);
    }

    private static bool IsRosterReturnForSeat(AauStoredValue stored, int seat) => stored.Field("seat") is { Type: AauValueKind.Integer } owner && owner.Integer == seat;

    private static QueuedRosterReturn? ReadRosterReturn(AauStoredValue stored)
    {
        if (stored.Field("seat") is not { Type: AauValueKind.Integer } seat ||
            (uint)seat.Integer >= GameSession.SeatCount ||
            !Guid.TryParseExact(stored.Field("character").String, "N", out Guid identity) ||
            stored.Field("file") is not { Type: AauValueKind.String, String.Length: > 0 } file ||
            stored.Field("female") is not { Type: AauValueKind.Boolean } female ||
            stored.Field("style") is not { Type: AauValueKind.Integer } style ||
            stored.Field("storage").Table is not { } cardStorage ||
            stored.Field("globals").Table is not { } globals ||
            stored.Field("modifiers").Table is not { } modifiers)
            return null;

        var card = new AauRosterReturnCard(identity, file.String, female.Boolean, cardStorage.GetValueOrDefault(SourceFingerprintKey).String);

        return new QueuedRosterReturn(seat.Integer, card, style.Integer, cardStorage, globals, modifiers);
    }

    internal AauModuleMemberSave? TakeRosterReturn(int seat, Guid characterId)
    {
        foreach (AauStoredValue stored in PendingRosterReturns)
        {
            if (!IsRosterReturnForSeat(stored, seat) || ReadRosterReturn(stored) is not { } queued || queued.Card.CharacterId != characterId)
                continue;

            AauStoredValue[] remaining = PendingRosterReturns.Where(entry => !IsRosterReturnForSeat(entry, seat)).ToArray();

            if (remaining.Length == 0)
                _classStorage.Remove(RosterReturnsStorageKey);
            else
                _classStorage[RosterReturnsStorageKey] = new AauStoredValue(remaining);

            return new AauModuleMemberSave(queued.Storage, ReadScalars(queued.Globals), queued.Style)
            {
                Modifiers = ReadScalars(queued.Modifiers)
            };
        }

        return null;
    }

    private static Dictionary<string, AauValue> ReadScalars(IReadOnlyDictionary<string, AauStoredValue> table)
    {
        var scalars = new Dictionary<string, AauValue>(StringComparer.Ordinal);

        foreach ((string key, AauStoredValue stored) in table)
        {
            if (stored.List is null && stored.Table is null)
                scalars.Add(key, stored.Scalar);
        }

        return scalars;
    }

    internal int LegacyReturnCount() => _classStorage.GetValueOrDefault(ReturnCountKey) is { Type: AauValueKind.Integer } count ? Math.Clamp(count.Integer, 0, GameSession.SeatCount) : 0;

    internal static void StoreSourceFingerprint(ModuleMember member, ReadOnlySpan<byte> nativeCard)
    {
        member.Store(SourceFingerprintKey, new AauValue(SourceCardFingerprint(nativeCard)));
    }

    internal static string SourceCardFingerprint(ReadOnlySpan<byte> nativeCard) => Convert.ToHexString(SHA256.HashData(nativeCard));

    internal void RestoreRosterReturns(int period, AauModuleSession session)
    {
        IReadOnlyList<AauStoredValue> pending = PendingRosterReturns;

        if (session.IsClosed || period != (int)CampusPeriod.Home || pending.Count == 0)
            return;

        _classStorage[ReturnCountKey] = new AauValue(0);

        // DEVIATION: original trusts the filename and clears the request after one attempt; now require the original card and keep failed requests. Reason: preserve the saved state across missing files and occupied seats.
        foreach (AauStoredValue stored in pending)
        {
            if (session.IsClosed)
                return;

            if (ReadRosterReturn(stored) is { } returning)
                _game.RestoreModuleMember(returning.Seat, returning.Card);
        }
    }

    internal void ClearRosterReturns()
    {
        _classStorage.Remove(RosterReturnsStorageKey);
    }

    private sealed record QueuedRosterReturn(int Seat, AauRosterReturnCard Card, int Style, IReadOnlyDictionary<string, AauStoredValue> Storage, IReadOnlyDictionary<string, AauStoredValue> Globals, IReadOnlyDictionary<string, AauStoredValue> Modifiers);
}