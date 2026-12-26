using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using Godot;
using Godot.Collections;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserMotion
{
    private static readonly StringName SourceJoint = "poser_source_joint";

    private static string JointName(string? name, int index) => string.IsNullOrEmpty(name) ? $"__gltf_node_{index}" : name;

    internal static void PreserveJointNames(GltfState state, Node3D root)
    {
        Array<GltfNode> nodes = state.GetNodes();
        Array<GltfSkeleton> skeletons = state.GetSkeletons();
        System.Collections.Generic.Dictionary<string, string> renamed = new(StringComparer.Ordinal);

        for (var i = 0; i < nodes.Count; i++)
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

    private static string BoneName(Skeleton3D skeleton, int index) => skeleton.HasBoneMeta(index, SourceJoint) ? skeleton.GetBoneMeta(index, SourceJoint).AsString() : skeleton.GetBoneName(index);

    internal static string SpatialName(Node node) => node.HasMeta(SourceJoint) ? node.GetMeta(SourceJoint).AsString() : node.Name;

    internal Binding Bind(PoserInstance entry) => new(this, entry);

    internal sealed class Binding
    {
        private readonly CharacterSkeleton? _character;
        private readonly PoserMotion _motion;
        private readonly NativeSequence.Target[] _tracks;

        internal unsafe Binding(PoserMotion motion, PoserInstance entry)
        {
            Node3D root = entry.Visual!;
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

                    targets.Add(new Target(joint, index, null, default));
                }
            }
            else
            {
                if (motion.Vrma)
                    throw new InvalidDataException("VRMA requires a character.");

                System.Collections.Generic.Dictionary<string, Joint> sources = new(motion._body.Count, StringComparer.Ordinal);
                System.Collections.Generic.Dictionary<string, Target> matches = new(motion._body.Count, StringComparer.Ordinal);

                foreach (Joint joint in motion._body)
                {
                    if (!sources.TryAdd(joint.Name, joint))
                        throw new InvalidDataException($"Duplicate animated name '{joint.Name}'.");
                }

                PoserObjectParts parts = entry.Parts ??= PoserObjectParts.Index(root);

                for (var index = 0; index < parts.Count; index++)
                    Find(index);

                foreach (string name in sources.Keys)
                {
                    Target target = matches.GetValueOrDefault(name) ?? throw new InvalidDataException($"Missing object joint '{name}'.");

                    // Root motion belongs to the grip. Only the internal mechanism animates while held.
                    if (target.Source.Parent is null)
                    {
                        if (target.Part >= 0)
                            Grip ??= target.Spatial;

                        if (entry.Item.ParentBone.Length != 0)
                            continue;
                    }

                    targets.Add(target);
                }

                void Find(int frame)
                {
                    Node3D node = parts.Node(frame);

                    if (node is Skeleton3D skeleton)
                    {
                        for (int index = 0, count = skeleton.GetBoneCount(); index < count; index++)
                        {
                            string name = BoneName(skeleton, index);

                            if (!sources.TryGetValue(name, out Joint? bone))
                                continue;

                            int parent = skeleton.GetBoneParent(index);
                            Add(name, new Target(bone, index, skeleton, skeleton.GetBoneRest(index)), parent < 0 ? null : BoneName(skeleton, parent));
                        }
                    }
                    else
                    {
                        string name = parts.Name(frame);

                        if (sources.TryGetValue(name, out Joint? animated))
                        {
                            int parent = parts.Parent(frame);

                            Add(name, new Target(animated, -1, node, parts.Rest(frame))
                            {
                                Part = frame
                            }, parent < 0 ? null : parts.Name(parent));
                        }
                    }
                }

                void Add(string name, Target target, string? parent)
                {
                    if (!matches.TryAdd(name, target))
                        throw new InvalidDataException($"Ambiguous object joint '{name}'.");

                    Validate(target, parent);
                }
            }

            _tracks = new NativeSequence.Target[targets.Count];
            const int stackLimit = 64;
            Span<NativeSequence.Source> bindingSources = targets.Count <= stackLimit ? stackalloc NativeSequence.Source[targets.Count] : new NativeSequence.Source[targets.Count];
            List<Transform3D> parents = [];

            for (var slot = 0; slot < targets.Count; slot++)
            {
                Target target = targets[slot];

                _tracks[slot] = new NativeSequence.Target
                {
                    Spatial = target.Spatial?.GetInstanceId() ?? 0,
                    Rest = target.Rest,
                    Position = target.Source.Position?.Range ?? default,
                    Rotation = target.Source.Rotation?.Range ?? default,
                    Scale = target.Source.Scale?.Range ?? default,
                    Index = target.Index
                };

                int start = parents.Count;

                if (target.Source.Human is not null)
                    for (Joint? parent = target.Source.Parent; parent is not null; parent = parent.Parent)
                        parents.Add(parent.Rest);

                bindingSources[slot] = new NativeSequence.Source
                {
                    Rest = target.Source.Rest,
                    Start = start,
                    Count = parents.Count - start,
                    Human = target.Source.Human is null ? 0 : 1
                };
            }

            fixed (Transform3D* ancestors = CollectionsMarshal.AsSpan(parents))
            {
                fixed (NativeSequence.Target* tracks = _tracks)
                {
                    fixed (NativeSequence.Source* input = bindingSources)
                    {
                        NativeSequence.Runtime->BindTargets(_character?.Handle ?? 0, tracks, input, new NativeSequence.Ancestors((nint)ancestors, targets.Count));
                    }
                }
            }

            for (var slot = 0; slot < targets.Count; slot++)
            {
                ref readonly NativeSequence.Source source = ref bindingSources[slot];

                if (source.Result == NativeSequence.BindResult.InvalidHeight)
                    throw new InvalidDataException("VRMA hips must be above the ground.");

                if (source.Result != NativeSequence.BindResult.Success)
                    throw new InvalidDataException($"Incompatible rest transform for '{targets[slot].Source.Name}'. Check units and axes.");

                if (_character is not null && source.Human == 0)
                    Validate(targets[slot], source.Parent < 0 ? null : _character.GetBoneName(source.Parent));

                if (targets[slot].Part is >= 0 and var frame && entry.Item.Parts.TryGetValue(frame, out PoserPart part))
                {
                    // Validate the unedited rest pose first, then retarget the clip onto the edited part.
                    ref NativeSequence.Target track = ref _tracks[slot];
                    track.Rest *= part.Offset;
                    track.Orientation = track.Rest.Basis.GetRotationQuaternion();
                    track.Size = track.Rest.Basis.Scale;
                    track.ScaleRatio = track.Size / source.Rest.Basis.Scale;
                }
            }
        }

        internal Node3D? Grip { get; }

        internal void AddObjects(HashSet<NativeSequence.ObjectJoint> targets)
        {
            foreach (ref readonly NativeSequence.Target track in _tracks.AsSpan())
                targets.Add(new NativeSequence.ObjectJoint(track.Spatial, track.Index));
        }

        private static void Validate(Target target, string? parent)
        {
            Joint joint = target.Source;

            if (parent != null && joint.Parent != null && joint.Parent.Name != parent)
                throw new InvalidDataException($"'{joint.Name}' expects parent '{joint.Parent.Name}', found '{parent}'.");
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
            {
                fixed (Vector4* samples = _motion._samples)
                {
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

        private sealed record Target(Joint Source, int Index, Node3D? Spatial, Transform3D Rest)
        {
            internal int Part { get; init; } = -1;
        }
    }
}