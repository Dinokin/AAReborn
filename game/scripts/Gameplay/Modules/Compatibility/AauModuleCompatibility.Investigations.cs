using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;
using Invocation = AAReborn.Gameplay.Modules.AauModuleSession.Invocation;
using ModuleMember = AAReborn.Gameplay.Modules.AauModuleSession.ModuleMember;

namespace AAReborn.Gameplay.Modules.Compatibility;

internal sealed partial class AauModuleCompatibility
{
    private const string InvestigatorFlag = "Detective";
    private const string AssignedInvestigation = "Murder Case";
    private const string LatestInvestigation = "Latest murder case";
    private const string LatestVictimSeat = "Latest murdered seat";
    private const string ClosedInvestigation = "CLOSED";
    private const string ColdInvestigation = "COLD";

    internal void RecordInvestigationRemoval(CampusSpecialRemoval removal, Guid departingId)
    {
        if (removal.Attack is not { } attack || !_members.Values.Any(IsInvestigator))
            return;

        CampusSpecialAttackRequest request = attack.Request;
        Guid attackedId = removal.Seat == request.Recipient ? attack.RecipientId : attack.InitiatorId;

        if (departingId != attackedId)
            return;

        // DEVIATION: original infers the aggressor from its last observed action; now use the resolved attack and card identities. Reason: removal follows the end of the contact routine.
        if (removal.Seat != request.Recipient || _game.ModuleMemberAt(request.Initiator)?.CharacterId != attack.InitiatorId)
        {
            _classStorage[LatestInvestigation] = new AauValue(ClosedInvestigation);

            return;
        }

        var investigation = $"{SnapshotTargetKey(removal.Seat)}'s murder case";

        if (_classStorage.GetValueOrDefault(LatestInvestigation).String == investigation && _classStorage.ContainsKey(investigation))
            return;

        _classStorage[investigation] = CaptureInvestigation(request);
        _classStorage[LatestInvestigation] = new AauValue(investigation);
        _classStorage[LatestVictimSeat] = new AauValue(removal.Seat);
    }

    private AauStoredValue CaptureInvestigation(CampusSpecialAttackRequest attack)
    {
        var seats = new Dictionary<int, string>();

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (SnapshotTargetKey(seat) is { } key)
                seats.Add(seat, key);
        }

        var members = new AauStoredValue[GameSession.SeatCount];
        CampusSocialState social = _game.Social;

        foreach ((int seat, string key) in seats)
        {
            CampusAiActivity activity = social.AiActivity(seat);
            bool attacker = seat == attack.Initiator;
            var relationships = new AauStoredValue[GameSession.SeatCount];

            foreach (int target in seats.Keys)
            {
                if (target != seat)
                    relationships[target] = new AauStoredValue([
                        AauModuleSession.ReadDirectedRelationshipPoints(social, new CampusDirectedPair(seat, target)).ToStoredValue(),
                        new AauValue(social.HasLover(seat, target))
                    ]);
            }

            members[seat] = new AauStoredValue(new Dictionary<string, AauStoredValue>(StringComparer.Ordinal)
            {
                ["card"] = new AauValue(key),
                ["room"] = new AauValue(activity.RoomId ?? _currentRoom(seat)),
                ["action"] = new AauValue(attacker ? (int)attack.Action : activity.ActionId),
                ["movement"] = new AauValue(attacker ? (int)CampusAiState.Executing : activity.AiState),
                ["target"] = new AauValue(attacker ? attack.Recipient : activity.ControllerTargetSeat ?? AauModuleSession.NoSeat),
                ["relationships"] = new(relationships)
            });
        }

