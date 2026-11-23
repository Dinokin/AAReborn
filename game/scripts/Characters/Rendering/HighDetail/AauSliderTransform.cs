using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed class AauSliderTransform(Transform3D transform)
{
    private readonly record struct FrameSlot(ulong Skeleton, int Bone, Transform3D Origin);
    private readonly record struct BindSlot(ulong Skin, int Index, Transform3D Bind);
    private readonly List<FrameSlot> _frames = [];
    private readonly List<BindSlot> _binds = [];

    internal Transform3D Transform { get; private set; } = transform;

    internal void AddFrame(Skeleton3D skeleton, int bone, Transform3D origin)
    {
        _frames.Add(new(skeleton.GetInstanceId(), bone, origin));
    }

    internal void AddBind(Skin skin, int index, Transform3D bind)
    {
        _binds.Add(new(skin.GetInstanceId(), index, bind));
    }

    internal void Update(Transform3D modifier)
    {
        if (Transform == modifier)
            return;

        Transform = modifier;
        for (int index = _frames.Count - 1; index >= 0; index--)
        {
            var frame = _frames[index];
            if (GodotObject.InstanceFromId(frame.Skeleton) is not Skeleton3D skeleton)
            {
                _frames.RemoveAt(index);
                continue;
            }

            var rest = frame.Origin * modifier;
            skeleton.SetBoneRest(frame.Bone, rest);
            skeleton.SetBonePose(frame.Bone, rest);
        }
        for (int index = _binds.Count - 1; index >= 0; index--)
        {
            var bind = _binds[index];
            if (GodotObject.InstanceFromId(bind.Skin) is not Skin skin)
            {
                _binds.RemoveAt(index);
                continue;
            }

            skin.SetBindPose(bind.Index, bind.Bind * modifier);
        }
    }
}
