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

        void Register(XxFrame frame, int parent)
        {
            if (!world.TryGetValue(frame.Name, out var global))
            {
                return;
            }

            int index = Find(frame.Name);
            if (index < 0)
            {
                index = Skeleton.GetBoneCount();
                Skeleton.AddBone(frame.Name);
                _indices.Add(frame.Name, index);
                var local = parent >= 0 ? Skeleton.GetBoneGlobalRest(parent).AffineInverse() * global : global;
                Skeleton.SetBoneParent(index, parent);
                Skeleton.SetBoneRest(index, local);
                Skeleton.SetBonePose(index, local);
            }
            foreach (var child in frame.Children)
            {
                Register(child, index);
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
