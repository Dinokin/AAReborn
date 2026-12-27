using AAReborn.Poser;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserCharacter
{
    private readonly List<Node3D> _eyelids = [];
    private readonly List<Node3D> _irises = [];
    internal Dictionary<string, List<MeshInstance3D>> Emotes { get; } = new(StringComparer.Ordinal);
    internal bool TrackingGaze { get; private set; }

    private void BindFacePart(OrderedCharacterMesh mesh, Dictionary<string, string> emotes)
    {
        string frame = mesh.SourceFrame;

        if (emotes.TryGetValue(frame, out string? group))
        {
            if (!Emotes.TryGetValue(group, out List<MeshInstance3D>? parts))
                Emotes.Add(group, parts = []);

            parts.Add(mesh);

            return;
        }

        if (frame.AsSpan() is not [_, _, _, '_', 'O', '_', .. var part] || CharacterModel.NumberedFaceLayer(part) is not { } layer)
            return;

        switch (layer.Field)
        {
            case "irisShape":
                if (part.StartsWith("mehi"))
                {
                    // Motion adjusts highlight visibility directly. Keep the independent mask above it in draw order.
                    Node parent = mesh.GetParent();
                    var mask = new Node3D();
                    parent.AddChild(mask);
                    parent.MoveChild(mask, mesh.GetIndex());
                    mesh.Reparent(mask, false);
                    mesh.Skeleton = new NodePath($"../{mesh.Skeleton}");
                    _irises.Add(mask);
                }
                else
                {
                    _irises.Add(mesh);
                }

                break;
            case "eyelid":
            case "upperLash":
            case "lowerLash":
                _eyelids.Add(mesh);

                break;
            default:
                throw new InvalidDataException("Unknown face layer.");
        }
    }

    internal void ApplyFaceVisibility(PoserFaceOptions options, PoserFaceOptions? previous = null)
    {
        if (previous?.HideIrises != options.HideIrises)
            foreach (Node3D iris in _irises)
                iris.Visible = !options.HideIrises;

        if (previous?.HideEyelids != options.HideEyelids)
            foreach (Node3D eyelid in _eyelids)
                eyelid.Visible = !options.HideEyelids;

        if (previous?.Emotes == options.Emotes)
            return;

        foreach ((string name, List<MeshInstance3D> meshes) in Emotes)
        {
            bool visible = options.Emotes.Contains(name);

            if (previous?.Emotes.Contains(name) == visible)
                continue;

            foreach (MeshInstance3D mesh in meshes)
                mesh.Visible = visible;
        }
    }

    internal Transform3D? BoneTransform(string name)
    {
        int index = Rig.FindBone(name);

        return index < 0 ? null : Rig.GetBoneWorldPose(index);
    }

    internal Vector3? EyeCenter()
    {
        CharacterSkeleton face = SequenceRig.Face;
        int center = face.FindBone("A00_J_meC");

        if (center < 0)
            center = face.FindBone("S00_J_meC");

        return center < 0 ? null : face.GetBoneWorldPose(center).Origin;
    }

    internal unsafe void TrackGaze(Vector3? target, NativeFace.EyeAngles manual)
    {
        if (SequenceRig.Controller is not { } controller || _previewingGaze)
            return;

        NativeFace.Eyes eyes = controller.Eyes;
        CharacterSkeleton face = SequenceRig.Face;

        if (target is { } point && eyes.Left >= 0 && eyes.Right >= 0)
        {
            NativeFace.Runtime->AimEyes(face.Handle, eyes, new NativeFace.EyeTarget(point, PhotoFaceSettings.GazeLimitDegrees, manual));
            TrackingGaze = true;
        }
        else if (TrackingGaze)
        {
            NativeFace.Runtime->ApplyEyes(face.Handle, eyes, &manual, null);
            TrackingGaze = false;
        }
    }
}