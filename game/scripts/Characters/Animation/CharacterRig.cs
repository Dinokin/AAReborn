using Godot;

internal sealed class CharacterRig(Node3D model, string name)
{
    private const int NoBone = -1;
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);

    public Skeleton3D Skeleton
    {
        get;
    } = Create(model, name);

    public int Find(string bone)
    {
        return _indices.GetValueOrDefault(bone, NoBone);
    }

    public void AddFrames(XxFrame root, IReadOnlyDictionary<string, Transform3D> world)
    {
        Register(root, NoBone);

        void Register(XxFrame frame, int parentBoneIndex)
        {
            if (!world.TryGetValue(frame.Name, out var global))
            {
                return;
            }

            int boneIndex = Find(frame.Name);
            if (boneIndex < 0)
            {
                boneIndex = Skeleton.GetBoneCount();
                Skeleton.AddBone(frame.Name);
                _indices.Add(frame.Name, boneIndex);
                var local = parentBoneIndex >= 0 ? Skeleton.GetBoneGlobalRest(parentBoneIndex).AffineInverse() * global : global;
                Skeleton.SetBoneParent(boneIndex, parentBoneIndex);
                Skeleton.SetBoneRest(boneIndex, local);
                Skeleton.SetBonePose(boneIndex, local);
            }
            foreach (var childFrame in frame.Children)
            {
                Register(childFrame, boneIndex);
            }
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
