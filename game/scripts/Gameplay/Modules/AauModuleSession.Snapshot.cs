using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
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

    private AauModuleRuntimeMemberSave[] CaptureWorldMembers(ClassData details)
    {
        var faulted = new Dictionary<int, HashSet<int>>();
        foreach (var listeners in _subscriptions.Values)
        {
            foreach (var subscription in listeners)
            {
                if (!subscription.Attachment.Faulted)
                    continue;
                if (!faulted.TryGetValue(subscription.Seat, out var indices))
                    faulted.Add(subscription.Seat, indices = []);

                indices.Add(subscription.Attachment.Index);
            }
        }

        var members = new List<AauModuleRuntimeMemberSave>(_memberOrder.Count);
        foreach (int seat in _memberOrder)
        {
            var state = _members[seat];
            var member = details.Roster.GetValueOrDefault(seat);
            if (member?.CharacterId != state.CharacterId)
                continue;

            var visuals = member.ModuleVisuals;
            AauModuleFaceMask overridden = AauModuleFaceMask.None;
            AauModuleFaceMask shown = AauModuleFaceMask.None;
            foreach (var part in FaceParts)
            {
                if (visuals.Override(part).HasValue)
                    overridden |= FaceMask(part);
                if (visuals.Shown(part))
                    shown |= FaceMask(part);
            }

            var decals = visuals.Decals.Snapshot();
            members.Add(new(seat, state.ActionAboutRoom, state.NpcRoomTarget, state.ForcedPlan)
            {
                FaultedAttachments = faulted.GetValueOrDefault(seat)?.Order().ToArray() ?? [],
                FaceOverrides = overridden,
                FaceShown = shown,
                DecalTiers = decals is null ? [] : DecalRegions.Select(region => decals[region]).ToArray()
            });
        }

        return members.ToArray();
    }

    private static void RestoreRuntimeMember(RosterMember member, ModuleMember state, AauModuleRuntimeMemberSave saved)
    {
        state.ActionAboutRoom = saved.ActionAboutRoom;
        state.NpcRoomTarget = saved.NpcRoomTarget;
        state.ForcedPlan = saved.ForcedPlan;

        var visuals = member.ModuleVisuals;
        foreach (var part in FaceParts)
        {
            var mask = FaceMask(part);
            bool shown = (saved.FaceShown & mask) != AauModuleFaceMask.None;
            if ((saved.FaceOverrides & mask) != AauModuleFaceMask.None)
                visuals.Show(part, shown);
            else if (shown)
                visuals.Observe(part, true);
        }

        for (int index = 0; index < saved.DecalTiers.Length; index++)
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
