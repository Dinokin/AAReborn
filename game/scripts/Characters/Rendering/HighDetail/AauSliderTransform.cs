using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed class AauSliderTransform(Transform3D transform)
{
    private const int StackFrameLimit = 32;
    private static readonly ConditionalWeakTable<XxFrame, AauSliderTransform> FrameBindings = new();
    private static readonly ConditionalWeakTable<XxBone[], Dictionary<string, AauSliderTransform>> BoneBindings = new();
    private readonly List<CharacterSkeleton.SliderSlot> _binds = [];
    private readonly List<FrameSlot> _frames = [];
    private CharacterSkeleton.SliderSlot[] _largeBatch = [];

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

    internal static Dictionary<string, AauSliderTransform>? ForBones(XxBone[] bones) => BoneBindings.TryGetValue(bones, out Dictionary<string, AauSliderTransform>? sliders) ? sliders : null;

    internal void AddFrame(CharacterSkeleton skeleton, int bone, Transform3D origin)
    {
        _frames.Add(new FrameSlot(skeleton.SliderOwner, bone, origin));
    }

    internal void AddBind(Skin skin, int index, Transform3D bind)
    {
        _binds.Add(new CharacterSkeleton.SliderSlot(skin.GetInstanceId(), index, bind));
    }

    internal bool Update(Transform3D modifier, HashSet<int>? changedBodyFrames = null)
    {
        if (Transform == modifier)
            return false;

        Transform = modifier;

        if (!HasSlots)
            return false;

        if (_frames.Count > StackFrameLimit && _largeBatch.Length < _frames.Count)
            _largeBatch = new CharacterSkeleton.SliderSlot[_frames.Count];

        Span<CharacterSkeleton.SliderSlot> frames = _frames.Count <= StackFrameLimit ? stackalloc CharacterSkeleton.SliderSlot[_frames.Count] : _largeBatch.AsSpan(0, _frames.Count);
        int first = _frames.Count;

        for (int index = _frames.Count - 1; index >= 0; index--)
        {
            FrameSlot frame = _frames[index];

            if (!frame.Skeleton.TryGetTarget(out CharacterSkeleton? skeleton) || !GodotObject.IsInstanceValid(skeleton))
            {
                _frames.RemoveAt(index);

                continue;
            }

            frames[--first] = new CharacterSkeleton.SliderSlot(skeleton.Handle, frame.Bone, frame.Origin);

            // Live body sliders already refresh the pose. The animation tracks and bone indices stay bound.
            if (changedBodyFrames is null)
                skeleton.InvalidateSliderFrame();
            else
                changedBodyFrames.Add(frame.Bone);
        }

        int active = CharacterSkeleton.SetSliderSlots(frames[first..], CollectionsMarshal.AsSpan(_binds), modifier);

        if (active != _binds.Count)
            _binds.RemoveAll(static bind => bind.Handle == 0);

        return HasSlots;
    }

    private readonly record struct FrameSlot(WeakReference<CharacterSkeleton> Skeleton, int Bone, Transform3D Origin);
}