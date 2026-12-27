using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;
using Environment = Godot.Environment;

namespace AAReborn.Characters.Rendering.Shared;

internal enum CharacterDrawPass
{
    Early,
    OrderedEarly,
    SortByCamera,
    SortWithoutDepthTest
}

internal sealed partial class CharacterDrawOrder : Node
{
    private const int DisplayColorSamples = 4096;
    private static readonly Lazy<ImageTexture> DisplayColorCorrection = new(CreateDisplayColorCorrection);
    private readonly List<DrawBranch> _branches = [];
    private readonly DrawQueue _frames = new();
    private readonly HashSet<Node> _indexedParents = [];
    private readonly System.Collections.Generic.Dictionary<Node, int> _indices = [];
    private readonly List<NativeFace.DrawTransform> _transforms = [];
    private ulong _indexedRevision;
    private OrderedCharacterMesh.ViewportMeshes _meshes = null!;
    private bool _treeChanged = true;
    private Viewport _viewport = null!;

    internal Func<Camera3D?>? SortingCamera { get; init; }

    internal DirectionalLight3D? DirectionalShadowLight { get; init; }

    internal Func<bool>? HasOtherLightReceivers { get; init; }

    public override void _EnterTree()
    {
        _viewport = GetViewport();
        _meshes = OrderedCharacterMesh.InViewport(_viewport);
        RenderingServer.FramePreDraw += UpdateOrder;
    }

    public override void _Ready()
    {
        // DEVIATION: original AA2 shows color steps across smooth skin; now dither the character view's final color. Reason: reduce visible bands in close-ups.
        _viewport.UseDebanding = true;
    }

    public override void _ExitTree()
    {
        RenderingServer.FramePreDraw -= UpdateOrder;
        UnsubscribeParents();
        InvalidateBranches();
        _branches.Clear();
        _transforms.Clear();
        _frames.Clear();
        _frames.Bounds.Clear();
    }

    internal static Environment CreateDisplayEnvironment() => new()
    {
        AdjustmentEnabled = true,
        AdjustmentColorCorrection = DisplayColorCorrection.Value
    };

    private static ImageTexture CreateDisplayColorCorrection()
    {
        // Ordered passes already blend display RGB. Cancel the SDR conversion at the final resolve.
        Vector3[] samples = GC.AllocateUninitializedArray<Vector3>(DisplayColorSamples);

        for (var sample = 0; sample < DisplayColorSamples; sample++)
        {
            float level = (sample + 0.5f) / DisplayColorSamples;
            float linear = new Color(level, 0, 0).SrgbToLinear().R;
            samples[sample] = new Vector3(linear, linear, linear);
        }

        using var image = Image.CreateFromData(DisplayColorSamples, 1, false, Image.Format.Rgbf, MemoryMarshal.AsBytes(samples.AsSpan()));

        return ImageTexture.CreateFromImage(image);
    }

    internal static void PrepareThumbnail(Node3D model, Camera3D camera, DrawQueue frames)
    {
        try
        {
            DrawView view = View(camera);
            CollectFrames(model, Transform3D.Identity, view, frames);

            if (frames.Bounds.Count != 0)
                NativeFace.UpdateTransforms([], CollectionsMarshal.AsSpan(frames.Bounds), 0, view.Transform.Origin);

            frames.Apply(detachedThumbnail: true);
        }
        finally
        {
            frames.Clear();
            frames.Bounds.Clear();
        }
    }

    internal static MeshInstance3D EncodeBackdrop(Camera3D camera) => AddBackdrop(camera, new ShaderMaterial
    {
        Shader = GD.Load<Shader>("res://game/shaders/characters/character_backdrop_color.gdshader"),
        RenderPriority = (int)Material.RenderPriorityMin
    });

