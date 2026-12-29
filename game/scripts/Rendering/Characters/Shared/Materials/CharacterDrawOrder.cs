using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

namespace AAReborn.Rendering.Characters.Shared.Materials;

internal enum CharacterDrawPass
{
    Early,
    OrderedEarly,
    SortByCamera,
    SortWithoutDepthTest
}

internal sealed partial class CharacterDrawOrder : Node
{
    private readonly List<DrawBranch> _branches = [];
    private readonly DrawQueue _frames = new();
    private readonly HashSet<Node> _indexedParents = [];
    private readonly System.Collections.Generic.Dictionary<Node, int> _indices = [];
    private readonly List<NativeRendering.DrawTransform> _transforms = [];
    private ulong _indexedRevision;
    private OrderedCharacterMesh.ViewportMeshes _meshes = null!;
    private ulong _pipelineRevision;
    private bool _supportsPipelinePreparation;
    private bool _treeChanged = true;
    private Viewport _viewport = null!;

    internal Func<Camera3D?>? SortingCamera { get; init; }

    internal DirectionalLight3D? DirectionalShadowLight { get; init; }

    internal Func<bool>? HasOtherLightReceivers { get; init; }
    internal Func<bool>? ReadsScreen { get; init; }

    public override unsafe void _EnterTree()
    {
        _viewport = GetViewport();
        _meshes = OrderedCharacterMesh.InViewport(_viewport);
        _supportsPipelinePreparation = NativeRendering.Runtime->SupportsPipelinePreparation() != 0;
        RenderingServer.FramePreDraw += UpdateOrder;
        NativeRendering.Runtime->OrderGarmentUploads();
    }

    public override void _Ready()
    {
        // DEVIATION: original AA2 shows color steps across smooth skin; now dither the character view's final color. Reason: reduce visible bands in close-ups.
        _viewport.UseDebanding = true;
    }

    public override void _ExitTree()
    {
        _meshes.Outlines?.Reset();
        RenderingServer.FramePreDraw -= UpdateOrder;
        UnsubscribeParents();
        InvalidateBranches();
        _branches.Clear();
        _transforms.Clear();
        _frames.Clear();
        _frames.Bounds.Clear();
    }

