using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn.Poser;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using Godot;

namespace AAReborn.Rendering.Poser.Actors;

internal enum PoseMode
{
    Merge,
    Replace
}

internal readonly record struct PoseSelection(PoseParts Parts, PoseMode Mode = PoseMode.Merge)
{
    internal AauPhotoPose Export(PoserPose pose, PoserCharacter actor)
    {
        PoseBone[] bones = actor.Bones;
        var joints = new Dictionary<string, Transform3D>(Parts == PoseParts.All ? bones.Length : 0, StringComparer.Ordinal);

        foreach (ref readonly PoseBone bone in bones.AsSpan())
        {
            if ((bone.Parts & Parts) != 0)
                joints.Add(bone.Id, pose.Joints.GetValueOrDefault(bone.Id, Transform3D.Identity));
        }

        int? clip = (Parts & PoseParts.BasePose) != 0 ? pose.Clip : null;
        float? frame = (Parts & PoseParts.Frame) != 0 ? pose.Frame : null;

        if ((Parts & PoseParts.Face) == 0)
            return new AauPhotoPose(clip, frame, joints, null);

        // Keep AA2U's fields readable and reuse the native stage codec for the exact editable expression.
        return new AauPhotoPose(clip, frame, joints, pose.Face.ToPose())
        {
            RemakeFace = PoserSceneFormat.EncodePoseFace(pose)
        };
    }

    internal PoserPose Apply(PoserPose start, PoserCharacter actor, AauPhotoPose imported)
    {
        int clip = (Parts & PoseParts.BasePose) != 0 ? imported.Clip ?? start.Clip : start.Clip;
        float frame = (Parts & PoseParts.Frame) != 0 ? imported.Frame ?? start.Frame : start.Frame;

        if (clip != start.Clip || frame != start.Frame)
        {
            if ((uint)clip > (uint)actor.LastClip)
                throw new InvalidDataException("This pose uses a base animation unavailable on this character.");

            Vector2 range = actor.FrameRange(clip);
            frame = Mathf.Clamp(frame, range.X, range.Y);
        }

        PoserPose expression = start;

        if ((Parts & PoseParts.Face) != 0)
        {
            if (imported.RemakeFace is { } encoded)
                expression = PoserSceneFormat.DecodePoseFace(encoded);
            else if (imported.Face is not null || Mode == PoseMode.Replace)
                expression = new PoserPose
                {
                    Face = PhotoFaceSettings.Neutral.FromPose(imported.Face)
                };
        }

        IReadOnlyDictionary<string, Transform3D> joints = ApplyBones(start, actor, imported);

        return start with
        {
            Clip = clip,
            Frame = frame,
            Joints = joints,
            Face = expression.Face,
            FaceSample = expression.FaceSample,
            Adjustments = expression.Adjustments
        };
    }

    private IReadOnlyDictionary<string, Transform3D> ApplyBones(PoserPose start, PoserCharacter actor, AauPhotoPose imported)
    {
        PoseBone[] bones = actor.Bones;
        PoseParts selected = Parts;
        Dictionary<string, Transform3D>? edited = null;

        if (Mode == PoseMode.Replace)
            foreach (string id in start.Joints.Keys)
            {
                if (Selected(id) && !imported.Joints.ContainsKey(id))
                    Edit().Remove(id);
            }

        foreach ((string id, Transform3D local) in imported.Joints)
        {
            if (!Selected(id))
                continue;

            bool present = start.Joints.TryGetValue(id, out Transform3D previous);

            if (local == Transform3D.Identity)
            {
                if (present)
                    Edit().Remove(id);
            }
            else if (!present || !previous.IsEqualApprox(local))
            {
                Edit()[id] = local;
            }
        }

        return edited ?? start.Joints;

        bool Selected(string id)
        {
            int index = actor.Rig.FindBone(id);

            return index >= 0 && (bones[index].Parts & selected) != 0 && !start.LockedBones.Contains(id);
        }

        Dictionary<string, Transform3D> Edit()
        {
            return edited ??= new Dictionary<string, Transform3D>(start.Joints, StringComparer.Ordinal);
        }
    }
}