        return new AauStoredValue(new Dictionary<string, AauStoredValue>(StringComparer.Ordinal)
        {
            ["victim"] = new AauValue(attack.Recipient),
            ["culprit"] = new AauValue(attack.Initiator),
            ["members"] = new(members)
        });
    }

    private static bool IsInvestigator(ModuleMember member) => member.Storage.GetValueOrDefault(InvestigatorFlag) is { Type: AauValueKind.Boolean, Boolean: true };

    private InvestigationHeader? InvestigationHeaderFor(string name)
    {
        AauStoredValue stored = _classStorage.GetValueOrDefault(name);

        if (stored.Field("victim") is not { Type: AauValueKind.Integer } victim || stored.Field("culprit") is not { Type: AauValueKind.Integer } culprit || victim.Integer == culprit.Integer || (uint)victim.Integer >= GameSession.SeatCount || (uint)culprit.Integer >= GameSession.SeatCount || stored.Field("members").List is not { Count: GameSession.SeatCount } rows)
            return null;

        return ReadInvestigationMember(rows[victim.Integer]) is not null && ReadInvestigationMember(rows[culprit.Integer]) is not null ? new InvestigationHeader(victim.Integer, culprit.Integer, rows) : null;
    }

    private Investigation? ReadInvestigation(string name, int witness)
    {
        if (InvestigationHeaderFor(name) is not { } header || (uint)witness >= header.Members.Count || ReadInvestigationMember(header.Members[witness]) is not { } subject || subject.NativeKey != SnapshotTargetKey(witness))
            return null;

        var members = new Dictionary<int, InvestigationMember>();

        for (var seat = 0; seat < header.Members.Count; seat++)
        {
            if (ReadInvestigationMember(header.Members[seat]) is { } member)
                members.Add(seat, member);
        }

        return new Investigation(header.Victim, header.Culprit, members);
    }

    private static InvestigationMember? ReadInvestigationMember(AauStoredValue stored)
    {
        if (stored.Field("card") is not { Type: AauValueKind.String } card || stored.Field("room") is not { Type: AauValueKind.Integer } room || stored.Field("action") is not { Type: AauValueKind.Integer } action || stored.Field("movement") is not { Type: AauValueKind.Integer } || stored.Field("target") is not { Type: AauValueKind.Integer } target || stored.Field("relationships").List is not { Count: GameSession.SeatCount } rows)
            return null;

        return new InvestigationMember(card.String, new InvestigationActivity(room.Integer, (CampusAction)action.Integer, target.Integer == AauModuleSession.NoSeat ? null : target.Integer), rows);
    }

    private static InvestigationRelationship RelationshipAt(InvestigationMember member, int seat)
    {
        if ((uint)seat < member.Relationships.Count && member.Relationships[seat].List is [var points, { Type: AauValueKind.Boolean } lovers] && AauRelationshipPoints.FromStoredValue(points) is { } saved)
            return new InvestigationRelationship(saved, lovers.Boolean);

        return default;
    }

    internal void CheckInvestigationsForPeriod()
    {
        string latest = _classStorage.GetValueOrDefault(LatestInvestigation).String;

        if (InvestigationHeaderFor(latest) is { } current && (SnapshotTargetKey(current.Victim) == current.Members[current.Victim].Field("card").String || SnapshotTargetKey(current.Culprit) != current.Members[current.Culprit].Field("card").String))
            CloseInvestigation(latest);

        foreach (ModuleMember member in _members.Values)
        {
            string assigned = member.Storage.GetValueOrDefault(AssignedInvestigation).String;

            if (IsInvestigator(member) && InvestigationHeaderFor(assigned) is { } investigation && _game.ModuleMemberAt(investigation.Culprit) is null)
                member.Store(AssignedInvestigation, new AauValue(ColdInvestigation));
        }
    }

    private void CloseInvestigation(string name)
    {
        _classStorage.Remove(name);
        _classStorage[LatestInvestigation] = new AauValue(ClosedInvestigation);
    }

    private void CloseInvestigationFromCall(Invocation invocation, string[] arguments)
    {
        if (arguments.Length == 0 || arguments[0].Length == 0)
            return;

        if (SupplementalInteger(arguments, 1) is int detective)
            invocation.WriteCard([
                new AauValue(detective),
                new AauValue(AssignedInvestigation),
                new AauValue(ClosedInvestigation)
            ]);

        CloseInvestigation(arguments[0]);
    }

    private sealed record Investigation(int Victim, int Culprit, Dictionary<int, InvestigationMember> Members);
    private readonly record struct InvestigationActivity(int Room, CampusAction Action, int? Target);
    private sealed record InvestigationHeader(int Victim, int Culprit, IReadOnlyList<AauStoredValue> Members);
    private sealed record InvestigationMember(string NativeKey, InvestigationActivity Activity, IReadOnlyList<AauStoredValue> Relationships);
    private readonly record struct InvestigationRelationship(AauRelationshipPoints Points, bool Lovers);
}