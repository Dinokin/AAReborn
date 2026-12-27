using AAReborn.Characters.Creator;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Objects;
using AAReborn.Storage.Cards;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserStage<T> where T : PoserInstance
{
    private const int CreatorLightingProfile = 0;
    internal readonly List<T> Characters = [];
    internal readonly PoserHierarchy Hierarchy = new();
    internal readonly Dictionary<Guid, T> Items = [];
    internal readonly List<PoserOutfit> Outfits = [];
    internal readonly Dictionary<Node, T> Owners = [];

    internal readonly SubViewport View = new()
    {
        World3D = new World3D(),
        Name = "Stage"
    };

    private CharacterLightingBinding? _characterLighting;

    internal Node3D AddPivot(PoserInstance? parent, PoserItem item)
    {
        var pivot = new Node3D
        {
            Visible = !item.Hidden
        };

        PivotParent(parent, item).AddChild(pivot);

        return pivot;
    }

    internal void Track(T entry, PoserInstance? parent, int index)
    {
        (parent ?? Hierarchy).Insert(entry, index);
        Items.Add(entry.Item.Id, entry);

        if (entry.Item.Kind == PoserItemKind.Character)
            Characters.Add(entry);
    }

    internal void Forget(T entry)
    {
        RemoveProp(entry);

        if (entry.Item.Kind == PoserItemKind.Character)
            Characters.Remove(entry);

        if (entry.Visual is { } visual)
            Owners.Remove(visual);

        Items.Remove(entry.Item.Id);
    }

    internal static void ReleasePivot(PoserInstance entry)
    {
        Node parent = entry.Pivot.GetParent();
        parent.RemoveChild(entry.Pivot);
        ReleaseMount(parent);
        entry.Pivot.QueueFree();
    }

    internal PoserCharacter BuildCharacter(PoserItem item, CreatorDocument? document = null)
    {
        if (_characterLighting is null)
        {
            var profile = CharacterLightingState.Load(CreatorLightingProfile);
            _characterLighting = new CharacterLightingBinding(profile, profile);
        }

        return PoserCharacter.Create(document ?? CreatorCardFile.LoadForEditor(item.Source), item, _characterLighting, item.CustomSlot < 0 ? null : Outfits[item.CustomSlot]);
    }

    private Node PivotParent(PoserInstance? parent, PoserItem item)
    {
        if (item.ParentBone.Length == 0 || parent?.Visual is not PoserCharacter actor || actor.Rig.FindBone(item.ParentBone) < 0)
            return (Node?)parent?.Pivot ?? View;

        var mount = new CharacterMount
        {
            BoneName = item.ParentBone
        };

        actor.Rig.AddChild(mount);

        return mount;
    }

    private static void ReleaseMount(Node parent)
    {
        if (parent is CharacterMount)
            parent.QueueFree();
    }

    internal void ReparentPivot(PoserInstance entry, PoserInstance? parent)
    {
        Node previous = entry.Pivot.GetParent();
        Node next = PivotParent(parent, entry.Item);

        if (previous == next)
            return;

        entry.Pivot.Reparent(next, false);
        ReleaseMount(previous);
    }

    private void RebindAttachments(PoserInstance actor)
    {
        // Replacing the card or outfit also replaces the rig that owns these mounts.
        foreach (PoserInstance child in actor.Children)
        {
            if (child.Item.ParentBone.Length != 0)
                ReparentPivot(child, actor);
        }
    }

    internal void InstallVisual(T entry, Node3D? visual, bool reuseCard = false)
    {
        var previousActor = entry.Visual as PoserCharacter;

        if (entry.Visual is { } old)
        {
            Owners.Remove(old);
            entry.Pivot.RemoveChild(old);
            old.QueueFree();
        }

        entry.Visual = null;
        entry.Parts = null;

        entry.Error = "";

        try
        {
            entry.Visual = visual ??
                entry.Item.Kind switch
                {
                    PoserItemKind.Object => PoserObjectLoader.Load(entry.Item.Source, entry.Item.HostSource),
                    PoserItemKind.Character => BuildCharacter(entry.Item, reuseCard ? previousActor?.Document : null),
                    PoserItemKind.Camera => PoserCamera.CameraMarker(entry.Item),
                    PoserItemKind.Light => PoserLighting.LightVisual(entry.Item),
                    PoserItemKind.Group => null,
                    _ => throw new InvalidDataException("Unknown scene item.")
                };

            if (entry.Visual is null)
                return;

            entry.Pivot.AddChild(entry.Visual);
            Owners.Add(entry.Visual, entry);

            if (entry.Item.Kind == PoserItemKind.Object)
            {
                if (!entry.Item.Parts.IsEmpty || !entry.Item.PropJoints.IsEmpty)
                {
                    entry.Parts = PoserObjectParts.Index(entry.Visual);
                    entry.Parts.Apply(entry.Item.Parts);
                    entry.Parts.RestoreJoints(entry.Item.PropJoints);
                }

                if (!PropsActive)
                    PoserObjectPhysics.UseVisual(entry.Visual, true);
            }

            if (entry.Visual is PoserCharacter actor)
            {
                entry.Item = actor.ResolveAppearance(entry.Item);

                if (previousActor is not null && actor.Rig.FindBone(previousActor.SelectedJoint) >= 0)
                {
                    actor.SelectedJoint = previousActor.SelectedJoint;
                    actor.JointTool = previousActor.JointTool;
                    actor.MirrorJoints = previousActor.MirrorJoints;
                }

                actor.Apply(entry.Item.Pose);
            }
        }
        catch (Exception error) when (PoserAssetSource.IsFileError(error))
        {
            if (entry.Visual is { } failed)
            {
                Owners.Remove(failed);
                entry.Pivot.RemoveChild(failed);
                failed.QueueFree();
                entry.Visual = null;
            }

            entry.Error = error.Message;
        }

        if (entry.Item.Kind == PoserItemKind.Character)
            RebindAttachments(entry);
    }

    internal PoserObjectParts.Change UpdateVisual(T entry, PoserItem previous, bool replace, Node3D? replacement)
    {
        PoserItem item = entry.Item;
        bool partsChanged = previous.Parts != item.Parts;
        PoserObjectParts.Change partChange = PoserObjectParts.Change.None;

        if (replace)
        {
            InstallVisual(entry, replacement, previous.Source == item.Source);
        }
        else if (partsChanged && entry.Visual is not null)
        {
            entry.Parts ??= PoserObjectParts.Index(entry.Visual);
            partChange = entry.Parts.Apply(item.Parts, previous.Parts);
        }
        else if (entry.Visual is PoserCharacter actor)
        {
            if (previous.FaceOptions != item.FaceOptions)
                actor.ApplyFaceVisibility(item.FaceOptions, previous.FaceOptions);

            if (previous.Lighting != item.Lighting)
                actor.ApplyLighting(item.Lighting, previous.Lighting);

            if (previous.OutfitChanges != item.OutfitChanges)
                actor.ApplyMeshVisibility(previous.CurrentOutfit, item.CurrentOutfit);

            if (previous.BodyEffects != item.BodyEffects)
                actor.ApplyEffects(previous.BodyEffects, item.BodyEffects);

            if (previous.Pose != item.Pose)
                actor.Apply(item.Pose);
        }
        else if (entry.Visual is Light3D light)
        {
            PoserLighting.ApplyLight(light, item, previous);

            if (light is SpotLight3D spot && item.Fov != previous.Fov)
                PoserLighting.ApplyCone(spot, item.Fov);
        }
        else if (item.Kind == PoserItemKind.Camera && (item.Fov != previous.Fov || previous.Output != item.Output) && entry.Visual is MeshInstance3D marker)
        {
            marker.Mesh = PoserCamera.Frustum(item);
        }

        return partChange;
    }

    internal void UpdateGaze(Camera3D editor)
    {
        Vector3? viewport = null;

        foreach (T entry in Characters)
        {
            if (entry.Visual is not PoserCharacter actor)
                continue;

            PoserFaceOptions options = entry.Item.FaceOptions;

            if (options.Gaze == PoserGazeMode.Manual && !actor.TrackingGaze)
                continue;

            if (entry.Player?.AnimatedGaze == true)
                continue;

            actor.TrackGaze(GazeTarget(options), entry.Item.Pose.Face.Expression.PhotoGaze);
        }

        Vector3? GazeTarget(PoserFaceOptions options)
        {
            switch (options.Gaze)
            {
                case PoserGazeMode.Manual:
                    return null;
                case PoserGazeMode.Viewport:
                    return viewport ??= editor.GlobalPosition;
                case PoserGazeMode.Camera:
                case PoserGazeMode.Object:
                    if (!Items.TryGetValue(options.Target, out T? target) || target.Visual is null || target.Item.Kind != PoserFaceOptions.TargetKind(options.Gaze))
                        return null;

                    Node3D? root = target.Grip;

                    // Mount publication runs later in the frame. Use this sample's hand pose.
                    if (target.Item.ParentBone.Length != 0 && Items.GetValueOrDefault(target.Item.ParentId)?.Visual is PoserCharacter holder && holder.BoneTransform(target.Item.ParentBone) is { } grip)
                    {
                        Vector3 local = root is null ? Vector3.Zero : PoserInstance.GripPlacement(root, target.Pivot).Origin;

                        return grip * (target.Pivot.Transform * local);
                    }

                    return root?.GlobalPosition ?? target.Pivot.GlobalPosition;
                case PoserGazeMode.Character:
                case PoserGazeMode.Bone:
                    if (Items.GetValueOrDefault(options.Target)?.Visual is not PoserCharacter actor)
                        return null;

                    return options.Gaze == PoserGazeMode.Character ? actor.EyeCenter() : actor.BoneTransform(options.Bone)?.Origin;
                default:
                    throw new ArgumentOutOfRangeException(nameof(options));
            }
        }
    }
}