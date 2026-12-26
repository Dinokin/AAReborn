using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserCharacter
{
    private Vector3 _leftEyeOrigin;
    private Vector3 _rightEyeOrigin;
    private readonly List<Node3D> _irises = [];
    private readonly List<Node3D> _eyelids = [];
    internal Dictionary<string, List<MeshInstance3D>> Emotes { get; } = new(StringComparer.Ordinal);
    internal bool TrackingGaze { get; private set; }

    private void BindEyeOrigins()
    {
        if (SequenceRig.Controller?.Eyes is not { Left: >= 0, Right: >= 0 } eyes)
            return;

        _leftEyeOrigin = SequenceRig.Face.GetBoneRest(eyes.Left).Origin;
        _rightEyeOrigin = SequenceRig.Face.GetBoneRest(eyes.Right).Origin;
    }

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

    internal void ApplyFaceVisibility(PoserFaceOptions options)
    {
        foreach (Node3D iris in _irises)
            iris.Visible = !options.HideIrises;

        foreach (Node3D eyelid in _eyelids)
            eyelid.Visible = !options.HideEyelids;

        foreach ((string name, List<MeshInstance3D> meshes) in Emotes)
        {
            bool visible = options.Emotes.Contains(name);

            foreach (MeshInstance3D mesh in meshes)
                mesh.Visible = visible;
        }
    }

    internal Transform3D? BoneTransform(string name)
    {
        int index = Rig.FindBone(name);

        return index < 0 ? null : Rig.GlobalTransform * Rig.GetBoneGlobalPose(index);
    }

    internal Vector3? EyeCenter()
    {
        CharacterSkeleton face = SequenceRig.Face;
        int center = face.FindBone("A00_J_meC");

        if (center < 0)
            center = face.FindBone("S00_J_meC");

        return center < 0 ? null : face.GlobalTransform * face.GetBoneGlobalPose(center).Origin;
    }

    internal unsafe void TrackGaze(Vector3? target, NativeFace.EyeAngles manual)
    {
        if (SequenceRig.Controller is not { } controller || _previewingGaze)
            return;

        NativeFace.Eyes eyes = controller.Eyes;
        CharacterSkeleton face = SequenceRig.Face;

        if (target is { } point && eyes.Left >= 0 && eyes.Right >= 0)
        {
            Span<CharacterSkeleton.JointPose> parents = [new(eyes.Left, default), new(eyes.Right, default)];
            face.ReadParents(parents);
            Transform3D world = face.GlobalTransform;
            var angles = new NativeFace.EyeAngles(Aim(world * parents[0].Local, _leftEyeOrigin, point, manual.Left), Aim(world * parents[1].Local, _rightEyeOrigin, point, manual.Right));
            NativeFace.Runtime->ApplyEyes(face.Handle, eyes, &angles, null);
            TrackingGaze = true;
        }
        else if (TrackingGaze)
        {
            NativeFace.Runtime->ApplyEyes(face.Handle, eyes, &manual, null);
            TrackingGaze = false;
        }
    }

    private static Vector2 Aim(Transform3D parent, Vector3 origin, Vector3 target, Vector2 manual)
    {
        if (parent.Basis.Determinant() == 0)
            return manual;

        Vector3 local = parent.AffineInverse() * target - origin;

        if (local.IsZeroApprox())
            return manual;

        // AA2's observation joints look along local +Z.
        var angles = new Vector2(Mathf.Atan2(local.X, local.Z), Mathf.Atan2(local.Y, Mathf.Sqrt(local.X * local.X + local.Z * local.Z)));
        var limits = (Vector2)PhotoExpression.GazeLimitDegrees;

        return (angles * (180 / Mathf.Pi)).Clamp(-limits, limits);
    }
}