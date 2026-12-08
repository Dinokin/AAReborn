using Godot;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed class CharacterRig
{
    private const int NoBone = -1;
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);

    private readonly CharacterRig? _owner;
    private readonly string? _bonePrefix;
    private readonly int _catalogBoneStart = NoBone;
    private Dictionary<int, CharacterRig>? _outfits;
    internal int SharedBoneCount { private get; set; }
    public Skeleton3D Skeleton { get; }

    internal CharacterRig(Node3D model, string name)
    {
        Skeleton = Create(model, name);
    }

    private CharacterRig(CharacterRig owner, int outfitIndex)
    {
        Skeleton = owner.Skeleton;
        _owner = owner;
        _bonePrefix = $"~outfit{outfitIndex}~";
    }

    private CharacterRig(CharacterRig mannequin)
    {
        Skeleton = mannequin.Skeleton;
        _owner = mannequin;
        _catalogBoneStart = Skeleton.GetBoneCount();
    }

    internal CharacterRig CreateCatalogOutfitRig()
    {
        return new(this);
    }

    internal void ResetCatalogOutfit()
    {
        _indices.Clear();
    }

    internal CharacterRig ForOutfit(int outfitIndex)
    {
        if (outfitIndex == 0)
            return this;

        _outfits ??= [];
        if (!_outfits.TryGetValue(outfitIndex, out var rig))
        {
            rig = new(this, outfitIndex);
            _outfits.Add(outfitIndex, rig);
        }

        return rig;
    }

    internal bool UseAnimatedGravity
    {
        get;
        init;
    }
    internal float DynamicContactSolverBias { get; init; }

    public int Find(string bone)
    {
        if (_indices.TryGetValue(bone, out int index))
            return index;

        if (_owner is not null && _owner._indices.TryGetValue(bone, out index) && index < _owner.SharedBoneCount)
            return index;

        return NoBone;
    }

    internal bool MatchesPrefix(CharacterRig other, int count)
    {
        if (Skeleton.GetBoneCount() < count || other.Skeleton.GetBoneCount() < count)
            return false;

        for (var bone = 0; bone < count; bone++)
            if (Skeleton.GetBoneName(bone) != other.Skeleton.GetBoneName(bone) || Skeleton.GetBoneParent(bone) != other.Skeleton.GetBoneParent(bone) || Skeleton.GetBoneRest(bone) != other.Skeleton.GetBoneRest(bone))
                return false;

        return true;
    }

    internal void CopyLayout(CharacterRig source, int firstBone)
    {
        if (firstBone == 0 && _indices.Count > 0)
        {
            Skeleton.ClearBones();
            _indices.Clear();
            _outfits?.Clear();
        }

        SharedBoneCount = source.SharedBoneCount;
        var boneCount = source.Skeleton.GetBoneCount();
        for (var bone = firstBone; bone < boneCount; bone++)
        {
            string name = source.Skeleton.GetBoneName(bone);
            Skeleton.AddBone(name);
            _indices.Add(name, bone);
            Skeleton.SetBoneParent(bone, source.Skeleton.GetBoneParent(bone));
            var rest = source.Skeleton.GetBoneRest(bone);
            Skeleton.SetBoneRest(bone, rest);
            Skeleton.SetBonePose(bone, rest);
        }
        if (source._outfits is not null)
            foreach (var (index, outfit) in source._outfits)
            {
                var target = ForOutfit(index);
                foreach (var (name, bone) in outfit._indices)
                    if (bone >= firstBone)
                        target._indices.Add(name, bone);
            }
    }

    public void AddFrames(XxFrame root, IReadOnlyDictionary<string, Transform3D> world, Transform3D? origin = null)
    {
        Register(root, NoBone, origin ?? Transform3D.Identity);

        void Register(XxFrame frame, int parentBoneIndex, Transform3D parentFrame)
        {
            if (!world.TryGetValue(frame.Name, out var global))
            {
                return;
            }

            int boneIndex = Find(frame.Name);
            if (boneIndex < 0)
            {
                int boneCount = Skeleton.GetBoneCount();
                if (_catalogBoneStart != NoBone)
                {
                    // Only the current garment references these slots. Preserve the native name for neck shadow classification.
                    boneIndex = _catalogBoneStart + _indices.Count;
                    string name = $"~catalog{boneIndex}~{frame.Name}";
                    if (boneIndex < boneCount)
                        Skeleton.SetBoneName(boneIndex, name);
                    else
                        Skeleton.AddBone(name);
                }
                else
                {
                    boneIndex = boneCount;
                    var boneName = _owner is null ? frame.Name : _bonePrefix + frame.Name;
                    Skeleton.AddBone(boneName);
                    _owner?._indices.Add(boneName, boneIndex);
                }
                _indices.Add(frame.Name, boneIndex);
                var parentInverse = parentBoneIndex >= 0 ? Skeleton.GetBoneGlobalRest(parentBoneIndex).AffineInverse() : Transform3D.Identity;
                var local = parentBoneIndex >= 0 ? parentInverse * global : global;
                Skeleton.SetBoneParent(boneIndex, parentBoneIndex);
                Skeleton.SetBoneRest(boneIndex, local);
                Skeleton.SetBonePose(boneIndex, local);
                AauSliderTransform.ForFrame(frame)?.AddFrame(Skeleton, boneIndex, parentInverse * parentFrame);
            }
            foreach (var childFrame in frame.Children)
            {
                Register(childFrame, boneIndex, global);
            }
        }
    }

    internal IReadOnlyDictionary<string, int> LocalBones => _indices;
    internal IEnumerable<CharacterRig> OutfitRigs => _outfits is null ? [] : _outfits.Values;

    internal static void ApplyModelPose(Skeleton3D rig, IReadOnlyDictionary<string, Transform3D> frames)
    {
        rig.ResetBonePoses();
        int boneCount = rig.GetBoneCount();
        for (int bone = 0; bone < boneCount; bone++)
        {
            string boneName = rig.GetBoneName(bone);
            if (!frames.TryGetValue(boneName, out var targetModelPose))
                continue;

            int parentBone = rig.GetBoneParent(bone);
            if (parentBone >= 0)
            {
                string parentName = rig.GetBoneName(parentBone);
                if (!frames.TryGetValue(parentName, out var parentPose))
                    parentPose = rig.GetBoneGlobalPose(parentBone);

                targetModelPose = parentPose.AffineInverse() * targetModelPose;
            }

            rig.SetBonePose(bone, targetModelPose);
        }
    }

    private static Skeleton3D Create(Node3D model, string name)
    {
        var skeleton = new Skeleton3D
        {
            Name = name
        };
        model.AddChild(skeleton);

        return skeleton;
    }
}