    internal static void PrepareThumbnail(Node3D model, Camera3D camera, DrawQueue frames)
    {
        try
        {
            DrawView view = View(camera);
            CollectFrames(model, Transform3D.Identity, view, frames);

            if (frames.Bounds.Count != 0)
                NativeRendering.UpdateTransforms([], CollectionsMarshal.AsSpan(frames.Bounds), 0, view.Transform.Origin);

            frames.Apply(detachedThumbnail: true);
        }
        finally
        {
            frames.Clear();
            frames.Bounds.Clear();
        }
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

            // Directional lighting changes the specialization. Screen reads disable the post subpass for the entire viewport.
            if (_supportsPipelinePreparation && !needed && _pipelineRevision != _indexedRevision && ReadsScreen?.Invoke() != true && _frames.PreparePipelines(_viewport))
                _pipelineRevision = _indexedRevision;
        }
    }

    private void ApplyDrawOrder(Camera3D camera)
    {
        Span<DrawBranch> branches = CollectionsMarshal.AsSpan(_branches);
        Span<NativeRendering.DrawTransform> transforms = CollectionsMarshal.AsSpan(_transforms);
        ulong cameraId = camera.GetInstanceId();
        NativeRendering.UpdateTransforms(transforms, CollectionsMarshal.AsSpan(_frames.Bounds), cameraId, default);

        for (var index = 1; index < branches.Length; index++)
        {
            if (transforms[index].Visible != 0 && branches[index].Node is OrderedCharacterMesh mesh)
            {
                mesh.UpdateMirroring(in transforms[index].World.Basis, branches[index].SpatialChain);
                _frames.Add(mesh, transforms[index].Depth, branches[index].Bounds);
            }
        }

        _frames.Apply(DirectionalShadowLight?.ShadowEnabled ?? true, outlines: _meshes.Outlines, camera: cameraId);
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

        _transforms.Add(new NativeRendering.DrawTransform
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

        _transforms.Add(new NativeRendering.DrawTransform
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
        internal readonly List<NativeRendering.DrawBounds> Bounds = [];
        private readonly List<NativeRendering.DrawCommand> _commands = [];
        private readonly Comparison<int> _compare;
        private readonly List<DrawFrame> _frames = [];
        private readonly List<int> _order = [];
        private readonly List<nint> _skinning = [];
        private readonly List<NativeRendering.DrawSurface> _surfaces = [];
        private int _earlyCount;
        private int _stencilCount;

        internal DrawQueue() => _compare = Compare;

        internal bool NeedsDirectionalLight { get; private set; }

        internal unsafe bool PreparePipelines(Viewport viewport)
        {
            if (_frames.Count == 0)
                return false;

            // Include newly bound surfaces as well as draws that reused their previous submission.
            _surfaces.Clear();

            foreach (DrawFrame frame in _frames)
                _surfaces.AddRange(frame.Mesh.DrawSurfaces);

            fixed (NativeRendering.DrawSurface* surfaces = CollectionsMarshal.AsSpan(_surfaces))
            {
                NativeRendering.Runtime->PreparePipelines(surfaces, _surfaces.Count, viewport.GetInstanceId());
            }

            return true;
        }

        internal void Clear()
        {
            NeedsDirectionalLight = false;
            _earlyCount = 0;
            _stencilCount = 0;
            _frames.Clear();
            _commands.Clear();
            _surfaces.Clear();
        }

        internal int IndexBounds(OrderedCharacterMesh mesh, Transform3D world, int branch)
        {
            if (mesh.SortedDraw is not { } sorted)
                return -1;

            NativeRendering.DrawBounds bounds = mesh.DrawBounds(sorted, world);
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

                if (group == DrawGroup.Early)
                    _earlyCount++;
                else
                    _stencilCount++;

                _frames.Add(new DrawFrame(mesh, depth, group, 0));
            }
        }

        private int Compare(int left, int right)
        {
            Span<DrawFrame> frames = CollectionsMarshal.AsSpan(_frames);
            ref readonly DrawFrame first = ref frames[left];
            ref readonly DrawFrame second = ref frames[right];

            if (first.Priority != second.Priority)
                return second.Priority.CompareTo(first.Priority);

            Span<NativeRendering.DrawBounds> bounds = CollectionsMarshal.AsSpan(Bounds);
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

        internal unsafe void Apply(bool directionalShadows = true, bool detachedThumbnail = false, OrderedCharacterMesh.OutlineOrder? outlines = null, ulong camera = 0)
        {
            int count = _frames.Count;

            if (count == 0)
            {
                outlines?.Reset();

                return;
            }

            int cameraStart = _earlyCount + _stencilCount;
            bool rebuildCamera = _order.Count != count;

            if (rebuildCamera)
                CollectionsMarshal.SetCount(_order, count);

            Span<int> order = CollectionsMarshal.AsSpan(_order);
            ReadOnlySpan<DrawFrame> frames = CollectionsMarshal.AsSpan(_frames);

            // The previous permutation is reusable only when its tail still contains every camera draw.
            if (!rebuildCamera)
                foreach (int index in order[cameraStart..])
                {
                    if (frames[index].Group != DrawGroup.Camera)
                    {
                        rebuildCamera = true;

                        break;
                    }
                }

            var early = 0;
            int stencil = _earlyCount;
            int sorted = cameraStart;
            _commands.EnsureCapacity(count);
            var lightReceivers = 0;

            for (var index = 0; index < count; index++)
            {
                ref readonly DrawFrame frame = ref frames[index];

                switch (frame.Group)
                {
                    case DrawGroup.Early:
                        order[early++] = index;

                        break;
                    case DrawGroup.Stencil:
                        order[stencil++] = index;

                        break;
                    case DrawGroup.Camera:
                        if (rebuildCamera)
                            order[sorted++] = index;

                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(frame.Group));
                }

                _commands.Add(frame.Mesh.QueueDraws(_surfaces, frame.Depth, directionalShadows, detachedThumbnail));

                if (frame.Mesh.NeedsDirectionalLight)
                    lightReceivers++;
            }

            Sort(order[cameraStart..]);

            fixed (NativeRendering.DrawCommand* commands = CollectionsMarshal.AsSpan(_commands))
            {
                fixed (NativeRendering.DrawSurface* surfaces = CollectionsMarshal.AsSpan(_surfaces))
                {
                    fixed (int* indices = order)
                    {
                        var batch = new NativeRendering.DrawBatch
                        {
                            Commands = commands,
                            Surfaces = surfaces,
                            Order = indices,
                            Count = count
                        };

                        NativeRendering.DrawCursor cursor = default;

                        while (cursor.Frame < count)
                        {
                            if (commands[order[cursor.Frame]].Source.Instance != 0)
                                cursor = NativeRendering.Runtime->SubmitDraws(&batch, cursor);

                            if (cursor.Frame == count)
                                break;

                            // Only changed resources need managed surface construction and material binding.
                            int index = order[cursor.Frame];
                            DrawFrame frame = _frames[index];
                            commands[index] = default;
                            bool neededLight = frame.Mesh.NeedsDirectionalLight;
                            int offset = frame.Mesh.SubmitDraws(frame.Depth, cursor.Offset, directionalShadows, detachedThumbnail);

                            if (neededLight != frame.Mesh.NeedsDirectionalLight)
                                lightReceivers += neededLight ? -1 : 1;

                            cursor = new NativeRendering.DrawCursor(cursor.Frame + 1, offset);
                        }
                    }
                }
            }

            if (outlines is not null)
                OrderOutlines(outlines, order[.._earlyCount]);

            FinishDraws(camera, outlines is not null);
            NeedsDirectionalLight = lightReceivers != 0;
        }

        private unsafe void FinishDraws(ulong camera, bool sharedSkinning)
        {
            _skinning.Clear();

            ReadOnlySpan<NativeRendering.DrawCommand> commands = CollectionsMarshal.AsSpan(_commands);

            for (var index = 0; index < commands.Length; index++)
            {
                OrderedCharacterMesh mesh = _frames[index].Mesh;
                ref readonly NativeRendering.DrawCommand command = ref commands[index];

                if (command.Source.Instance != 0)
                    mesh.RecordDrawOffset(command.Depth, command.Offset);

                if (!sharedSkinning)
                    continue;

                nint group = mesh.SharedSkinning();

                if (group != 0)
                    _skinning.Add(group);
            }

            if (_skinning.Count == 0)
                return;

            fixed (nint* groups = CollectionsMarshal.AsSpan(_skinning))
            {
                if (NativeRendering.Runtime->DispatchSkinning(groups, _skinning.Count, camera) != 0)
                    return;
            }

            foreach (DrawFrame frame in _frames)
                frame.Mesh.ReleaseSkinning();
        }

        private void OrderOutlines(OrderedCharacterMesh.OutlineOrder outlines, ReadOnlySpan<int> order)
        {
            // Early draws stay in tree order. Camera-sorted and stencil-read passes keep independent sort offsets.
            Span<DrawFrame> frames = CollectionsMarshal.AsSpan(_frames);
            var count = 0;

            while (count < order.Length && count < outlines.Meshes.Count && outlines.Meshes[count] == frames[order[count]].Mesh)
                count++;

            if (count == order.Length && outlines.Meshes.Count == count)
                return;

            outlines.Reset();

            for (var index = 0; index < order.Length; index++)
                outlines.Add(frames[order[index]].Mesh);

            outlines.Apply();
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