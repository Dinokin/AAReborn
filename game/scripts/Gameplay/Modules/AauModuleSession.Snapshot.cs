using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Class;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private static readonly ModuleFacePart[] FaceParts = Enum.GetValues<ModuleFacePart>();

    private static readonly CharacterLiquidRegion[] DecalRegions = [CharacterLiquidRegion.UpperFront, CharacterLiquidRegion.UpperBack, CharacterLiquidRegion.LowerFront, CharacterLiquidRegion.LowerBack, CharacterLiquidRegion.Head];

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