    internal static MeshInstance3D AddBackdrop(Camera3D camera, ShaderMaterial material)
    {
        var backdrop = new MeshInstance3D
        {
            Mesh = new QuadMesh
            {
                Size = new Vector2(2, 2)
            },
            Position = Vector3.Forward * (camera.Near + 1f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = material
        };

        camera.AddChild(backdrop);

        return backdrop;
    }

    private void UpdateOrder()
    {
        if ((SortingCamera is null && _viewport is SubViewport { RenderTargetUpdateMode: SubViewport.UpdateMode.Disabled }) || (SortingCamera?.Invoke() ?? _viewport.GetCamera3D()) is not { } camera)
            return;

        if (_indexedRevision != _meshes.Revision || (_treeChanged && (_branches.Count == 0 || BranchOrderChanged())))
            IndexViewport();

        _treeChanged = false;

        _frames.Clear();

        if (_branches.Count > 1)
            ApplyDrawOrder(camera);

        if (HasOtherLightReceivers is not null && DirectionalShadowLight is { } light)
        {
            bool needed = _meshes.LiquidEffects != 0 || _frames.NeedsDirectionalLight || HasOtherLightReceivers();

            if (light.Visible != needed)
                light.Visible = needed;
        }
    }

    private void ApplyDrawOrder(Camera3D camera)
    {
        Span<DrawBranch> branches = CollectionsMarshal.AsSpan(_branches);
        Span<NativeFace.DrawTransform> transforms = CollectionsMarshal.AsSpan(_transforms);
        NativeFace.UpdateTransforms(transforms, CollectionsMarshal.AsSpan(_frames.Bounds), camera.GetInstanceId(), default);

        for (var index = 1; index < branches.Length; index++)
        {
            if (transforms[index].Visible != 0 && branches[index].Node is OrderedCharacterMesh mesh)
            {
                mesh.UpdateMirroring(in transforms[index].World.Basis, branches[index].SpatialChain);
                _frames.Add(mesh, transforms[index].Depth, branches[index].Bounds);
            }
        }

        _frames.Apply(DirectionalShadowLight?.ShadowEnabled ?? true);
    }

    private void InvalidateBranches()
    {
        _treeChanged = true;
    }

    private bool BranchOrderChanged()
    {
        Span<DrawBranch> branches = CollectionsMarshal.AsSpan(_branches);

        for (var index = 1; index < branches.Length; index++)
        {
            ref readonly DrawBranch branch = ref branches[index];

            if (branch.Node.GetIndex() != branch.Sibling)
                return true;
        }

        return false;
    }

    private void UnsubscribeParents()
    {
        foreach (Node parent in _indexedParents)
        {
            if (IsInstanceValid(parent))
                parent.ChildOrderChanged -= InvalidateBranches;
        }

        _indexedParents.Clear();
    }

    private void IndexViewport()
    {
        UnsubscribeParents();
        _indexedRevision = _meshes.Revision;
        _branches.Clear();
        _transforms.Clear();
        _frames.Bounds.Clear();
        _branches.Add(new DrawBranch(_viewport, 0, -1, true));

        _transforms.Add(new NativeFace.DrawTransform
        {
            Visible = 1,
            World = Transform3D.Identity
        });

        // Godot returns group members in tree order. Visit each shared ancestor once, parent first.
        Array<Node> meshes = GetTree().GetNodesInGroup(_meshes.Group);
        using var meshStorage = (Array)meshes;

        foreach (Node mesh in meshes)
            IndexBranch(mesh);

        _indices.Clear();
    }

    private int IndexBranch(Node node)
    {
        if (_indices.TryGetValue(node, out int existing))
            return existing;

        Node parent = node.GetParent();
        int parentIndex = parent == _viewport ? 0 : IndexBranch(parent);

        if (parentIndex < 0 || parent is OrderedCharacterMesh || (parent == _viewport && node is not Node3D))
            return -1;

        if (_indexedParents.Add(parent))
            parent.ChildOrderChanged += InvalidateBranches;

        int index = _branches.Count;
        int bounds = node is OrderedCharacterMesh mesh ? _frames.IndexBounds(mesh, Transform3D.Identity, index) : -1;

        // Godot resets transform inheritance at a non-spatial parent. The sort batch carries its ancestors through.
        bool spatialChain = _branches[parentIndex].SpatialChain && node is Node3D { TopLevel: false };
        _branches.Add(new DrawBranch(node, node.GetIndex(), bounds, spatialChain));

        _transforms.Add(new NativeFace.DrawTransform
        {
            Instance = node is Node3D ? node.GetInstanceId() : 0,
            Drawable = node is OrderedCharacterMesh ? 1 : 0,
            Parent = parentIndex
        });

        _indices.Add(node, index);

        return index;
    }

    private static DrawView View(Camera3D camera) => new(camera.IsInsideTree() ? camera.GetCameraTransform() : camera.Transform, camera.Projection == Camera3D.ProjectionType.Orthogonal ? camera.Near : null);

    private static void CollectFrames(Node node, Transform3D parent, DrawView view, DrawQueue frames)
    {
        if (node is Viewport || node is Node3D { Visible: false })
            return;

        Transform3D world = node is Node3D spatial ? parent * spatial.Transform : parent;

        if (node is OrderedCharacterMesh mesh)
        {
            Vector3 displacement = world.Origin - view.Transform.Origin;
            float depth = view.OrthographicNear is { } near ? -view.Transform.Basis.Z.Dot(displacement) - near : displacement.Length();
            frames.Add(mesh, depth, frames.IndexBounds(mesh, world, 0));

            return;
        }

        int childCount = node.GetChildCount();

        for (var index = 0; index < childCount; index++)
            CollectFrames(node.GetChild(index), world, view, frames);
    }

    internal sealed class DrawQueue
    {
        internal readonly List<NativeFace.DrawBounds> Bounds = [];
        private readonly List<NativeFace.DrawCommand> _commands = [];
        private readonly Comparison<int> _compare;
        private readonly List<DrawFrame> _frames = [];
        private readonly List<int> _order = [];
        private readonly List<NativeFace.DrawSurface> _surfaces = [];

        internal DrawQueue() => _compare = Compare;

        internal bool NeedsDirectionalLight { get; private set; }

        internal void Clear()
        {
            NeedsDirectionalLight = false;
            _frames.Clear();
            _commands.Clear();
            _surfaces.Clear();
        }

        internal int IndexBounds(OrderedCharacterMesh mesh, Transform3D world, int branch)
        {
            if (mesh.SortedDraw is not { } sorted)
                return -1;

            NativeFace.DrawBounds bounds = mesh.DrawBounds(sorted, world);
            bounds.Branch = branch;
            Bounds.Add(bounds);

            return Bounds.Count - 1;
        }

        internal void Add(OrderedCharacterMesh mesh, float depth, int bounds)
        {
            if (mesh.SortedDraw is { } sorted)
            {
                _frames.Add(new DrawFrame(mesh, depth, DrawGroup.Camera, sorted.Priority)
                {
                    Bounds = bounds
                });
            }
            else
            {
                DrawGroup group = mesh.Stencil.Operation(false) == XxStencilOperation.Read ? DrawGroup.Stencil : DrawGroup.Early;
                _frames.Add(new DrawFrame(mesh, depth, group, 0));
            }
        }

        private int Compare(int left, int right)
        {
            Span<DrawFrame> frames = CollectionsMarshal.AsSpan(_frames);
            ref readonly DrawFrame first = ref frames[left];
            ref readonly DrawFrame second = ref frames[right];

            if (first.Group != second.Group)
                return (int)first.Group - (int)second.Group;

            if (first.Group != DrawGroup.Camera)
                return left - right;

            if (first.Priority != second.Priority)
                return second.Priority.CompareTo(first.Priority);

            Span<NativeFace.DrawBounds> bounds = CollectionsMarshal.AsSpan(Bounds);
            int distance = bounds[second.Bounds].Distance.CompareTo(bounds[first.Bounds].Distance);

            return distance != 0 ? distance : right - left;
        }

        private void Sort(Span<int> order)
        {
            // Repair last frame's order, bounding insertion work after a camera cut.
            var moves = 0;

            for (var index = 1; index < order.Length; index++)
            {
                int current = order[index];
                int position = index;

                while (position > 0 && Compare(current, order[position - 1]) < 0)
                {
                    order[position] = order[position - 1];
                    position--;

                    if (++moves == order.Length)
                    {
                        order[position] = current;
                        order.Sort(_compare);

                        return;
                    }
                }

                order[position] = current;
            }
        }

        internal unsafe void Apply(bool directionalShadows = true, bool detachedThumbnail = false)
        {
            int count = _frames.Count;

            if (count == 0)
                return;

            if (_order.Count != count)
            {
                _order.Clear();
                _order.EnsureCapacity(count);

                for (var index = 0; index < count; index++)
                    _order.Add(index);
            }

            _commands.EnsureCapacity(count);
            var lightReceivers = 0;

            foreach (DrawFrame frame in _frames)
            {
                _commands.Add(frame.Mesh.QueueDraws(_surfaces, frame.Depth, directionalShadows, detachedThumbnail));

                if (frame.Mesh.NeedsDirectionalLight)
                    lightReceivers++;
            }

            Span<int> order = CollectionsMarshal.AsSpan(_order);
            Sort(order);

            fixed (NativeFace.DrawCommand* commands = CollectionsMarshal.AsSpan(_commands))
            {
                fixed (NativeFace.DrawSurface* surfaces = CollectionsMarshal.AsSpan(_surfaces))
                {
                    fixed (int* indices = order)
                    {
                        var batch = new NativeFace.DrawBatch
                        {
                            Commands = commands,
                            Surfaces = surfaces,
                            Order = indices,
                            Count = count
                        };

                        NativeFace.DrawCursor cursor = default;

                        while (cursor.Frame < count)
                        {
                            if (commands[order[cursor.Frame]].Source.Instance != 0)
                                cursor = NativeFace.Runtime->SubmitDraws(&batch, cursor);

                            if (cursor.Frame == count)
                                break;

                            // Only changed resources need managed surface construction and material binding.
                            DrawFrame frame = _frames[order[cursor.Frame]];
                            bool neededLight = frame.Mesh.NeedsDirectionalLight;
                            int offset = frame.Mesh.SubmitDraws(frame.Depth, cursor.Offset, directionalShadows, detachedThumbnail);

                            if (neededLight != frame.Mesh.NeedsDirectionalLight)
                                lightReceivers += neededLight ? -1 : 1;

                            cursor = new NativeFace.DrawCursor(cursor.Frame + 1, offset);
                        }
                    }
                }
            }

            NeedsDirectionalLight = lightReceivers != 0;
        }
    }

    private enum DrawGroup
    {
        Early,
        Stencil,
        Camera
    }

    private readonly record struct DrawFrame(OrderedCharacterMesh Mesh, float Depth, DrawGroup Group, int Priority)
    {
        internal int Bounds { get; init; }
    }

    private readonly record struct DrawView(Transform3D Transform, float? OrthographicNear);

    private readonly record struct DrawBranch(Node Node, int Sibling, int Bounds, bool SpatialChain);
}