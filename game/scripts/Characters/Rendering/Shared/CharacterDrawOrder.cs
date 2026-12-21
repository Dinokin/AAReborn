using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using Godot;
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
    private readonly Dictionary<Node, int> _indices = [];
    private readonly List<NativeFace.DrawTransform> _transforms = [];
    private ulong _indexedRevision;
    private bool _treeChanged = true;
    private Viewport _viewport = null!;

    internal Func<Camera3D?>? SortingCamera { get; init; }

    internal DirectionalLight3D? DirectionalShadowLight { get; init; }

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
        _transforms.Clear();
        _frames.Clear();
    }

    internal static Environment CreateDisplayEnvironment() => new()
    {
        AdjustmentEnabled = true,
        AdjustmentColorCorrection = DisplayColorCorrection.Value
    };

    private static ImageTexture CreateDisplayColorCorrection()
    {
        // Ordered passes already blend display RGB. Cancel the SDR conversion at the final resolve.
        using var image = Image.CreateEmpty(DisplayColorSamples, 1, false, Image.Format.Rgbf);

        for (var sample = 0; sample < DisplayColorSamples; sample++)
        {
            float level = (sample + 0.5f) / DisplayColorSamples;
            image.SetPixel(sample, 0, new Color(level, level, level).SrgbToLinear());
        }

        return ImageTexture.CreateFromImage(image);
    }

    internal static void PrepareThumbnail(Node3D model, Camera3D camera)
    {
        var frames = new DrawQueue();
        DrawView view = View(camera);
        CollectFrames(model, Transform3D.Identity, view, frames);
        frames.Apply(view.Transform.Origin, detachedThumbnail: true);
    }

    internal static MeshInstance3D EncodeBackdrop(Camera3D camera)
    {
        var backdrop = new MeshInstance3D
        {
            Mesh = new QuadMesh
            {
                Size = new Vector2(2, 2)
            },
            Position = Vector3.Forward * (camera.Near + 1f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://game/shaders/characters/character_backdrop_color.gdshader"),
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

        if (_branches.Count <= 1)
            return;

        DrawView view = View(camera);
        Span<DrawBranch> branches = CollectionsMarshal.AsSpan(_branches);
        Span<NativeFace.DrawTransform> transforms = CollectionsMarshal.AsSpan(_transforms);
        NativeFace.UpdateTransforms(transforms);

        for (var index = 1; index < branches.Length; index++)
        {
            if (transforms[index].Visible != 0 && branches[index].Node is OrderedCharacterMesh mesh)
                _frames.Add(mesh, transforms[index].World, view);
        }

        _frames.Apply(view.Transform.Origin, DirectionalShadowLight?.ShadowEnabled ?? true);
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

    private void IndexViewport()
    {
        _indexedRevision = OrderedCharacterMesh.TreeRevision;
        _branches.Clear();
        _transforms.Clear();
        _branches.Add(new DrawBranch(_viewport, 0));

        _transforms.Add(new NativeFace.DrawTransform
        {
            Visible = 1,
            World = Transform3D.Identity
        });

        // Godot returns group members in tree order. Visit each shared ancestor once, parent first.
        foreach (Node mesh in GetTree().GetNodesInGroup(OrderedCharacterMesh.DrawGroup))
        {
            if (mesh.GetViewport() == _viewport)
                IndexBranch(mesh);
        }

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
        _branches.Add(new DrawBranch(node, node.GetIndex()));

        _transforms.Add(new NativeFace.DrawTransform
        {
            Instance = node is Node3D ? node.GetInstanceId() : 0,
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
            frames.Add(mesh, world, view);

            return;
        }

        int childCount = node.GetChildCount();

        for (var index = 0; index < childCount; index++)
            CollectFrames(node.GetChild(index), world, view, frames);
    }

    private sealed class DrawQueue
    {
        private readonly List<NativeFace.DrawBounds> _bounds = [];
        private readonly List<NativeFace.DrawCommand> _commands = [];
        private readonly List<DrawFrame> _frames = [];
        private readonly List<NativeFace.DrawKey> _keys = [];
        private readonly List<int> _order = [];
        private readonly List<NativeFace.DrawSurface> _surfaces = [];

        internal void Clear()
        {
            _frames.Clear();
            _keys.Clear();
            _bounds.Clear();
            _commands.Clear();
            _surfaces.Clear();
        }

        internal void Add(OrderedCharacterMesh mesh, Transform3D world, DrawView view)
        {
            Vector3 displacement = world.Origin - view.Transform.Origin;
            float depth = view.OrthographicNear is { } near ? -view.Transform.Basis.Z.Dot(displacement) - near : displacement.Length();
            _frames.Add(new DrawFrame(mesh, depth));

            if (mesh.SortedDraw is { } sorted)
            {
                _bounds.Add(mesh.DrawBounds(_keys.Count, sorted, world));
                _keys.Add(new NativeFace.DrawKey(NativeFace.DrawGroup.Camera, sorted.Priority, 0));
            }
            else if (mesh.Stencil.Operation(false) == XxStencilOperation.Read)
            {
                _keys.Add(new NativeFace.DrawKey(NativeFace.DrawGroup.Stencil, 0, 0));
            }
            else
            {
                _keys.Add(default);
            }
        }

        internal unsafe void Apply(Vector3 eye, bool directionalShadows = true, bool detachedThumbnail = false)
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

            foreach (DrawFrame frame in _frames)
                _commands.Add(detachedThumbnail ? default : frame.Mesh.QueueDraws(_surfaces, frame.Depth, directionalShadows));

            fixed (NativeFace.DrawCommand* commands = CollectionsMarshal.AsSpan(_commands))
            {
                fixed (NativeFace.DrawSurface* surfaces = CollectionsMarshal.AsSpan(_surfaces))
                {
                    fixed (NativeFace.DrawKey* keys = CollectionsMarshal.AsSpan(_keys))
                    {
                        fixed (NativeFace.DrawBounds* bounds = CollectionsMarshal.AsSpan(_bounds))
                        {
                            fixed (int* order = CollectionsMarshal.AsSpan(_order))
                            {
                                var batch = new NativeFace.DrawBatch
                                {
                                    Commands = commands,
                                    Surfaces = surfaces,
                                    Keys = keys,
                                    Order = order,
                                    Bounds = bounds,
                                    Count = count,
                                    BoundsCount = _bounds.Count,
                                    Eye = eye
                                };

                                NativeFace.DrawCursor cursor = default;

                                while (cursor.Frame < count)
                                {
                                    if (cursor.Frame == 0 || commands[order[cursor.Frame]].Source.Instance != 0)
                                        cursor = NativeFace.Runtime->SubmitDraws(&batch, cursor);

                                    if (cursor.Frame < 0)
                                        throw new InvalidOperationException($"Failed to resolve draw bounds for character joint {cursor.Offset}.");

                                    if (cursor.Frame == count)
                                        break;

                                    // Only changed resources need managed surface construction and material binding.
                                    DrawFrame frame = _frames[order[cursor.Frame]];
                                    int offset = frame.Mesh.SubmitDraws(frame.Depth, cursor.Offset, directionalShadows, detachedThumbnail);
                                    cursor = new NativeFace.DrawCursor(cursor.Frame + 1, offset);
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    private readonly record struct DrawFrame(OrderedCharacterMesh Mesh, float Depth);
    private readonly record struct DrawView(Transform3D Transform, float? OrthographicNear);

    private readonly record struct DrawBranch(Node Node, int Sibling);
}