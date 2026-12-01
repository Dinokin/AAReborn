using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed partial class EncounterClothing : Node
{
    internal readonly record struct Footwear(int Socks, int Shoes);
    internal readonly record struct Target(Node3D Model, CharacterRig Rig);
    internal sealed record Garment(MeshInstance3D[] Meshes, BpsModel? Physics = null);
    internal readonly record struct Selection(Footwear Legs, int Skirt);

    internal sealed record Change(Selection Selection, Garment Legs, Garment Skirt, Target? Staging);

    private readonly Dictionary<Footwear, Garment> _legs = [];
    private readonly Dictionary<int, Garment> _skirts = [];
    private Node3D? _storage;
    private Selection _active;

    internal CharacterRig Rig { get; set; } = null!;
    internal int BaseBoneCount { get; init; }
    internal Node[] BodyNodes { get; init; } = [];
    internal Footwear Defaults { get; init; }
    internal int SkirtLength { get; init; }
    internal bool HasSkirt { get; init; }
    internal Func<Target, Footwear, Garment> BuildLegs { get; init; } = null!;
    internal Func<Target, int, Garment> BuildSkirt { get; init; } = null!;
    internal Action? ReleaseBodyAssets { private get; init; }

    private Selection Select(CharacterModel.EncounterOutfit outfit)
    {
        var legs = new Footwear(outfit.Socks ?? Defaults.Socks, outfit.Shoes ?? Defaults.Shoes);
        var skirt = !HasSkirt || outfit.HideSkirt ? -1 : outfit.LiftSkirt ? CharacterModel.MaximumSkirtLength : Math.Clamp(outfit.SkirtBranch ?? SkirtLength, 0, CharacterModel.MaximumSkirtLength);

        return new(legs, skirt);
    }

    internal void Initialize(Target target, CharacterModel.EncounterOutfit outfit, CharacterPhysics physics)
    {
        _active = Select(outfit);
        _legs.Add(_active.Legs, BuildLegs(target, _active.Legs));
        var skirt = _active.Skirt < 0 ? new Garment([]) : BuildSkirt(target, _active.Skirt);
        _skirts.Add(_active.Skirt, skirt);
        physics.AddAccessoryCarrier(Rig, skirt.Physics, true, true);
    }

    internal Change Prepare(CharacterModel.EncounterOutfit outfit)
    {
        var selection = Select(outfit);
        _legs.TryGetValue(selection.Legs, out var legs);
        _skirts.TryGetValue(selection.Skirt, out var skirt);
        if (skirt is null && selection.Skirt < 0)
            skirt = new([]);

        if (legs is not null && skirt is not null)
            return new(selection, legs, skirt, null);

        var detached = new Node3D();
        try
        {
            var stagedRig = new CharacterRig(detached, "BodyRig");
            stagedRig.CopyLayout(Rig, 0);
            var target = new Target(detached, stagedRig);
            return new(selection, legs ?? BuildLegs(target, selection.Legs), skirt ?? BuildSkirt(target, selection.Skirt), target);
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
        var oldCarrier = _skirts[_active.Skirt].Physics;
        var carrierChanged = (oldCarrier is null) != (change.Skirt.Physics is null);
        if (change.Staging is { } stage)
            Rig.CopyLayout(stage.Rig, Rig.Skeleton.GetBoneCount());

        if (_active.Legs != change.Selection.Legs)
        {
            Store(_legs[_active.Legs]);
            Install(change.Legs, model, GetIndex() + 1);
            _legs[change.Selection.Legs] = change.Legs;
        }

        if (_active.Skirt != change.Selection.Skirt)
        {
            Store(_skirts[_active.Skirt]);
            Install(change.Skirt, model, GetIndex() + 1 + change.Legs.Meshes.Length);
            _skirts[change.Selection.Skirt] = change.Skirt;
            if (carrierChanged)
                physics.ReplaceEncounterSkirt(Rig, change.Skirt.Physics);
        }

        _active = change.Selection;
        change.Staging?.Model.Free();
        return carrierChanged;
    }

    private void Store(Garment garment)
    {
        foreach (var mesh in garment.Meshes)
            mesh.Reparent(_storage ??= new Node3D(), false);
    }

    private static void Install(Garment garment, Node3D model, int index)
    {
        foreach (var mesh in garment.Meshes)
        {
            mesh.Reparent(model, false);
            model.MoveChild(mesh, index++);
        }
    }

    internal void ReplaceBody(EncounterClothing next, CharacterPhysics physics)
    {
        var model = (Node3D)GetParent();
        var bodyIndex = BodyNodes.Length > 0 ? BodyNodes[0].GetIndex() : GetIndex();
        Store(_legs[_active.Legs]);
        Store(_skirts[_active.Skirt]);
        foreach (var node in BodyNodes)
            node.Free();

        // The staged skins and spring chains use the staged skeleton's exact bone order.
        physics.ReplaceEncounterSkirt(Rig, next._skirts[next._active.Skirt].Physics);
        physics.ForgetSkirtPose();
        Rig.CopyLayout(next.Rig, 0);
        next.Rig = Rig;
        foreach (var node in next.BodyNodes)
        {
            if (node is CharacterChestPhysics chest)
                chest.BindSkeleton(Rig.Skeleton);
            else if (node is CharacterGlutePhysics glute)
                glute.BindSkeleton(Rig.Skeleton);

            node.Reparent(model, false);
            model.MoveChild(node, bodyIndex++);
        }

        next.Reparent(model, false);
        model.MoveChild(next, bodyIndex++);
        var legs = next._legs[next._active.Legs];
        Install(legs, model, bodyIndex);
        Install(next._skirts[next._active.Skirt], model, bodyIndex + legs.Meshes.Length);
        model.SetMeta("encounter_skirt_available", next.HasSkirt);
        ReleaseBodyAssets?.Invoke();
        Free();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete)
            _storage?.Free();
    }
}
