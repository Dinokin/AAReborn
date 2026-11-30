using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Formats.Reborn;

[Flags]
internal enum AauModuleFaceMask : byte
{
    None = 0,
    MouthLiquid = 1,
    Tears = 2,
    Highlights = 4,
    Glasses = 8,
    All = MouthLiquid | Tears | Highlights | Glasses
}

internal sealed record AauDelayedEventSave(int Seat, Guid CharacterId, uint Deadline, string Label)
{
    internal required int Period { get; init; }
    internal required bool Required { get; init; }
}

internal sealed record AauModuleRuntimeMemberSave(int Seat, int ActionAboutRoom, int? NpcRoomTarget, AauModuleSession.ForcedNpcPlan? ForcedPlan)
{
    internal int[] FaultedAttachments { get; init; } = [];
    internal AauModuleFaceMask FaceOverrides { get; init; }
    internal AauModuleFaceMask FaceShown { get; init; }
    internal byte[] DecalTiers { get; init; } = [];
}

internal sealed record AauModuleWorldSave(double ElapsedMilliseconds, bool? AutoPlayer, AauDelayedEventSave[] DelayedEvents, AauModuleRosterChange[] RosterChanges)
{
    internal AauModuleRuntimeMemberSave[] Members { get; init; } = [];
    internal bool Gust { get; init; }
    internal int? NextEncounterRouteFlags { get; init; }
    internal bool EncounterAiRequested { get; init; }
    internal bool EncounterExitLocked { get; init; } = true;
    internal bool ProtectionOverride { get; init; }
    internal bool ProtectionValue { get; init; }
    internal AauModuleSession.ModuleActorIdentity? PlayerEncounterTarget { get; init; }
}

internal sealed partial record AauModuleSave
{
    private const int GuidBytes = 16;
    private const int DecalRegionCount = 5;
    private const byte MaximumDecalTier = 3;
    private const int MaximumCardBytes = 64 * 1024 * 1024;
    private const int MinimumDelayBytes = 4 * sizeof(int) + GuidBytes + sizeof(byte);
    private const int MinimumRosterChangeBytes = sizeof(int) + 2 * sizeof(byte);
    private const int MinimumRuntimeMemberBytes = 4 * sizeof(int) + 4 * sizeof(byte);

    private enum OptionalBoolean : byte
    {
        Unset = 0,
        Disabled = 1,
        Enabled = 2
    }

    internal bool ValidateWorld(ClassData details)
    {
        if (World is not { } world)
            return true;

        if (world.Members.Length != details.Roster.Count || Members.Keys.Any(MissingMember) || world.Members.Any(MissingRuntimeMember))
            return false;

        foreach (var delayed in world.DelayedEvents)
            if (details.Roster.GetValueOrDefault(delayed.Seat)?.CharacterId != delayed.CharacterId)
                return false;

        return true;

        bool MissingMember(int seat)
        {
            return !details.Roster.ContainsKey(seat);
        }

        bool MissingRuntimeMember(AauModuleRuntimeMemberSave member)
        {
            return !details.Roster.ContainsKey(member.Seat);
        }
    }

