using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserMotion
{
    private static readonly StringName SourceJoint = "poser_source_joint";

    private static string JointName(string? name, int index)
    {
        return string.IsNullOrEmpty(name) ? $"__gltf_node_{index}" : name;
    }

    internal static void PreserveJointNames(GltfState state, Node3D root)
    {
        var nodes = state.GetNodes();
        var skeletons = state.GetSkeletons();
        Dictionary<string, string> renamed = new(StringComparer.Ordinal);

        for (int i = 0; i < nodes.Count; i++)
        {
            GltfNode node = nodes[i];
            string original = JointName(node.OriginalName, i);
            string imported = node.ResourceName;

            if (original == imported)
                continue;

            if (node.Skeleton < 0)
            {
                renamed[imported] = original;
                continue;
            }

            Skeleton3D skeleton = skeletons[node.Skeleton].GetGodotSkeleton();
            int bone = skeleton.FindBone(imported);

            if (bone >= 0)
                skeleton.SetBoneMeta(bone, SourceJoint, original);
        }

        if (renamed.Count != 0)
            RestoreNames(root);

        // Godot replaces importer mesh nodes during generation. Only the finished tree owns live instances.
        void RestoreNames(Node node)
        {
            if (node is not Skeleton3D && renamed.TryGetValue(node.Name, out string? original))
                node.SetMeta(SourceJoint, original);

            for (int i = 0, count = node.GetChildCount(); i < count; i++)
                RestoreNames(node.GetChild(i));
        }
    }

    private static string BoneName(Skeleton3D skeleton, int index)
    {
        return skeleton.HasBoneMeta(index, SourceJoint) ? skeleton.GetBoneMeta(index, SourceJoint).AsString() : skeleton.GetBoneName(index);
    }

    private static string SpatialName(Node node)
    {
        return node.HasMeta(SourceJoint) ? node.GetMeta(SourceJoint).AsString() : node.Name;
    }

    internal Binding Bind(Node3D root)
    {
        return new(this, root);
    }

    internal sealed class Binding
    {
        private readonly CharacterSkeleton? _character;
        private readonly PoserMotion _motion;
        private readonly NativeSequence.Target[] _tracks;

        private sealed record Target(Joint Source, int Index, Node3D? Spatial, Transform3D Rest)
        {
            internal Quaternion Axes = Quaternion.Identity;
            internal Basis Travel = Basis.Identity;
            internal readonly Quaternion Orientation = Rest.Basis.GetRotationQuaternion();
            internal readonly Quaternion Inverse = Source.Rest.Basis.GetRotationQuaternion().Inverse();
            internal readonly Vector3 Size = Rest.Basis.Scale;
            internal readonly Vector3 ScaleRatio = Rest.Basis.Scale / Source.Rest.Basis.Scale;
        }

        internal Binding(PoserMotion motion, Node3D root)
        {
            _motion = motion;
            List<Target> targets = new(motion._body.Count);
            _character = (root as PoserCharacter)?.Rig;

            if (_character != null)
            {
                HashSet<int> bound = [];

                foreach (Joint joint in motion._body)
                {
                    string name = joint.Human ?? joint.Name;
                    int index = _character.FindBone(name);

                    if (index < 0 && joint.Human != null && name.EndsWith("_02", StringComparison.Ordinal) && name.StartsWith("a01_J_Foot", StringComparison.Ordinal))
                        index = _character.FindBone(name[..^1] + "1");

                    if (index < 0 && joint.Human != null)
                    {
                        motion.Warn(name);
                        continue;
                    }

                    if (index < 0 || !bound.Add(index))
                        throw new InvalidDataException($"Missing or ambiguous character joint '{name}'.");

                    int parent = _character.GetBoneParent(index);
                    var target = new Target(joint, index, null, _character.GetBoneRest(index));

                    if (joint.Human != null)
                    {
                        Transform3D sourceParent = joint.ParentRest();
                        Transform3D parentRest = parent < 0 ? Transform3D.Identity : _character.GetBoneGlobalRest(parent);
                        target.Axes = parentRest.Basis.GetRotationQuaternion().Inverse() * sourceParent.Basis.GetRotationQuaternion();

                        if (joint.Position != null)
                        {
                            float height = (sourceParent * joint.Rest).Origin.Y;

                            if (height <= 0)
                                throw new InvalidDataException("VRMA hips must be above the ground.");

                            target.Travel = parentRest.Basis.Inverse() * sourceParent.Basis.Scaled(Vector3.One * (MathF.Abs(_character.GetBoneGlobalRest(index).Origin.Y) / height));
                        }
                    }
                    else
                    {
                        Validate(target, parent < 0 ? null : _character.GetBoneName(parent), true);
                    }

                    targets.Add(target);
                }
            }
            else
            {
                if (motion.Vrma)
                    throw new InvalidDataException("VRMA requires a character.");

                Dictionary<string, Joint> sources = new(motion._body.Count, StringComparer.Ordinal);
                Dictionary<string, Target> matches = new(motion._body.Count, StringComparer.Ordinal);

                foreach (Joint joint in motion._body)
                    if (!sources.TryAdd(joint.Name, joint))
                        throw new InvalidDataException($"Duplicate animated name '{joint.Name}'.");

                Find(root);

                foreach (string name in sources.Keys)
                    targets.Add(matches.GetValueOrDefault(name) ?? throw new InvalidDataException($"Missing object joint '{name}'."));

                void Find(Node node)
                {
                    if (node is Skeleton3D skeleton)
                    {
                        for (int index = 0; index < skeleton.GetBoneCount(); index++)
                        {
                            string name = BoneName(skeleton, index);

                            if (!sources.TryGetValue(name, out Joint? bone))
                                continue;

                            int parent = skeleton.GetBoneParent(index);
                            Add(name, new(bone, index, skeleton, skeleton.GetBoneRest(index)), parent < 0 ? null : BoneName(skeleton, parent));
                        }
                    }
                    else if (node != root && node is Node3D spatial)
                    {
                        string name = SpatialName(node);

                        if (sources.TryGetValue(name, out Joint? animated))
                            Add(name, new(animated, -1, spatial, spatial.Transform), SpatialName(node.GetParent()));
                    }

                    foreach (Node child in node.GetChildren())
                        Find(child);
                }

                void Add(string name, Target target, string? parent)
                {
                    if (!matches.TryAdd(name, target))
                        throw new InvalidDataException($"Ambiguous object joint '{name}'.");

                    Validate(target, parent, false);
                }
            }

            _tracks = new NativeSequence.Target[targets.Count];

            for (int slot = 0; slot < targets.Count; slot++)
            {
                Target target = targets[slot];

                _tracks[slot] = new NativeSequence.Target
                {
                    Spatial = target.Spatial?.GetInstanceId() ?? 0,
                    Rest = target.Rest,
                    Travel = target.Travel,
                    Origin = target.Source.Rest.Origin,
                    Orientation = target.Orientation,
                    Inverse = target.Inverse,
                    Axes = target.Axes,
                    Size = target.Size,
                    ScaleRatio = target.ScaleRatio,
                    Position = target.Source.Position?.Range ?? default,
                    Rotation = target.Source.Rotation?.Range ?? default,
                    Scale = target.Source.Scale?.Range ?? default,
                    Index = target.Index
                };
            }
        }

        private static void Validate(Target target, string? parent, bool fitted)
        {
            Joint joint = target.Source;

            if (parent != null && joint.Parent != null && joint.Parent.Name != parent)
                throw new InvalidDataException($"'{joint.Name}' expects parent '{joint.Parent.Name}', found '{parent}'.");

            if (MathF.Abs(target.Orientation.Dot(joint.Rest.Basis.GetRotationQuaternion())) < .999f || (!fitted && (target.Rest.Origin.DistanceTo(joint.Rest.Origin) > .001f || target.Size.DistanceTo(joint.Rest.Basis.Scale) > .001f)))
                throw new InvalidDataException($"Incompatible rest transform for '{joint.Name}'. Check units and axes.");
        }

        internal void Restore()
        {
            Apply(0, true);
        }

        internal void Sample(float seconds)
        {
            Apply(seconds, false);
        }

        private unsafe void Apply(float seconds, bool restore)
        {
            fixed (float* times = _motion._times)
            fixed (Vector4* samples = _motion._samples)
            fixed (NativeSequence.Target* targets = _tracks)
            {
                NativeSequence.Runtime->Sample(new NativeSequence.Clip
                {
                    Times = times,
                    Samples = samples,
                    Targets = targets,
                    Rig = _character?.Handle ?? 0,
                    Count = _tracks.Length,
                    Seconds = seconds,
                    Restore = restore ? 1 : 0
                });
            }
        }
    }
}
