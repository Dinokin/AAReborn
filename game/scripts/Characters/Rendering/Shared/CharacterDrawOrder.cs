using System.Runtime.InteropServices;
using Godot;
using AAReborn.Formats.Original.Models;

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
    private readonly Dictionary<Node, int> _indices = [];
    private ulong _indexedRevision;
    private bool _treeChanged = true;
    private Viewport _viewport = null!;

    internal Func<Camera3D?>? SortingCamera { get; init; }

    internal DirectionalLight3D? DirectionalShadowLight
    {
        get; init;
    }

    public override void _EnterTree()
    {
        _viewport = GetViewport();
        GetTree().TreeChanged += InvalidateBranches;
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
        GetTree().TreeChanged -= InvalidateBranches;
        InvalidateBranches();
        _branches.Clear();
        _frames.Clear();
    }

    internal static Godot.Environment CreateDisplayEnvironment()
    {
        return new Godot.Environment
        {
            AdjustmentEnabled = true,
            AdjustmentColorCorrection = DisplayColorCorrection.Value
        };
    }

    private static ImageTexture CreateDisplayColorCorrection()
    {
        // Ordered passes already blend display RGB. Cancel the SDR conversion at the final resolve.
        using var image = Image.CreateEmpty(DisplayColorSamples, 1, false, Image.Format.Rgbf);
        for (int sample = 0; sample < DisplayColorSamples; sample++)
        {
            float level = (sample + 0.5f) / DisplayColorSamples;
            image.SetPixel(sample, 0, new Color(level, level, level).SrgbToLinear());
        }

        return ImageTexture.CreateFromImage(image);
    }

    internal static void PrepareThumbnail(Node3D model, Camera3D camera)
    {
        var frames = new DrawQueue();
        CollectFrames(model, Transform3D.Identity, View(camera), frames);
        frames.Apply(detachedThumbnail: true);
    }

    internal static MeshInstance3D EncodeBackdrop(Camera3D camera)
    {
        var backdrop = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(2, 2) },
            Position = Vector3.Forward * (camera.Near + 1f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://game/shaders/character_backdrop_color.gdshader"),
                RenderPriority = (int)Material.RenderPriorityMin
            }
        };
        camera.AddChild(backdrop);

        return backdrop;
    }

    private void UpdateOrder()
    {
        if ((SortingCamera is null && _viewport is SubViewport { RenderTargetUpdateMode: SubViewport.UpdateMode.Disabled }) || (SortingCamera?.Invoke() ?? _viewport.GetCamera3D()) is not { } camera)
            return;

        if (_treeChanged)
        {
            if (_branches.Count == 0 || _indexedRevision != OrderedCharacterMesh.TreeRevision || BranchOrderChanged())
                IndexViewport();

            _treeChanged = false;
        }

        _frames.Clear();
        DrawView view = View(camera);
        Span<DrawBranch> branches = CollectionsMarshal.AsSpan(_branches);

        for (var index = 1; index < branches.Length; index++)
        {
            ref DrawBranch branch = ref branches[index];
            ref DrawBranch parent = ref branches[branch.Parent];
            branch.Visible = parent.Visible && branch.Node is not Node3D { Visible: false };

            if (!branch.Visible)
                continue;

            branch.World = branch.Node is Node3D spatial ? parent.World * spatial.Transform : parent.World;

            if (branch.Node is OrderedCharacterMesh mesh)
                _frames.Add(mesh, branch.World, view);
        }

        _frames.Apply(DirectionalShadowLight?.ShadowEnabled ?? true);
    }

    private void InvalidateBranches()
    {
        _treeChanged = true;
    }

    private bool BranchOrderChanged()
    {
        var branches = CollectionsMarshal.AsSpan(_branches);
        for (var index = 1; index < branches.Length; index++)
        {
            ref readonly var branch = ref branches[index];
            if (branch.Node.GetIndex() != branch.Sibling)
                return true;
        }

        return false;
    }

    private void IndexViewport()
    {
        _indexedRevision = OrderedCharacterMesh.TreeRevision;
        _branches.Clear();
        _branches.Add(new DrawBranch(_viewport, 0, 0) { Visible = true, World = Transform3D.Identity });

        // Godot returns group members in tree order. Visit each shared ancestor once, parent first.
        foreach (Node mesh in GetTree().GetNodesInGroup(OrderedCharacterMesh.DrawGroup))
            if (mesh.GetViewport() == _viewport)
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

        int index = _branches.Count;
        _branches.Add(new DrawBranch(node, parentIndex, node.GetIndex()));
        _indices.Add(node, index);

        return index;
    }

    private static DrawView View(Camera3D camera)
    {
        return new(camera.IsInsideTree() ? camera.GetCameraTransform() : camera.Transform, camera.Projection == Camera3D.ProjectionType.Orthogonal ? camera.Near : null);
    }

    private static void CollectFrames(Node node, Transform3D parent, DrawView view, DrawQueue frames)
    {
        if (node is Viewport || node is Node3D { Visible: false })
            return;

        Transform3D world = node is Node3D spatial ? parent * spatial.Transform : parent;

        if (node is OrderedCharacterMesh mesh)
        {
            frames.Add(mesh, world, view);

            return;
        }

        int childCount = node.GetChildCount();

        for (var index = 0; index < childCount; index++)
            CollectFrames(node.GetChild(index), world, view, frames);
    }

    private sealed class DrawQueue
    {
        private readonly List<CameraFrame> _camera = [];
        private readonly Comparison<int> _compare;
        private readonly List<DrawFrame> _early = [];
        private readonly List<int> _order = [];
        private readonly List<DrawFrame> _readers = [];

        internal DrawQueue()
        {
            _compare = Compare;
        }

        internal void Clear()
        {
            _early.Clear();
            _readers.Clear();
            _camera.Clear();
        }

        internal void Add(OrderedCharacterMesh mesh, Transform3D world, DrawView view)
        {
            Vector3 displacement = world.Origin - view.Transform.Origin;
            float depth = view.OrthographicNear is { } near ? -view.Transform.Basis.Z.Dot(displacement) - near : displacement.Length();
            var frame = new DrawFrame(mesh, depth);

            if (mesh.SortedDraw is { } sorted)
                _camera.Add(new CameraFrame(frame, sorted.Priority, mesh.DistanceToBounds(world, view.Transform.Origin)));
            else if (mesh.Stencil.Operation(false) == XxStencilOperation.Read)
                _readers.Add(frame);
            else
                _early.Add(frame);
        }

        internal void Apply(bool directionalShadows = true, bool detachedThumbnail = false)
        {
            SortCamera();
            var drawIndex = 0;

            foreach (DrawFrame frame in _early)
                drawIndex = frame.Mesh.SubmitDraws(frame.Depth, drawIndex, directionalShadows, detachedThumbnail);

            foreach (DrawFrame frame in _readers)
                drawIndex = frame.Mesh.SubmitDraws(frame.Depth, drawIndex, directionalShadows, detachedThumbnail);

            foreach (int index in _order)
            {
                DrawFrame frame = _camera[index].Frame;
                drawIndex = frame.Mesh.SubmitDraws(frame.Depth, drawIndex, directionalShadows, detachedThumbnail);
            }
        }

        private void SortCamera()
        {
            int count = _camera.Count;

            if (_order.Count != count)
            {
                _order.Clear();
                _order.EnsureCapacity(count);

                for (var index = 0; index < count; index++)
                    _order.Add(index);

                _order.Sort(_compare);

                return;
            }

            // Repair the previous permutation, bounding insertion work on cuts and large visibility changes.
            Span<int> order = CollectionsMarshal.AsSpan(_order);
            int remaining = count;

            for (var index = 1; index < count; index++)
            {
                int current = order[index];
                int position = index;

                while (position > 0 && Compare(current, order[position - 1]) < 0)
                {
                    order[position] = order[position - 1];
                    position--;

                    if (--remaining == 0)
                    {
                        order[position] = current;
                        _order.Sort(_compare);

                        return;
                    }
                }

                order[position] = current;
            }
        }

        private int Compare(int left, int right)
        {
            CameraFrame first = _camera[left];
            CameraFrame second = _camera[right];
            int priority = second.Priority.CompareTo(first.Priority);

            if (priority != 0)
                return priority;

            int distance = second.Distance.CompareTo(first.Distance);

            return distance == 0 ? right.CompareTo(left) : distance;
        }
    }

    private readonly record struct DrawFrame(OrderedCharacterMesh Mesh, float Depth);
    private readonly record struct CameraFrame(DrawFrame Frame, byte Priority, float Distance);
    private readonly record struct DrawView(Transform3D Transform, float? OrthographicNear);

    private struct DrawBranch(Node node, int parent, int sibling)
    {
        internal readonly Node Node = node;
        internal readonly int Parent = parent;
        internal readonly int Sibling = sibling;
        internal Transform3D World;
        internal bool Visible;
    }
}