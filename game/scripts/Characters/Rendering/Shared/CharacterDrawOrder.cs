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
    private readonly List<DrawFrame> _frames = [];
    private Viewport _viewport = null!;
    private DrawBranch[]? _branches;

    internal Func<Camera3D?>? SortingCamera { get; init; }

    internal DirectionalLight3D? DirectionalShadowLight
    {
        get; init;
    }

    private readonly record struct DrawFrame(OrderedCharacterMesh Mesh, float CameraDistance, float RendererDepth, int RegistrationOrder);
    private readonly record struct DrawView(Transform3D Transform, float? OrthographicNear);
    private sealed record DrawBranch(Node Node, DrawBranch[] Children);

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
        List<DrawFrame> frames = [];
        CollectFrames(model, Transform3D.Identity, View(camera), frames);
        Apply(frames, detachedThumbnail: true);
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
        if (SortingCamera is null && _viewport is SubViewport { RenderTargetUpdateMode: SubViewport.UpdateMode.Disabled } || (SortingCamera?.Invoke() ?? _viewport.GetCamera3D()) is not { } camera)
            return;

        _frames.Clear();
        var view = View(camera);
        foreach (var branch in _branches ??= IndexViewport())
            CollectFrames(branch, Transform3D.Identity, view, _frames);

        Apply(_frames, DirectionalShadowLight?.ShadowEnabled ?? true);
    }

    private void InvalidateBranches()
    {
        _branches = null;
    }

    private DrawBranch[] IndexViewport()
    {
        List<DrawBranch> branches = [];
        int childCount = _viewport.GetChildCount();
        for (int index = 0; index < childCount; index++)
            if (_viewport.GetChild(index) is Node3D child && IndexBranch(child) is { } branch)
                branches.Add(branch);

        return [.. branches];
    }

    private static DrawBranch? IndexBranch(Node node)
    {
        if (node is Viewport)
            return null;
        if (node is OrderedCharacterMesh)
            return new(node, []);

        List<DrawBranch>? children = null;
        int childCount = node.GetChildCount();
        for (int index = 0; index < childCount; index++)
            if (IndexBranch(node.GetChild(index)) is { } child)
                (children ??= []).Add(child);

        return children is null ? null : new(node, [.. children]);
    }

    private static void CollectFrames(DrawBranch branch, Transform3D parent, DrawView view, List<DrawFrame> frames)
    {
        if (branch.Node is Node3D { Visible: false })
            return;

        var world = branch.Node is Node3D spatial ? parent * spatial.Transform : parent;
        if (branch.Node is OrderedCharacterMesh mesh)
            AddFrame(mesh, world, view, frames);
        else
            foreach (var child in branch.Children)
                CollectFrames(child, world, view, frames);
    }

    private static DrawView View(Camera3D camera)
    {
        return new(camera.IsInsideTree() ? camera.GetCameraTransform() : camera.Transform, camera.Projection == Camera3D.ProjectionType.Orthogonal ? camera.Near : null);
    }

    private static void CollectFrames(Node node, Transform3D parent, DrawView view, List<DrawFrame> frames)
    {
        if (node is Viewport || node is Node3D { Visible: false })
            return;

        var world = node is Node3D spatial ? parent * spatial.Transform : parent;
        if (node is OrderedCharacterMesh mesh)
        {
            AddFrame(mesh, world, view, frames);
            return;
        }

        int childCount = node.GetChildCount();
        for (int index = 0; index < childCount; index++)
            CollectFrames(node.GetChild(index), world, view, frames);
    }

    private static void AddFrame(OrderedCharacterMesh mesh, Transform3D world, DrawView view, List<DrawFrame> frames)
    {
        var displacement = world.Origin - view.Transform.Origin;
        float rendererDepth = view.OrthographicNear is { } near ? -view.Transform.Basis.Z.Dot(displacement) - near : displacement.Length();
        frames.Add(new(mesh, mesh.DistanceToBounds(world, view.Transform.Origin), rendererDepth, frames.Count));
    }

    private static void Apply(List<DrawFrame> frames, bool directionalShadows = true, bool detachedThumbnail = false)
    {
        frames.Sort(CompareFrames);
        int drawIndex = 0;
        foreach (var frame in frames)
            drawIndex = frame.Mesh.SubmitDraws(frame.RendererDepth, drawIndex, directionalShadows, detachedThumbnail);
    }

    private static int CompareFrames(DrawFrame left, DrawFrame right)
    {
        byte? leftPriority = left.Mesh.SortedDraw?.Priority;
        byte? rightPriority = right.Mesh.SortedDraw?.Priority;
        if (!leftPriority.HasValue || !rightPriority.HasValue)
        {
            int queue = leftPriority.HasValue.CompareTo(rightPriority.HasValue);

            if (queue != 0)
                return queue;

            bool leftReadsStencil = left.Mesh.Stencil.Operation(outline: false) == XxStencilOperation.Read;
            bool rightReadsStencil = right.Mesh.Stencil.Operation(outline: false) == XxStencilOperation.Read;
            int stencil = leftReadsStencil.CompareTo(rightReadsStencil);

            return stencil == 0 ? left.RegistrationOrder.CompareTo(right.RegistrationOrder) : stencil;
        }

        int priority = rightPriority.Value.CompareTo(leftPriority.Value);
        if (priority != 0)
            return priority;

        int distance = right.CameraDistance.CompareTo(left.CameraDistance);

        return distance == 0 ? right.RegistrationOrder.CompareTo(left.RegistrationOrder) : distance;
    }
}
