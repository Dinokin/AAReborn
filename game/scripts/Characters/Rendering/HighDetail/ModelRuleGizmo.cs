using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal enum ModelRuleTool
{
    Move,
    Rotate,
    Scale
}

internal sealed partial class ModelRuleGizmo : Node3D
{
    private const float HandlePixels = 64;
    private const float HitPixels = 8;
    private const float ShaftLength = 0.77f;
    private const float ShaftRadius = 0.024f;
    private const float RingRadius = 0.8f;
    private const int RingSegments = 64;
    private const float EdgeOnThreshold = 0.12f;
    // CharacterDrawOrder uses maximum render priority and sorts surfaces by offset.
    private const float OverlaySortOffset = 1_000_000;
    private static readonly Vector3[] Directions = [Vector3.Right, Vector3.Up, Vector3.Back];
    private static readonly Color[] AxisColors = [new("f45054"), new("61d56c"), new("528bff")];
    internal static readonly Color HoverColor = new("ffe282");
    internal static readonly Color ActiveColor = new("ffad36");
    private static readonly Vector3[] RingPoints = CreateRingPoints();
    private readonly AxisHandles[] _axes = new AxisHandles[Directions.Length];
    private readonly CylinderMesh _arrow = new() { TopRadius = 0, BottomRadius = 0.085f, Height = 1 - ShaftLength, RadialSegments = 16, Rings = 0 };
    private readonly BoxMesh _box = new() { Size = Vector3.One * (1 - ShaftLength) };
    private View _view;
    private Transform3D _pose;
    private bool? _reflected;
    private float _handleSize;
    private ModelRuleTool _tool;
    private Vector2? _hoverPixel;
    private int _highlightedAxis = -1;
    private View _dragView;
    private Projection _clipToCamera;
    private Vector3 _localAxis;
    private Vector3 _worldAxis;
    private Vector3 _dragOrigin;
    private Plane _dragPlane;
    private Vector2 _startPixel;
    private Vector2 _screenDrag;
    private Vector3 _startContact;
    private Vector3 _previousRadius;
    private float _amount;
    private float _unitsPerLength;
    private float _rotationSign;

    internal bool Dragging { get; private set; }

    private readonly record struct View(Projection CameraToClip, Transform3D Camera, Vector2 HalfPixels, bool Orthogonal)
    {
        internal Vector2 Pixel(Projection toClip, Vector3 point)
        {
            var ndc = toClip * point;
            return HalfPixels * new Vector2(1 + ndc.X, 1 - ndc.Y);
        }
    }

    private readonly record struct Pick(int Axis, Vector3 Radius);
    private readonly record struct AxisHandles(Node3D Root, MeshInstance3D Stem, MeshInstance3D Tip, MeshInstance3D Ring);

