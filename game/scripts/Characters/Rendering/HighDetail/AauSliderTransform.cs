using System.Runtime.CompilerServices;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed class AauSliderTransform(Transform3D transform)
{
    private static readonly ConditionalWeakTable<XxFrame, AauSliderTransform> FrameBindings = new();
    private static readonly ConditionalWeakTable<XxBone[], Dictionary<string, AauSliderTransform>> BoneBindings = new();
    private readonly List<BindSlot> _binds = [];
    private readonly List<FrameSlot> _frames = [];

    internal Transform3D Transform { get; private set; } = transform;
    internal bool IncludesWildcard { get; init; }
    internal bool HasSlots => _frames.Count != 0 || _binds.Count != 0;

    internal static void BindFrame(XxFrame frame, AauSliderTransform slider)
    {
        FrameBindings.Add(frame, slider);
    }

    internal static void BindBones(XxBone[] bones, Dictionary<string, AauSliderTransform> sliders)
    {
        BoneBindings.Add(bones, sliders);
    }

    internal static AauSliderTransform? ForFrame(XxFrame frame) => FrameBindings.TryGetValue(frame, out AauSliderTransform? slider) ? slider : null;

    internal static AauSliderTransform? ForBone(XxBone[] bones, string name) => BoneBindings.TryGetValue(bones, out Dictionary<string, AauSliderTransform>? sliders) ? sliders.GetValueOrDefault(name) : null;

    internal void AddFrame(CharacterSkeleton skeleton, int bone, Transform3D origin)
    {
        _frames.Add(new FrameSlot(skeleton.GetInstanceId(), bone, origin));
    }

    internal void AddBind(Skin skin, int index, Transform3D bind)
    {
        _binds.Add(new BindSlot(skin.GetInstanceId(), index, bind));
    }

    internal bool Update(Transform3D modifier)
    {
        if (Transform == modifier)
            return false;

        Transform = modifier;

        for (int index = _frames.Count - 1; index >= 0; index--)
        {
            FrameSlot frame = _frames[index];

            if (GodotObject.InstanceFromId(frame.Skeleton) is not CharacterSkeleton skeleton)
            {
                _frames.RemoveAt(index);

                continue;
            }

            Transform3D rest = frame.Origin * modifier;
            skeleton.SetBoneRest(frame.Bone, rest);
            skeleton.SetBonePose(frame.Bone, rest);
        }

        for (int index = _binds.Count - 1; index >= 0; index--)
        {
            BindSlot bind = _binds[index];

            if (GodotObject.InstanceFromId(bind.Skin) is not Skin skin)
            {
                _binds.RemoveAt(index);

                continue;
            }

            skin.SetBindPose(bind.Index, bind.Bind * modifier);
        }

        return _frames.Count > 0;
    }

    private readonly record struct FrameSlot(ulong Skeleton, int Bone, Transform3D Origin);
    private readonly record struct BindSlot(ulong Skin, int Index, Transform3D Bind);
}