    private static AauModuleWorldSave ReadWorld(ref PayloadReader reader)
    {
        double elapsed = reader.Double();
        if (!double.IsFinite(elapsed) || elapsed < 0)
            throw new InvalidDataException("Invalid module world timer.");

        bool? autoPlayer = (OptionalBoolean)reader.Byte() switch
        {
            OptionalBoolean.Unset => null,
            OptionalBoolean.Disabled => false,
            OptionalBoolean.Enabled => true,
            _ => throw new InvalidDataException("Invalid module control override.")
        };
        var events = new AauDelayedEventSave[reader.Count(MinimumDelayBytes)];
        uint lastDeadline = 0;
        foreach (ref var delayed in events.AsSpan())
        {
            delayed = new(ReadSeat(ref reader), reader.Identity(), reader.UInt32(), reader.Text())
            {
                Period = reader.Int32(),
                Required = reader.Boolean()
            };
            if (delayed.Deadline < lastDeadline)
                throw new InvalidDataException("Invalid module timer order.");

            lastDeadline = delayed.Deadline;
        }

        var changes = new AauModuleRosterChange[reader.Count(MinimumRosterChangeBytes)];
        foreach (ref var change in changes.AsSpan())
            change = ReadRosterChange(ref reader);

        var members = new AauModuleRuntimeMemberSave[reader.Count(MinimumRuntimeMemberBytes, ClassData.SeatCount)];
        var seats = new HashSet<int>();
        foreach (ref var member in members.AsSpan())
        {
            member = ReadRuntimeMember(ref reader);
            if (!seats.Add(member.Seat))
                throw new InvalidDataException("Duplicate campus module member.");
        }

        return new(elapsed, autoPlayer, events, changes)
        {
            Members = members,
            Gust = reader.Boolean(),
            NextEncounterRouteFlags = ReadOptionalInt32(ref reader),
            EncounterAiRequested = reader.Boolean(),
            EncounterExitLocked = reader.Boolean(),
            ProtectionOverride = reader.Boolean(),
            ProtectionValue = reader.Boolean(),
            PlayerEncounterTarget = ReadActor(ref reader)
        };
    }

    private static void WriteWorld(BinaryWriter writer, AauModuleWorldSave world)
    {
        writer.Write(world.ElapsedMilliseconds);
        var autoPlayer = world.AutoPlayer switch
        {
            null => OptionalBoolean.Unset,
            false => OptionalBoolean.Disabled,
            true => OptionalBoolean.Enabled
        };
        writer.Write((byte)autoPlayer);
        writer.Write(world.DelayedEvents.Length);
        foreach (var delayed in world.DelayedEvents)
        {
            writer.Write(delayed.Seat);
            WriteIdentity(writer, delayed.CharacterId);
            writer.Write(delayed.Deadline);
            WriteText(writer, delayed.Label);
            writer.Write(delayed.Period);
            writer.Write(delayed.Required);
        }

        writer.Write(world.RosterChanges.Length);
        foreach (var change in world.RosterChanges)
            WriteRosterChange(writer, change);

        writer.Write(world.Members.Length);
        foreach (var member in world.Members)
            WriteRuntimeMember(writer, member);

        writer.Write(world.Gust);
        WriteOptionalInt32(writer, world.NextEncounterRouteFlags);
        writer.Write(world.EncounterAiRequested);
        writer.Write(world.EncounterExitLocked);
        writer.Write(world.ProtectionOverride);
        writer.Write(world.ProtectionValue);
        WriteActor(writer, world.PlayerEncounterTarget);
    }

    private static AauModuleRosterChange ReadRosterChange(ref PayloadReader reader)
    {
        var operation = (AauModuleRosterOperation)reader.Byte();
        int seat = ReadSeat(ref reader);
        Guid? occupant = reader.Boolean() ? reader.Identity() : null;
        return operation switch
        {
            AauModuleRosterOperation.Add => new(operation, seat, occupant, ReadReplacement(ref reader)),
            AauModuleRosterOperation.SelectPlayer when occupant.HasValue => new(operation, seat, occupant, null),
            AauModuleRosterOperation.Kick when occupant.HasValue => new(operation, seat, occupant, null),
            _ => throw new InvalidDataException("Invalid pending module roster change.")
        };
    }

    private static void WriteRosterChange(BinaryWriter writer, AauModuleRosterChange change)
    {
        writer.Write((byte)change.Operation);
        writer.Write(change.Seat);
        writer.Write(change.Occupant.HasValue);
        if (change.Occupant is { } occupant)
            WriteIdentity(writer, occupant);

        if (change.Replacement is not { } replacement)
            return;

        WriteIdentity(writer, replacement.CharacterId);
        WriteText(writer, replacement.CardFilename);
        byte[] card = replacement.ImportedCardData ?? replacement.NativeCard!;
        writer.Write(card.Length);
        writer.Write(card);
    }

    private static RosterMember ReadReplacement(ref PayloadReader reader)
    {
        var identity = reader.Identity();
        string filename = reader.Text();

        return RosterCard.ReadNative(reader.Bytes(MaximumCardBytes), filename).Member with { CharacterId = identity };
    }

