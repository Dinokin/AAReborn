using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed class CharacterRig
{
    private const int NoBone = -1;
    private readonly int _catalogBoneStart = NoBone;
    private readonly Dictionary<string, int>? _catalogIndices;

    private readonly CharacterRig? _owner;

    internal CharacterRig(Node3D model, string name) => Skeleton = Create(model, name);

    private CharacterRig(CharacterRig mannequin)
    {
        Skeleton = mannequin.Skeleton;
        _owner = mannequin;
        _catalogIndices = new Dictionary<string, int>(StringComparer.Ordinal);
        _catalogBoneStart = Skeleton.GetBoneCount();
    }

    internal int SharedBoneCount { get; set; }
    public CharacterSkeleton Skeleton { get; }

    internal CharacterRig CreateCatalogOutfitRig() => new(this);

    internal void ResetCatalogOutfit()
    {
        _catalogIndices!.Clear();
    }

    public int Find(string bone)
    {
        if (_owner is null)
            return Skeleton.FindBone(bone);

        if (_catalogIndices!.TryGetValue(bone, out int index))
            return index;

        index = Skeleton.FindBone(bone);

        return index < _owner.SharedBoneCount ? index : NoBone;
    }

    internal bool MatchesPrefix(CharacterRig other, int count, bool refit)
    {
        if (!Skeleton.Matches(other.Skeleton, count, refit))
            return false;

        for (var bone = 0; bone < count; bone++)
        {
            if (Skeleton.GetBoneName(bone) != other.Skeleton.GetBoneName(bone))
                return false;
        }

        return true;
    }

    internal void CopyLayout(CharacterRig source, int firstBone)
    {
        if (firstBone == 0 && Skeleton.GetBoneCount() != 0)
            Skeleton.ClearBones(true);

        int count = source.Skeleton.GetBoneCount();
        Skeleton.EnsureBoneCapacity(count);
        Skeleton.Append(source.Skeleton, firstBone);
        SharedBoneCount = source.SharedBoneCount;

        for (int bone = firstBone; bone < count; bone++)
            Skeleton.RegisterName(source.Skeleton.GetBoneName(bone));
    }

    public void AddFrames(XxFrame root, IReadOnlyDictionary<string, Transform3D> world, Transform3D? origin = null)
    {
        int initialCount = Skeleton.GetBoneCount() == 0 ? world.Count : 0;

        if (initialCount != 0)
            Skeleton.EnsureBoneCapacity(initialCount);

        var frames = new List<CharacterSkeleton.FittedJoint>(initialCount);
        List<SliderFrame>? sliders = null;
        Register(root, NoBone, origin ?? Transform3D.Identity);

        if (sliders is null)
        {
            Skeleton.Fit(CollectionsMarshal.AsSpan(frames), []);
        }
        else
        {
            const int stackLimit = 96;
            Span<CharacterSkeleton.JointPose> parents = sliders.Count <= stackLimit ? stackalloc CharacterSkeleton.JointPose[sliders.Count] : new CharacterSkeleton.JointPose[sliders.Count];

            for (var i = 0; i < sliders.Count; i++)
                parents[i] = new CharacterSkeleton.JointPose(sliders[i].Frame, sliders[i].Parent);

            Skeleton.Fit(CollectionsMarshal.AsSpan(frames), parents);

            foreach (SliderFrame slider in sliders)
            {
                CharacterSkeleton.FittedJoint fitted = frames[slider.Frame];
                slider.Transform.AddFrame(Skeleton, fitted.Index, fitted.Frame);
            }
        }

        void Register(XxFrame frame, int parentBoneIndex, Transform3D parentFrame)
        {
            if (!world.TryGetValue(frame.Name, out Transform3D global))
                return;

            int boneIndex = Find(frame.Name);

            if (boneIndex < 0)
            {
                int boneCount = Skeleton.GetBoneCount();

                if (_catalogBoneStart != NoBone)
                {
                    // Only the current garment references these slots. Preserve the native name for neck shadow classification.
                    boneIndex = _catalogBoneStart + _catalogIndices!.Count;
                    var name = $"~catalog{boneIndex}~{frame.Name}";

                    if (boneIndex < boneCount)
                        Skeleton.SetBoneName(boneIndex, name);
                    else
                        Skeleton.RegisterName(name);
                }
                else
                {
                    boneIndex = boneCount;
                    Skeleton.RegisterName(frame.Name);
                }

                _catalogIndices?.Add(frame.Name, boneIndex);

                if (AauSliderTransform.ForFrame(frame) is { } slider)
                    (sliders ??= []).Add(new SliderFrame(slider, frames.Count, parentFrame));

                frames.Add(new CharacterSkeleton.FittedJoint(global, boneIndex, parentBoneIndex));
            }

            foreach (XxFrame childFrame in frame.Children)
                Register(childFrame, boneIndex, global);
        }
    }

    private static CharacterSkeleton Create(Node3D model, string name)
    {
        var skeleton = new CharacterSkeleton
        {
            Name = name
        };

        model.AddChild(skeleton);

        return skeleton;
    }

    private readonly record struct SliderFrame(AauSliderTransform Transform, int Frame, Transform3D Parent);
}