    public ModelRuleGizmo()
    {
        Visible = false;
        var shaft = new CylinderMesh { TopRadius = ShaftRadius, BottomRadius = ShaftRadius, Height = ShaftLength, RadialSegments = 12, Rings = 0 };
        var ring = new TorusMesh { InnerRadius = RingRadius - ShaftRadius, OuterRadius = RingRadius + ShaftRadius, Rings = RingSegments, RingSegments = 8 };
        for (int index = 0; index < Directions.Length; index++)
        {
            var material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                NoDepthTest = true,
                RenderPriority = (int)Material.RenderPriorityMax,
                AlbedoColor = AxisColors[index]
            };
            var root = new Node3D { Visible = false };
            AddChild(root);
            var stem = AddHandle(root, shaft, material, Vector3.Up * (ShaftLength / 2));
            var head = AddHandle(root, _arrow, material, Vector3.Up * ((1 + ShaftLength) / 2));
            var hoop = AddHandle(root, ring, material, Vector3.Zero);
            hoop.Visible = false;
            _axes[index] = new(root, stem, head, hoop);
        }
    }

    private static Vector3[] CreateRingPoints()
    {
        var points = new Vector3[RingSegments + 1];
        for (int segment = 0; segment < RingSegments; segment++)
        {
            var (sine, cosine) = MathF.SinCos(Mathf.Tau * segment / RingSegments);
            points[segment] = new Vector3(cosine, 0, sine) * RingRadius;
        }
        points[RingSegments] = points[0];

        return points;
    }

    private static MeshInstance3D AddHandle(Node3D group, Mesh mesh, Material material, Vector3 position)
    {
        var handle = new MeshInstance3D
        {
            Mesh = mesh,
            MaterialOverride = material,
            Position = position,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            SortingOffset = OverlaySortOffset
        };
        group.AddChild(handle);

        return handle;
    }

    internal static Basis RotationAxes(Basis basis, Vector3 rotation)
    {
        // Each AA2U Euler component turns about the axis left by the preceding Y-X-Z rotations.
        var yaw = basis * new Basis(Vector3.Up, rotation.Y);
        var pitch = yaw * new Basis(Vector3.Right, rotation.X);

        return new(yaw.X, basis.Y, pitch.Z);
    }

    internal void Present(Camera3D camera, Transform3D pose, ModelRuleTool tool, bool? reflected = null)
    {
        var view = new View(camera.GetCameraProjection(), camera.GetCameraTransform(), camera.GetViewport().GetVisibleRect().Size / 2, camera.Projection == Camera3D.ProjectionType.Orthogonal);
        bool refreshHover = _hoverPixel.HasValue && (!Visible || _view != view || _pose != pose || tool != _tool);
        _view = view;
        float depth = _view.Camera.Basis.Z.Dot(_view.Camera.Origin - pose.Origin);
        Visible = depth > camera.Near;
        if (tool != _tool)
        {
            EndDrag();
            _tool = tool;
            foreach (var handles in _axes)
            {
                handles.Stem.Visible = tool != ModelRuleTool.Rotate;
                handles.Tip.Visible = tool != ModelRuleTool.Rotate;
                if (tool != ModelRuleTool.Rotate)
                    handles.Tip.Mesh = tool == ModelRuleTool.Scale ? _box : _arrow;
                handles.Ring.Visible = tool == ModelRuleTool.Rotate;
            }
        }
        if (!Visible)
            return;

        if (pose.Basis != _pose.Basis)
        {
            for (int index = 0; index < _axes.Length; index++)
            {
                var axis = pose.Basis[index];
                var root = _axes[index].Root;
                root.Visible = !axis.IsZeroApprox();
                if (root.Visible)
                    root.Basis = new Basis(new Quaternion(Vector3.Up, axis.Normalized()));
            }
        }
        _pose = pose;
        _reflected = reflected;
        _handleSize = HandlePixels * (_view.Orthogonal ? 1 : depth) / (_view.HalfPixels.Y * _view.CameraToClip.Y.Y);
        var transform = new Transform3D(Basis.FromScale(Vector3.One * _handleSize), pose.Origin);
        if (GlobalTransform != transform)
            GlobalTransform = transform;
        if (refreshHover && !Dragging && _hoverPixel is { } pixel)
            Highlight(PickHandle(pixel).Axis);
    }

    internal void Hover(Vector2? pixel)
    {
        if (Dragging || _hoverPixel == pixel)
            return;

        _hoverPixel = pixel;
        Highlight(pixel is { } point && IsVisibleInTree() ? PickHandle(point).Axis : -1);
    }

    private void Highlight(int axis, bool active = false)
    {
        if (_highlightedAxis != axis && _highlightedAxis >= 0)
            ((StandardMaterial3D)_axes[_highlightedAxis].Stem.MaterialOverride).AlbedoColor = AxisColors[_highlightedAxis];
        if (axis >= 0 && (active || axis != _highlightedAxis))
            ((StandardMaterial3D)_axes[axis].Stem.MaterialOverride).AlbedoColor = active ? ActiveColor : HoverColor;
        _highlightedAxis = axis;
    }

    private Pick PickHandle(Vector2 pixel)
    {
        var gizmoToClip = _view.CameraToClip * new Projection(_view.Camera.AffineInverse() * GlobalTransform);
        var nearest = new Pick(-1, Vector3.Zero);
        float nearestSquared = HitPixels * HitPixels;
        for (int index = 0; index < Directions.Length; index++)
        {
            var root = _axes[index].Root;
            if (!root.Visible)
                continue;

            var axisTransform = root.Transform;
            var toClip = gizmoToClip * new Projection(axisTransform);
            if (_tool != ModelRuleTool.Rotate)
            {
                var start = _view.Pixel(toClip, Vector3.Up * (HitPixels / HandlePixels));
                var end = _view.Pixel(toClip, Vector3.Up);
                float distance = pixel.DistanceSquaredTo(start.Lerp(end, SegmentFraction(pixel, start, end)));
                if (distance < nearestSquared)
                {
                    nearestSquared = distance;
                    nearest = new(index, Vector3.Zero);
                }
                continue;
            }

            var previousPixel = _view.Pixel(toClip, RingPoints[0]);
            for (int segment = 1; segment <= RingSegments; segment++)
            {
                var nextPixel = _view.Pixel(toClip, RingPoints[segment]);
                float fraction = SegmentFraction(pixel, previousPixel, nextPixel);
                float distance = pixel.DistanceSquaredTo(previousPixel.Lerp(nextPixel, fraction));
                if (distance <= nearestSquared || Mathf.IsEqualApprox(distance, nearestSquared))
                {
                    var radius = axisTransform.Basis * RingPoints[segment - 1].Lerp(RingPoints[segment], fraction);
                    if (distance < nearestSquared || _view.Camera.Basis.Z.Dot(radius - nearest.Radius) > 0)
                    {
                        nearestSquared = distance;
                        nearest = new(index, radius);
                    }
                }
                previousPixel = nextPixel;
            }
        }

        return nearest;
    }

    private static float SegmentFraction(Vector2 pixel, Vector2 start, Vector2 end)
    {
        var segment = end - start;
        float lengthSquared = segment.LengthSquared();
        return lengthSquared == 0 ? 0 : Mathf.Clamp((pixel - start).Dot(segment) / lengthSquared, 0, 1);
    }

    internal bool BeginDrag(Vector2 viewportPixel)
    {
        if (!IsVisibleInTree())
            return false;

        var hit = PickHandle(viewportPixel);
        if (hit.Axis < 0)
            return false;

        _dragView = _view;
        _clipToCamera = _view.CameraToClip.Inverse();
        _dragOrigin = _pose.Origin;
        _localAxis = Directions[hit.Axis];
        _worldAxis = _pose.Basis[hit.Axis].Normalized();
        _startPixel = viewportPixel;
        _amount = 0;
        _screenDrag = Vector2.Zero;
        var ray = Ray(viewportPixel);
        switch (_tool)
        {
            case ModelRuleTool.Move:
            case ModelRuleTool.Scale:
                _unitsPerLength = 1 / (_tool == ModelRuleTool.Scale ? _handleSize : _pose.Basis[hit.Axis].Length());
                var normal = ray.Direction.Slide(_worldAxis);
                if (normal.LengthSquared() < EdgeOnThreshold * EdgeOnThreshold)
                    _screenDrag = Vector2.Up * (_handleSize * _unitsPerLength / HandlePixels) * -Mathf.Sign(ray.Direction.Dot(_worldAxis));
                else
                    _dragPlane = new(normal.Normalized(), _dragOrigin);
                break;
            case ModelRuleTool.Rotate:
                _rotationSign = (_reflected ?? _pose.Basis.Determinant() < 0) ? -1 : 1;
                if (Mathf.Abs(ray.Direction.Dot(_worldAxis)) < EdgeOnThreshold)
                {
                    var tangent = _worldAxis.Cross(hit.Radius).Normalized();
                    var contact = _dragOrigin + hit.Radius * _handleSize;
                    var toClip = _view.CameraToClip * new Projection(_view.Camera.AffineInverse());
                    var screenTangent = _view.Pixel(toClip, contact + tangent * (_handleSize / HandlePixels)) - _view.Pixel(toClip, contact);
                    _screenDrag = (screenTangent.IsZeroApprox() ? Vector2.Up : screenTangent.Normalized()) * (_rotationSign / (HandlePixels * RingRadius));
                }
                else
                {
                    _dragPlane = new(_worldAxis, _dragOrigin);
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(_tool));
        }

        if (_screenDrag == Vector2.Zero)
        {
            if (_dragPlane.IntersectsRay(ray.Origin, ray.Direction) is not { } contact)
                return false;

            _startContact = contact;
            _previousRadius = (contact - _dragOrigin).Normalized();
        }
        Dragging = true;
        Highlight(hit.Axis, true);

        return true;
    }

    private readonly record struct PointerRay(Vector3 Origin, Vector3 Direction);

    private PointerRay Ray(Vector2 pixel)
    {
        // ProjectRayNormal assumes a centered frustum. Invert the projection used to draw the handles.
        var ndc = pixel / _dragView.HalfPixels - Vector2.One;
        var point = _clipToCamera * new Vector3(ndc.X, -ndc.Y, 0);
        if (_dragView.Orthogonal)
            return new(_dragView.Camera * new Vector3(point.X, point.Y, 0), -_dragView.Camera.Basis.Z);

        return new(_dragView.Camera.Origin, _dragView.Camera.Basis * point.Normalized());
    }

    internal Vector3 Drag(Vector2 viewportPixel)
    {
        if (!Dragging)
            return Vector3.Zero;
        if (_screenDrag != Vector2.Zero)
            return _localAxis * (viewportPixel - _startPixel).Dot(_screenDrag);

        var ray = Ray(viewportPixel);
        if (_dragPlane.IntersectsRay(ray.Origin, ray.Direction) is { } contact)
        {
            if (_tool == ModelRuleTool.Rotate)
            {
                var radius = (contact - _dragOrigin).Normalized();
                if (!radius.IsZeroApprox())
                {
                    _amount += _previousRadius.SignedAngleTo(radius, _worldAxis) * _rotationSign;
                    _previousRadius = radius;
                }
            }
            else
            {
                _amount = _worldAxis.Dot(contact - _startContact) * _unitsPerLength;
            }
        }

        return _localAxis * _amount;
    }

    internal void EndDrag()
    {
        if (!Dragging)
            return;

        Dragging = false;
        _hoverPixel = null;
        Highlight(-1);
    }
}
