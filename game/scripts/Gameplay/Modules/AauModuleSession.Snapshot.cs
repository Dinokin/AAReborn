using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Class;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private static readonly ModuleFacePart[] FaceParts = Enum.GetValues<ModuleFacePart>();

    private static readonly CharacterLiquidRegion[] DecalRegions =
    [
        CharacterLiquidRegion.UpperFront,
        CharacterLiquidRegion.UpperBack,
        CharacterLiquidRegion.LowerFront,
        CharacterLiquidRegion.LowerBack,
        CharacterLiquidRegion.Head
    ];

    internal AauModuleSave? Capture(ClassData details, bool includeWorld = false)
    {
        var members = new Dictionary<int, AauModuleMemberSave>();

        foreach ((int seat, ModuleMember member) in _members)
        {
            if (details.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId || !member.HasState)
                continue;

            members.Add(seat, CaptureMemberState(member));
        }

        AauEncounterResume? encounter = CaptureScriptedEncounter();
        AauModuleWorldSave? world = includeWorld ? CaptureWorld(details) : null;

        if (members.Count == 0 && _classStorage.Count == 0 && encounter is null && world is null)
            return null;

        return new AauModuleSave(new Dictionary<string, AauStoredValue>(_classStorage, StringComparer.Ordinal), members)
        {
            Encounter = encounter,
            World = world
        };
    }

    private static AauModuleMemberSave CaptureMemberState(ModuleMember member) => new(new Dictionary<string, AauStoredValue>(member.Storage, StringComparer.Ordinal), new Dictionary<string, AauValue>(member.Globals, StringComparer.Ordinal), member.Style)
    {
        Modifiers = new Dictionary<string, AauValue>(member.Modifiers, StringComparer.Ordinal)
    };

    private AauDelayedEventSave[] CaptureWorldDelays(ClassData details)
    {
        var delayedEvents = new List<AauDelayedEventSave>();

        foreach (DelayedWorldEvent scheduled in _delayedWorldEvents)
        {
            if (details.Roster.GetValueOrDefault(scheduled.Seat)?.CharacterId != scheduled.CharacterId)
                continue;

            delayedEvents.Add(new AauDelayedEventSave(scheduled.Seat, scheduled.CharacterId, scheduled.Deadline, scheduled.Context.Label)
            {
                Period = scheduled.Context.Period,
                Required = scheduled.Context.Required
            });
        }

        return delayedEvents.ToArray();
    }

    private void RestoreWorld(AauModuleWorldSave world)
    {
        _worldMilliseconds = world.ElapsedMilliseconds;
        AutoPlayer = world.AutoPlayer;
        GustEnabled = world.Gust;
        _encounterAiRequested = world.EncounterAiRequested;
        _encounterExitLocked = world.EncounterExitLocked;
        _condomOverride = world.ProtectionOverride;
        _condomValue = world.ProtectionValue;
        _playerEncounterTarget = world.PlayerEncounterTarget;

        foreach (AauDelayedEventSave delayed in world.DelayedEvents)
            _delayedWorldEvents.AddLast(new DelayedWorldEvent(delayed.Seat, delayed.CharacterId, delayed.Deadline, new DelayContext(delayed.Label, delayed.Period, delayed.Required)));

        _game.RestoreModuleRosterChanges(world.RosterChanges);
    }

    private AauModuleWorldSave CaptureWorld(ClassData details) => new(_worldMilliseconds, AutoPlayer, CaptureWorldDelays(details), _game.CaptureModuleRosterChanges())
    {
        Members = CaptureWorldMembers(details),
        Gust = GustEnabled,
        EncounterAiRequested = _encounterAiRequested,
        EncounterExitLocked = _encounterExitLocked,
        ProtectionOverride = _condomOverride,
        ProtectionValue = _condomValue,
        PlayerEncounterTarget = _playerEncounterTarget
    };

    private AauModuleRuntimeMemberSave[] CaptureWorldMembers(ClassData details)
    {
        var faulted = new Dictionary<int, HashSet<int>>();

        foreach (List<Subscription> listeners in _subscriptions.Values)
        {
            foreach (Subscription subscription in listeners)
            {
                if (!subscription.Attachment.Faulted)
                    continue;

                if (!faulted.TryGetValue(subscription.Seat, out HashSet<int>? indices))
                    faulted.Add(subscription.Seat, indices = []);

                indices.Add(subscription.Attachment.Index);
            }
        }

        var members = new List<AauModuleRuntimeMemberSave>(_memberOrder.Count);

        foreach (int seat in _memberOrder)
        {
            ModuleMember state = _members[seat];
            RosterMember? member = details.Roster.GetValueOrDefault(seat);

            if (member?.CharacterId != state.CharacterId)
                continue;

            CharacterModuleVisuals visuals = member.ModuleVisuals;
            AauModuleFaceMask overridden = AauModuleFaceMask.None;
            AauModuleFaceMask shown = AauModuleFaceMask.None;

            foreach (ModuleFacePart part in FaceParts)
            {
                AauModuleFaceMask mask = FaceMask(part);

                if (visuals.Override(part).HasValue)
                    overridden |= mask;

                if (visuals.Shown(part))
                    shown |= mask;
            }

            members.Add(new AauModuleRuntimeMemberSave(seat, state.ActionAboutRoom, state.NpcRoomTarget, state.ForcedPlan)
            {
                FaultedAttachments = faulted.GetValueOrDefault(seat)?.Order().ToArray() ?? [],
                FaceOverrides = overridden,
                FaceShown = shown,
                DecalTiers = visuals.Decals.HasDecals ? Array.ConvertAll(DecalRegions, region => visuals.Decals[region]) : []
            });
        }

        return members.ToArray();
    }

    private static void RestoreRuntimeMember(RosterMember member, ModuleMember state, AauModuleRuntimeMemberSave saved)
    {
        state.ActionAboutRoom = saved.ActionAboutRoom;
        state.NpcRoomTarget = saved.NpcRoomTarget;
        state.ForcedPlan = saved.ForcedPlan;

        CharacterModuleVisuals visuals = member.ModuleVisuals;

        foreach (ModuleFacePart part in FaceParts)
        {
            AauModuleFaceMask mask = FaceMask(part);
            bool shown = (saved.FaceShown & mask) != AauModuleFaceMask.None;

            if ((saved.FaceOverrides & mask) != AauModuleFaceMask.None)
                visuals.Show(part, shown);
            else if (shown)
                visuals.Observe(part, true);
        }

        for (var index = 0; index < saved.DecalTiers.Length; index++)
            visuals.Decals.SetTier(DecalRegions[index], saved.DecalTiers[index]);
    }

    private static AauModuleFaceMask FaceMask(ModuleFacePart part)
    {
        return part switch
        {
            ModuleFacePart.MouthLiquid => AauModuleFaceMask.MouthLiquid,
            ModuleFacePart.Tears => AauModuleFaceMask.Tears,
            ModuleFacePart.Highlights => AauModuleFaceMask.Highlights,
            ModuleFacePart.Glasses => AauModuleFaceMask.Glasses,
            _ => throw new ArgumentOutOfRangeException(nameof(part))
        };
    }
}