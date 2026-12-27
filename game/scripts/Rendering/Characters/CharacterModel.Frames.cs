using System.Buffers;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    internal static XxFrame Attachment(XxModel model, string name)
    {
        XxFrame? attachment = Frames(model.Root).FirstOrDefault(frame => frame.Name == name || (frame.AauTransformParent && frame.Children[0].Name == name));

        if (attachment is not null)
            return attachment;

        var message = $"Missing character attachment '{name}'.";

        throw new InvalidDataException(message);
    }

    internal static IEnumerable<XxFrame> Frames(XxFrame frame)
    {
        yield return frame;

        if (frame.Children.Length == 0)
            yield break;

        var pending = new Stack<XxFrame>();

        while (true)
        {
            for (int index = frame.Children.Length - 1; index >= 0; index--)
                pending.Push(frame.Children[index]);

            if (!pending.TryPop(out frame!))
                yield break;

            yield return frame;
        }
    }

    internal static Dictionary<string, XxFrame> FirstFramesByName(XxFrame root)
    {
        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);

        foreach (XxFrame frame in Frames(root))
            frames.TryAdd(frame.Name, frame);

        return frames;
    }

    private static Transform3D LocalTransform(XxFrame frame, IReadOnlyDictionary<string, Transform3D>? pose) => pose is not null && pose.TryGetValue(frame.Name, out Transform3D animated) ? animated : AauSliderTransform.ForFrame(frame)?.Transform ?? frame.Transform;

    private static Dictionary<string, Transform3D> FrameTransforms(XxFrame root, Transform3D origin, IReadOnlyDictionary<string, Transform3D>? shared = null, IReadOnlyDictionary<string, Transform3D>? pose = null)
    {
        using var hierarchy = new FrameHierarchy(root, origin, new FrameTransformSources(shared, pose));
        var frames = new Dictionary<string, Transform3D>(hierarchy.Count, StringComparer.Ordinal);
        hierarchy.CopyTo(root, frames);

        return frames;
    }

    internal readonly record struct FrameTransformSources(IReadOnlyDictionary<string, Transform3D>? Shared, IReadOnlyDictionary<string, Transform3D>? Pose);

    internal readonly ref struct FrameHierarchy
    {
        private readonly NativeAnimation.ModelFrame[] _frames;
        private readonly FrameTransformSources? _sources;
        internal readonly int Count;

        internal FrameHierarchy(XxFrame root, Transform3D origin, FrameTransformSources? sources = null)
        {
            _sources = sources;
            Count = CountFrames(root);
            _frames = ArrayPool<NativeAnimation.ModelFrame>.Shared.Rent(Count + 1);
            _frames[0] = new NativeAnimation.ModelFrame(origin, -1);
            RegisterBranch(root, 0, 1, true);
            NativeAnimation.ComposeHierarchy(_frames.AsSpan(0, Count + 1));
        }

        private static int CountFrames(XxFrame frame)
        {
            var count = 1;

            foreach (XxFrame child in frame.Children)
                count += CountFrames(child);

            return count;
        }

        private int RegisterBranch(XxFrame frame, int parent, int index, bool root)
        {
            // Duplicate names share a lookup key, but their children must inherit distinct transforms.
            if (_sources?.Shared is { } shared && shared.TryGetValue(frame.Name, out Transform3D transform))
                _frames[index] = new NativeAnimation.ModelFrame(transform, -1);
            else if (root && !frame.AauTransformParent)
                _frames[index] = _frames[parent];
            else
                _frames[index] = new NativeAnimation.ModelFrame(_sources is { } bindings ? LocalTransform(frame, bindings.Pose) : frame.Transform, parent);

            int next = index + 1;
            bool originalRoot = root && frame.AauTransformParent;

            foreach (XxFrame child in frame.Children)
                next = RegisterBranch(child, index, next, originalRoot);

            return next;
        }

        internal int CopyTo(XxFrame frame, Dictionary<string, Transform3D> frames, int index = 1)
        {
            frames.TryAdd(frame.Name, _frames[index++].Pose);

            foreach (XxFrame child in frame.Children)
                index = CopyTo(child, frames, index);

            return index;
        }

        internal int CopyHairReferences(XxFrame frame, CharacterSkeleton rig, Transform3D[] references, int index = 1)
        {
            int bone = rig.FindBone(frame.Name);

            if (bone >= 0 && references[bone] == default)
                references[bone] = _frames[index].Pose;

            index++;

            foreach (XxFrame child in frame.Children)
                index = CopyHairReferences(child, rig, references, index);

            return index;
        }

        public void Dispose()
        {
            ArrayPool<NativeAnimation.ModelFrame>.Shared.Return(_frames);
        }
    }
}