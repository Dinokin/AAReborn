using AAReborn.Characters.Appearance;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Physics;
using Godot;
using CharacterDisplaySettings = AAReborn.Rendering.Characters.Shared.Materials.CharacterDisplaySettings;
using CharacterLighting = AAReborn.Rendering.Characters.Shared.Materials.CharacterLighting;
using CharacterPhysics = AAReborn.Rendering.Characters.Shared.Physics.CharacterPhysics;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;
using CharacterSkinLiquidTextures = AAReborn.Rendering.Characters.Shared.Materials.CharacterSkinLiquidTextures;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed partial class EncounterClothing : Node
{
    internal const int HiddenSkirt = -1;
    private const int DefaultSkirtLength = -2;

    private readonly Dictionary<Footwear, Garment> _legs = [];
    private readonly Dictionary<int, Garment> _skirts = [];
    private Selection _active;
    private Node3D? _storage;

    internal FootwearState CurrentFootwear => ReadFootwear(_active.Legs);
    internal required Func<Footwear, FootwearState> ReadFootwear { private get; init; }

    internal CharacterRig Rig { get; set; } = null!;
    internal int BaseBoneCount { get; init; }
    internal required Dictionary<string, Transform3D> BasePose { get; init; }
    internal Dictionary<string, Transform3D>? RestPose { get; init; }
    internal CharacterSkinLiquidTextures? SkinLiquid { get; init; }
    internal Node[] BodyNodes { get; init; } = [];
    internal bool HasSkirt { get; init; }
    internal Func<Target, Footwear, Garment> BuildLegs { get; init; } = null!;
    internal Func<Target, int, Garment> BuildSkirt { get; init; } = null!;
    internal Action? ReleaseBodyAssets { private get; init; }

    internal bool Matches(CharacterModel.EncounterOutfit outfit) => _active == Select(outfit);

    private Selection Select(CharacterModel.EncounterOutfit outfit)
    {
        var legs = new Footwear(outfit.Socks, outfit.Shoes, outfit.CampusBarefoot);

        int skirt = outfit switch
        {
            _ when !HasSkirt || outfit.HideSkirt => HiddenSkirt,
            { LiftSkirt: true } => CharacterModel.MaximumSkirtLength,
            { SkirtBranch: { } branch } => Math.Clamp(branch, 0, CharacterModel.MaximumSkirtLength),
            _ => DefaultSkirtLength
        };

        return new Selection(legs, skirt);
    }

    internal void Initialize(Target target, CharacterModel.EncounterOutfit outfit, CharacterPhysics physics)
    {
        _active = Select(outfit);
        _legs.Add(_active.Legs, BuildLegs(target, _active.Legs));
        Garment skirt = _active.Skirt == HiddenSkirt ? new Garment([]) : BuildSkirt(target, _active.Skirt);
        _skirts.Add(_active.Skirt, skirt);
        physics.Cloth?.SetSkirt(skirt.Meshes, skirt.Raised);
    }

    internal Change Prepare(CharacterModel.EncounterOutfit outfit)
    {
        Selection selection = Select(outfit);
        _legs.TryGetValue(selection.Legs, out Garment? legs);
        _skirts.TryGetValue(selection.Skirt, out Garment? skirt);

        if (skirt is null && selection.Skirt == HiddenSkirt)
            skirt = new Garment([]);

        if (legs is not null && skirt is not null)
            return new Change(selection, legs, skirt, null);

        var detached = new Node3D();

        try
        {
            var stagedRig = new CharacterRig(detached, "BodyRig");
            stagedRig.CopyLayout(Rig, 0);
            var target = new Target(detached, stagedRig);

            return new Change(selection, legs ?? BuildLegs(target, selection.Legs), skirt ?? BuildSkirt(target, selection.Skirt), target);
        }
        catch
        {
            detached.Free();

            throw;
        }
    }

    internal bool Apply(Change change, CharacterPhysics physics)
    {
        var model = (Node3D)GetParent();
        bool skirtChanged = _active.Skirt != change.Selection.Skirt;

        if (change.Staging is { } stage)
        {
            int boneCount = Rig.Skeleton.GetBoneCount();

            if (stage.Rig.Skeleton.GetBoneCount() > boneCount)
                CopyOutfitLayout(Rig, stage.Rig, boneCount, physics.Hair);
        }

        if (_active.Legs != change.Selection.Legs)
        {
            Store(_legs[_active.Legs]);
            Install(change.Legs, model, GetIndex() + 1);
            _legs[change.Selection.Legs] = change.Legs;
        }

        if (skirtChanged)
        {
            Store(_skirts[_active.Skirt]);
            Install(change.Skirt, model, GetIndex() + 1 + change.Legs.Meshes.Length);
            _skirts[change.Selection.Skirt] = change.Skirt;

            physics.Cloth?.SetSkirt(change.Skirt.Meshes, change.Skirt.Raised);
        }

        _active = change.Selection;
        change.Staging?.Model.Free();

        return skirtChanged;
    }

    internal static void RefreshMeshes(Node3D model)
    {
        model.GetNodeOrNull<CharacterShadows>("CharacterShadows")?.RefreshClothing();
        CharacterLighting.ForModel(model)?.Refresh();
        CharacterDisplaySettings.RefreshMeshes(model);
    }

    private void Store(Garment garment)
    {
        foreach (MeshInstance3D mesh in garment.Meshes)
            mesh.Reparent(_storage ??= new Node3D(), false);
    }

    private static void Install(Garment garment, Node3D model, int index)
    {
        foreach (MeshInstance3D mesh in garment.Meshes)
        {
            mesh.Reparent(model, false);
            model.MoveChild(mesh, index++);
        }
    }

    internal static void CopyOutfitLayout(CharacterRig current, CharacterRig incoming, int firstBone, JoltHair hair)
    {
        bool keepHair = hair.MatchesOutfit(incoming.Skeleton, firstBone == 0 ? current.SharedBoneCount : firstBone);
        current.CopyLayout(incoming, firstBone);

        if (keepHair)
            hair.AcceptBodyLayout();
    }

    internal void ReplaceBody(EncounterClothing next, CharacterPhysics physics, bool preservePhysics, bool reuseRig)
    {
        var model = (Node3D)GetParent();
        int bodyIndex = BodyNodes.Length > 0 ? BodyNodes[0].GetIndex() : GetIndex();
        Store(_legs[_active.Legs]);
        Store(_skirts[_active.Skirt]);

        foreach (Node node in BodyNodes)
            node.Free();

        // The staged skins use the staged skeleton's exact bone order.
        if (!reuseRig)
        {
            if (preservePhysics)
            {
                CopyOutfitLayout(Rig, next.Rig, 0, physics.Hair);
            }
            else
            {
                Rig.CopyLayout(next.Rig, 0);
                physics.Refit();
            }
        }

        next.Rig = Rig;
        Garment skirt = next._skirts[next._active.Skirt];
        physics.Cloth?.SetSkirt(skirt.Meshes, skirt.Raised);

        foreach (Node node in next.BodyNodes)
        {
            node.Reparent(model, false);
            model.MoveChild(node, bodyIndex++);
        }

        next.Reparent(model, false);
        model.MoveChild(next, bodyIndex++);
        Garment legs = next._legs[next._active.Legs];
        Install(legs, model, bodyIndex);
        Install(skirt, model, bodyIndex + legs.Meshes.Length);
        model.SetMeta("encounter_skirt_available", next.HasSkirt);
        ReleaseBodyAssets?.Invoke();
        Free();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete)
            _storage?.Free();
    }

    internal readonly record struct Footwear(int? Socks, int? Shoes, bool CampusBarefoot = false)
    {
        internal int ResolveSocks(int outfitSocks)
        {
            if (CampusBarefoot)
                return outfitSocks == OriginalLegSelection.IntegratedSockSelection ? outfitSocks : 0;

            return Socks ?? outfitSocks;
        }
    }

    internal readonly record struct FootwearState(bool Socks, bool Shoes, bool SocksChanged);

    internal readonly record struct Target(Node3D Model, CharacterRig Rig);

    internal sealed record Garment(MeshInstance3D[] Meshes, bool Raised = false);

    internal readonly record struct Selection(Footwear Legs, int Skirt);

    internal sealed record Change(Selection Selection, Garment Legs, Garment Skirt, Target? Staging);
}