    private static AauModuleRuntimeMemberSave ReadRuntimeMember(ref PayloadReader reader)
    {
        int seat = ReadSeat(ref reader);
        int aboutRoom = reader.Int32();
        int? targetRoom = ReadOptionalInt32(ref reader);
        var plan = ReadForcedPlan(ref reader);
        var faulted = new int[reader.Count(sizeof(int), MaximumListEntries)];
        int lastFaulted = -1;
        foreach (ref var index in faulted.AsSpan())
        {
            index = reader.Int32();
            if (index <= lastFaulted)
                throw new InvalidDataException("Invalid saved module attachment.");

            lastFaulted = index;
        }

        var overrides = (AauModuleFaceMask)reader.Byte();
        var shown = (AauModuleFaceMask)reader.Byte();
        var tiers = reader.Bytes(DecalRegionCount).ToArray();
        if (((overrides | shown) & ~AauModuleFaceMask.All) != AauModuleFaceMask.None ||
            tiers.Length is not (0 or DecalRegionCount) || tiers.Any(tier => tier > MaximumDecalTier))
        {
            throw new InvalidDataException("Invalid module appearance state.");
        }

        return new(seat, aboutRoom, targetRoom, plan)
        {
            FaultedAttachments = faulted,
            FaceOverrides = overrides,
            FaceShown = shown,
            DecalTiers = tiers
        };
    }

    private static void WriteRuntimeMember(BinaryWriter writer, AauModuleRuntimeMemberSave member)
    {
        writer.Write(member.Seat);
        writer.Write(member.ActionAboutRoom);
        WriteOptionalInt32(writer, member.NpcRoomTarget);
        WriteForcedPlan(writer, member.ForcedPlan);
        writer.Write(member.FaultedAttachments.Length);
        foreach (int index in member.FaultedAttachments)
            writer.Write(index);

        writer.Write((byte)member.FaceOverrides);
        writer.Write((byte)member.FaceShown);
        writer.Write(member.DecalTiers.Length);
        writer.Write(member.DecalTiers);
    }

    private static AauModuleSession.ForcedNpcPlan? ReadForcedPlan(ref PayloadReader reader)
    {
        if (!reader.Boolean())
            return null;

        int action = reader.Int32();
        int room = reader.Int32();
        var target = ReadActor(ref reader);
        var about = ReadActor(ref reader);

        return new(new(action, target?.Seat, room, about?.Seat), target, about);
    }

    private static void WriteForcedPlan(BinaryWriter writer, AauModuleSession.ForcedNpcPlan? plan)
    {
        writer.Write(plan is not null);
        if (plan is null)
            return;

        writer.Write(plan.Plan.Action);
        writer.Write(plan.Plan.Room);
        WriteActor(writer, plan.Target);
        WriteActor(writer, plan.About);
    }

    private static AauModuleSession.ModuleActorIdentity? ReadActor(ref PayloadReader reader)
    {
        return reader.Boolean() ? new(ReadSeat(ref reader), reader.Identity()) : null;
    }

    private static void WriteActor(BinaryWriter writer, AauModuleSession.ModuleActorIdentity? actor)
    {
        writer.Write(actor.HasValue);
        if (actor is not { } present)
            return;

        writer.Write(present.Seat);
        WriteIdentity(writer, present.CharacterId);
    }

    private static void WriteIdentity(BinaryWriter writer, Guid identity)
    {
        Span<byte> bytes = stackalloc byte[GuidBytes];
        identity.TryWriteBytes(bytes);
        writer.Write(bytes);
    }

    private static int ReadSeat(ref PayloadReader reader)
    {
        int seat = reader.Int32();
        if ((uint)seat >= ClassData.SeatCount)
            throw new InvalidDataException("Invalid module member seat.");

        return seat;
    }

    private static int? ReadOptionalInt32(ref PayloadReader reader)
    {
        return reader.Boolean() ? reader.Int32() : null;
    }

    private static void WriteOptionalInt32(BinaryWriter writer, int? number)
    {
        writer.Write(number.HasValue);
        if (number is { } present)
            writer.Write(present);
    }
}
