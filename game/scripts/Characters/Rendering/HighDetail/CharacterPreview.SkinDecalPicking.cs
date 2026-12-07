using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    internal event Action<SkinDecal>? SkinDecalEdited;
    internal event Action? SkinDecalDragEnded;

    private DecalPicker? _decalDrag;
    private int? _decalTouch;

    private const float FineDecalMotion = 0.1f;
    private const float MinimumDecalSize = 0.01f;
    private SkinDecal? _editingDecal;
    private DecalAnchor? _decalAnchor;
    private Node3D? _anchorModel;
    private SkinDecalGizmo? _decalGizmo;
    private DecalHandle _decalHandle;
    private Vector2 _handleOrigin;
    private Vector2 _lastPointer;
    private Vector2 _handlePointer;
    private Vector2 _handleStart;
    private float _startSize;
    private float _dragAngle;
    private float _rotationSign;

    internal void EditSkinDecal(SkinDecal? decal)
    {
        if (decal is null)
        {
            FinishSkinDecalDrag();
            _decalGizmo?.Hide();
        }
        if (_editingDecal?.Region != decal?.Region || _editingDecal?.Center != decal?.Center)
        {
            _decalAnchor = null;
            _anchorModel = null;
        }
        _editingDecal = decal;
        if (decal is not null && _decalGizmo is null)
        {
            _decalGizmo = new() { Name = "SkinDecalGizmo", Visible = false };
            AddChild(_decalGizmo);
        }
    }

    private void UpdateSkinDecalGizmo()
    {
        if (_editingDecal is not { } decal || _decalGizmo is null)
            return;

        if (_anchorModel != _model || (_decalAnchor is { } stored && _model is not null && !stored.ValidFor(_model)))
        {
            _anchorModel = _model;
            _decalAnchor = _model is null ? null : ResolveDecalAnchor(decal);
        }
        if (_decalAnchor is not { } anchor)
        {
            _decalGizmo.Hide();
            return;
        }

        var world = anchor.WorldPosition();
        if (_camera.IsPositionBehind(world))
        {
            _decalGizmo.Hide();
            return;
        }
        var center = _camera.UnprojectPosition(world) * Size / (Vector2)_viewport.Size;
        _decalGizmo.Position = center;
        _decalGizmo.Visible = _HasPoint(center);
        HoverSkinDecal();
    }

    private void HoverSkinDecal()
    {
        if (_decalDrag is null && _decalGizmo is { Visible: true })
            _decalGizmo.Highlight(_editorHoverPoint is { } point ? _decalGizmo.Hit(point - _decalGizmo.Position) : DecalHandle.None);
    }

    private bool HandleSkinDecalInput(InputEvent input)
    {
        if (_editingDecal is null || _mouseModeBeforeDrag.HasValue)
            return false;

        switch (input)
        {
            case InputEventScreenTouch touch:
                if (touch.Pressed && !touch.Canceled && !_decalTouch.HasValue)
                {
                    _decalTouch = touch.Index;
                    BeginSkinDecalDrag(touch.Position);
                }
                else if (touch.Canceled && _decalTouch == touch.Index)
                {
                    FinishSkinDecalDrag();
                }
                else if (!touch.Pressed && _decalTouch == touch.Index)
                {
                    ReleaseSkinDecal(touch.Position);
                }
                return true;
            case InputEventScreenDrag drag:
                if (_decalTouch == drag.Index)
                    QueueSkinDecalSample(drag.Position, false);
                return true;
            case InputEventMouse mouse when mouse.Device == InputEvent.DeviceIdEmulation:
                return true;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                if (button.Pressed)
                    BeginSkinDecalDrag(button.Position);
                else
                    ReleaseSkinDecal(button.Position, button.ShiftPressed);
                return true;
            case InputEventMouseMotion motion when _decalDrag is not null:
                QueueSkinDecalSample(motion.Position, motion.ShiftPressed);
                return true;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } when _decalDrag is not null:
                return true;
            default:
                return false;
        }
    }

    private void BeginSkinDecalDrag(Vector2 pixel)
    {
        if (_decalDrag is not null)
            return;

        _decalDrag = new() { Pixel = pixel };
        GetWindow().FocusExited += FinishSkinDecalDrag;
        _decalHandle = _decalGizmo is { Visible: true } ? _decalGizmo.Hit(pixel - _decalGizmo.Position) : DecalHandle.None;
        _decalGizmo?.Highlight(_decalHandle, true);
        if (_decalHandle == DecalHandle.None)
        {
            SampleSkinDecal(pixel);
            return;
        }

        _handleOrigin = _decalGizmo!.Position;
        _handleStart = pixel;
        _lastPointer = pixel;
        _handlePointer = pixel;
        _startSize = _editingDecal!.Size;
        _dragAngle = _editingDecal.Rotation;
        if (_decalHandle == DecalHandle.Rotate && _decalAnchor is { } anchor)
            _rotationSign = anchor.ScreenRotationSign(_camera);
    }

    private void QueueSkinDecalSample(Vector2 pixel, bool fine)
    {
        if (_decalDrag is not { } drag || !_HasPoint(pixel))
            return;

        if (_decalHandle != DecalHandle.None)
        {
            float sensitivity = fine ? FineDecalMotion : 1f;
            if (_decalHandle == DecalHandle.Rotate)
            {
                var previous = _lastPointer - _handleOrigin;
                var radial = pixel - _handleOrigin;
                if (!previous.IsZeroApprox() && !radial.IsZeroApprox())
                    _dragAngle += Mathf.RadToDeg(previous.AngleTo(radial)) * _rotationSign * sensitivity;
            }
            else
            {
                _handlePointer += (pixel - _lastPointer) * sensitivity;
            }
            _lastPointer = pixel;
        }
        drag.Pixel = pixel;
        drag.SamplePending = true;
    }

    private void SamplePendingSkinDecal()
    {
        if (_decalDrag is { SamplePending: true } drag)
        {
            drag.SamplePending = false;
            ApplySkinDecalSample(drag.Pixel);
        }
    }

    private void ApplySkinDecalSample(Vector2 pixel)
    {
        var movement = _handlePointer - _handleStart;
        switch (_decalHandle)
        {
            case DecalHandle.None:
                SampleSkinDecal(pixel);
                break;
            case DecalHandle.Move:
                SampleSkinDecal(_handleOrigin + movement);
                break;
            case DecalHandle.Horizontal:
                SampleSkinDecal(_handleOrigin + new Vector2(movement.X, 0));
                break;
            case DecalHandle.Vertical:
                SampleSkinDecal(_handleOrigin + new Vector2(0, movement.Y));
                break;
            case DecalHandle.Rotate:
                ApplyDecalEdit(_editingDecal! with { Rotation = Mathf.Wrap(_dragAngle, -180f, 180f) });
                break;
            case DecalHandle.Scale:
                float scale = _handlePointer.DistanceTo(_handleOrigin) / _handleStart.DistanceTo(_handleOrigin);
                ApplyDecalEdit(_editingDecal! with { Size = Mathf.Clamp(_startSize * scale, MinimumDecalSize, 1f) });
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(_decalHandle));
        }
    }

    private void ApplyDecalEdit(SkinDecal decal)
    {
        if (decal == _editingDecal)
            return;

        _editingDecal = decal;
        _decalDrag!.Picked = true;
        SkinDecalEdited?.Invoke(decal);
    }

    private void ReleaseSkinDecal(Vector2 pixel, bool fine = false)
    {
        if (_decalDrag is not { } drag)
            return;

        if (drag.Pixel != pixel && _HasPoint(pixel))
        {
            SamplePendingSkinDecal();
            QueueSkinDecalSample(pixel, fine);
        }
        SamplePendingSkinDecal();
        FinishSkinDecalDrag();
    }

    private void FinishSkinDecalDrag()
    {
        if (_decalDrag is not { } drag)
            return;

        _decalDrag = null;
        _decalTouch = null;
        GetWindow().FocusExited -= FinishSkinDecalDrag;
        _decalHandle = DecalHandle.None;
        _decalGizmo?.Highlight(DecalHandle.None);
        drag.Dispose();
        if (drag.Picked)
            SkinDecalDragEnded?.Invoke();
    }

    private bool SampleSkinDecal(Vector2 pixel)
    {
        if (_decalDrag is not { } drag || _model is null || !_HasPoint(pixel))
            return false;

        // Godot's ProjectRayNormal omits the Creator camera's off-center frustum.
        var ndc = pixel * 2 / Size - Vector2.One;
        var local = _camera.GetCameraProjection().Inverse() * new Vector3(ndc.X, -ndc.Y, 0);
        var camera = _camera.GetCameraTransform();
        var direction = camera.Basis * (local / -local.Z);
        var ray = new PickRay(camera.Origin + direction * _camera.Near, camera.Origin + direction * _camera.Far);
        var hit = drag.Intersect(ray, _model, _camera);
        if (hit.Region is not { } region)
            return false;

        _decalAnchor = hit.Anchor;
        _anchorModel = _model;
        ApplyDecalEdit(_editingDecal! with { Region = region, Center = hit.Uv.PosMod(1f) });

        return true;
    }

    private readonly record struct PickRay(Vector3 Near, Vector3 Far);
    private readonly record struct DecalHit(float Fraction, SkinDecalRegion? Region, Vector2 Uv, DecalAnchor? Anchor = null);

    private readonly record struct DecalAnchor(MeshInstance3D Instance, PickSurface Surface, int Corner, Vector2 Weights)
    {
        internal bool ValidFor(Node3D model)
        {
            return IsInstanceValid(Instance) && model.IsAncestorOf(Instance) && Instance.Mesh == Surface.SourceMesh && Instance.IsVisibleInTree();
        }

        internal Vector3 WorldPosition()
        {
            Span<Vector3> positions = stackalloc Vector3[3];
            Surface.DeformTriangle(Instance, Corner, positions);
            return Instance.GlobalTransform * (positions[0] * (1f - Weights.X - Weights.Y) + positions[1] * Weights.X + positions[2] * Weights.Y);
        }

        internal float ScreenRotationSign(Camera3D camera)
        {
            Span<Vector3> positions = stackalloc Vector3[3];
            Surface.DeformTriangle(Instance, Corner, positions);
            var toCamera = camera.GetCameraTransform().AffineInverse() * Instance.GlobalTransform;
            var projection = camera.GetCameraProjection();
            for (int index = 0; index < positions.Length; index++)
                positions[index] = projection * (toCamera * positions[index]);

            var edgeB = positions[1] - positions[0];
            var edgeC = positions[2] - positions[0];
            // Clip Y points up while pointer Y points down.
            float screenWinding = edgeB.Y * edgeC.X - edgeB.X * edgeC.Y;
            return screenWinding * Surface.UvWinding(Corner) < 0 ? -1f : 1f;
        }
    }

    private DecalAnchor? ResolveDecalAnchor(SkinDecal decal)
    {
        if (_model is null)
            return null;

        using var picker = new DecalPicker();
        return picker.Resolve(decal, _model, _camera);
    }

    private sealed class DecalPicker : IDisposable
    {
        private readonly Dictionary<(ArrayMesh, int), PickSurface> _surfaces = [];
        private readonly Dictionary<Texture2D, Image> _alphaImages = [];
        private readonly Dictionary<Material, PickMaterial> _materials = [];
        internal bool Picked { get; set; }
        internal Vector2 Pixel { get; set; }
        internal bool SamplePending { get; set; }

        internal DecalHit Intersect(PickRay ray, Node3D model, Camera3D camera)
        {
            var nearest = new DecalHit(1f, null, default);
            foreach (long id in RenderingServer.InstancesCullRay(ray.Near, ray.Far, camera.GetWorld3D().Scenario))
            {
                if (InstanceFromId((ulong)id) is not MeshInstance3D instance || !model.IsAncestorOf(instance) || !VisibleTo(instance, camera) || instance.Mesh is not ArrayMesh mesh)
                    continue;

                var inverse = instance.GlobalTransform.AffineInverse();
                var localRay = new PickRay(inverse * ray.Near, inverse * ray.Far);
                for (int surface = 0, count = mesh.GetSurfaceCount(); surface < count; surface++)
                {
                    if (mesh.SurfaceGetPrimitiveType(surface) != Mesh.PrimitiveType.Triangles || instance.GetActiveMaterial(surface) is not { } material)
                        continue;
                    var coverage = MaterialFor(material);
                    if (!coverage.Visible)
                        continue;
                    nearest = SurfaceFor(mesh, surface).Intersect(localRay, instance, nearest, coverage);
                }
            }

            return nearest;
        }

        internal DecalAnchor? Resolve(SkinDecal decal, Node3D model, Camera3D camera)
        {
            List<DecalAnchor> candidates = [];
            foreach (MeshInstance3D instance in model.FindChildren("*", nameof(MeshInstance3D), recursive: true, owned: false))
            {
                if (!VisibleTo(instance, camera) || instance.Mesh is not ArrayMesh mesh)
                    continue;

                for (int surface = 0, count = mesh.GetSurfaceCount(); surface < count; surface++)
                {
                    if (mesh.SurfaceGetPrimitiveType(surface) != Mesh.PrimitiveType.Triangles || instance.GetActiveMaterial(surface) is not { } material || PickMaterial.RegionOf(material) != decal.Region)
                        continue;

                    var coverage = MaterialFor(material);
                    if (coverage.Visible && coverage.Covers(decal.Center))
                        SurfaceFor(mesh, surface).CollectAnchors(instance, decal.Center, candidates);
                }
            }
            if (candidates.Count < 2)
                return candidates.Count == 0 ? null : candidates[0];

            var cameraTransform = camera.GetCameraTransform();
            DecalAnchor? nearest = null;
            float nearestDistance = float.PositiveInfinity;
            bool nearestVisible = false;
            foreach (var candidate in candidates)
            {
                var point = candidate.WorldPosition();
                var offset = point - cameraTransform.Origin;
                float distance = offset.LengthSquared();
                if (nearestVisible && distance >= nearestDistance)
                    continue;

                bool visible = false;
                if (camera.IsPositionInFrustum(point))
                {
                    const float depthTolerance = 0.0001f;
                    float depth = -cameraTransform.Basis.Z.Dot(offset);
                    var ray = new PickRay(cameraTransform.Origin + offset * (camera.Near / depth), point + offset * depthTolerance);
                    var hit = Intersect(ray, model, camera);
                    visible = hit.Region == decal.Region && ray.Near.Lerp(ray.Far, hit.Fraction).DistanceSquaredTo(point) <= distance * depthTolerance * depthTolerance;
                }
                if ((visible && !nearestVisible) || (visible == nearestVisible && distance < nearestDistance))
                {
                    nearest = candidate;
                    nearestDistance = distance;
                    nearestVisible = visible;
                }
            }

            return nearest;
        }

        private static bool VisibleTo(MeshInstance3D instance, Camera3D camera)
        {
            return (instance.Layers & camera.CullMask) != 0 && instance.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly && instance.IsVisibleInTree();
        }

        private PickMaterial MaterialFor(Material material)
        {
            if (!_materials.TryGetValue(material, out var coverage))
            {
                coverage = PickMaterial.Read(material) with { Region = PickMaterial.RegionOf(material), Images = _alphaImages };
                _materials.Add(material, coverage);
            }

            return coverage;
        }

        private PickSurface SurfaceFor(ArrayMesh mesh, int surface)
        {
            if (!_surfaces.TryGetValue((mesh, surface), out var geometry))
            {
                geometry = new(mesh, surface);
                _surfaces.Add((mesh, surface), geometry);
            }

            return geometry;
        }

        public void Dispose()
        {
            foreach (var image in _alphaImages.Values)
                image.Dispose();
        }
    }

    private readonly record struct PickMaterial(bool Visible, Texture2D? Mask, float Cutoff)
    {
        internal SkinDecalRegion? Region { get; init; }
        internal Dictionary<Texture2D, Image>? Images { get; init; }
        internal BaseMaterial3D.CullModeEnum Cull { get; init; } = BaseMaterial3D.CullModeEnum.Disabled;
        internal bool FragmentCulling { get; init; }

        internal static SkinDecalRegion? RegionOf(Material material)
        {
            string name = material.ResourceName;
            const string separator = "_M_";
            int part = name.IndexOf(separator, StringComparison.Ordinal);
            return SkinDecal.RegionForPart(part < 0 ? name : name.AsSpan(part + separator.Length));
        }

        internal bool Covers(Vector2 uv)
        {
            if (Mask is null)
                return Cutoff <= 1;
            if (!Images!.TryGetValue(Mask, out var image))
            {
                image = Mask.GetImage();
                if (image.IsCompressed())
                    image.Decompress();
                Images.Add(Mask, image);
            }
            var pixel = (Vector2I)(uv.PosMod(1f) * image.GetSize());

            return image.GetPixelv(pixel).A >= Cutoff;
        }

        internal static PickMaterial Read(Material material)
        {
            if (material is BaseMaterial3D standard)
            {
                if (standard.Transparency == BaseMaterial3D.TransparencyEnum.Disabled)
                    return new(true, null, 0) { Cull = standard.CullMode };

                float threshold = standard.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor ? standard.AlphaScissorThreshold : float.Epsilon;

                return standard.AlbedoColor.A > 0 ? new(true, standard.AlbedoTexture, threshold / standard.AlbedoColor.A) { Cull = standard.CullMode } : default;
            }
            if (material is not ShaderMaterial { Shader: { } shader } custom)
                return new(true, null, 0);

            string path = CharacterStencil.SourceShaderPath(shader);
            if (path is "res://game/shaders/character_outline.gdshader" or "res://game/shaders/character_torso_outline.gdshader")
                return default;

            bool toon = CharacterLighting.IsToonShader(path);
            if (!toon && path is not (CharacterModel.OrderedUnlitShader or CharacterModel.OrderedUnlitNoDepthShader or CharacterModel.OrderedUnlitAdditiveShader))
                return new(true, null, 0);

            bool blended = toon ? path != CharacterLighting.ToonShader : custom.GetShaderParameter("alpha_blend").AsBool();
            float opacity = toon ? (blended ? custom.GetShaderParameter("opacity").AsSingle() : 1f) : custom.GetShaderParameter("tint").AsVector4().W;
            float cutoff = custom.GetShaderParameter("alpha_cutoff").AsSingle();
            if (blended && opacity <= 0)
                return default;
            if (blended)
                cutoff = Math.Max(cutoff, float.Epsilon);
            Texture2D? mask = null;
            if (cutoff > 0)
            {
                string sampler = custom.GetShaderParameter("use_sharp_decal").AsBool() ? "sharp_decal" : "decal";
                mask = custom.GetShaderParameter(sampler).As<Texture2D>();
                if (!toon)
                    cutoff /= opacity;
            }

            return new(true, mask, cutoff)
            {
                Cull = custom.GetShaderParameter("two_sided").AsBool() ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front,
                FragmentCulling = true
            };
        }
    }

    private sealed class PickSurface
    {
        private const int MaximumTilesPerTriangle = 64;
        private readonly Vector3[] _vertices;
        private readonly Vector2[] _uvs;
        private readonly int[] _indices;
        private readonly int[] _bones;
        private readonly float[] _weights;
        private readonly Vector3[][] _shapes;
        private readonly Vector3[] _deformed;
        private Transform3D[] _palette = [];
        internal ArrayMesh SourceMesh { get; }

        internal PickSurface(ArrayMesh mesh, int surface)
        {
            SourceMesh = mesh;
            using var arrays = mesh.SurfaceGetArrays(surface);
            _vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            _uvs = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
            _indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            _bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
            _weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            var shapes = mesh.SurfaceGetBlendShapeArrays(surface);
            _shapes = new Vector3[shapes.Count][];
            for (int shape = 0; shape < shapes.Count; shape++)
            {
                var offsets = shapes[shape][(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (mesh.BlendShapeMode == Mesh.BlendShapeMode.Normalized)
                    for (int vertex = 0; vertex < offsets.Length; vertex++)
                        offsets[vertex] -= _vertices[vertex];
                _shapes[shape] = offsets;
            }
            _deformed = _bones.Length == 0 && _shapes.Length == 0 ? _vertices : new Vector3[_vertices.Length];
        }

        internal DecalHit Intersect(PickRay ray, MeshInstance3D instance, DecalHit nearest, PickMaterial coverage)
        {
            if (!ReferenceEquals(_vertices, _deformed))
                Deform(instance, _deformed, []);
            var direction = ray.Far - ray.Near;
            int winding = coverage.Cull switch
            {
                BaseMaterial3D.CullModeEnum.Disabled => 0,
                BaseMaterial3D.CullModeEnum.Front => 1,
                BaseMaterial3D.CullModeEnum.Back => -1,
                _ => throw new ArgumentOutOfRangeException(nameof(coverage))
            };
            if (coverage.FragmentCulling && instance.GlobalBasis.Determinant() < 0)
                winding = -winding;
            int corners = _indices.Length == 0 ? _vertices.Length : _indices.Length;
            for (int corner = 0; corner < corners; corner += 3)
            {
                int a = VertexAt(corner);
                int b = VertexAt(corner + 1);
                int c = VertexAt(corner + 2);
                var edgeB = _deformed[b] - _deformed[a];
                var edgeC = _deformed[c] - _deformed[a];
                var cross = direction.Cross(edgeC);
                float determinant = edgeB.Dot(cross);
                if (Mathf.IsZeroApprox(determinant) || determinant * winding < 0)
                    continue;

                var offset = ray.Near - _deformed[a];
                float u = offset.Dot(cross) / determinant;
                if (u < 0 || u > 1)
                    continue;
                var perpendicular = offset.Cross(edgeB);
                float v = direction.Dot(perpendicular) / determinant;
                if (v < 0 || u + v > 1)
                    continue;
                float fraction = edgeC.Dot(perpendicular) / determinant;
                if (fraction < 0 || fraction >= nearest.Fraction)
                    continue;

                var uv = _uvs.Length == 0 ? Vector2.Zero : _uvs[a] * (1f - u - v) + _uvs[b] * u + _uvs[c] * v;
                if (coverage.Covers(uv))
                    nearest = new(fraction, coverage.Region, uv, coverage.Region.HasValue ? new DecalAnchor(instance, this, corner, new(u, v)) : null);
            }

            return nearest;
        }

        private int VertexAt(int corner)
        {
            return _indices.Length == 0 ? corner : _indices[corner];
        }

        internal float UvWinding(int corner)
        {
            if (_uvs.Length == 0)
                return 0;
            var origin = _uvs[VertexAt(corner)];
            return (_uvs[VertexAt(corner + 1)] - origin).Cross(_uvs[VertexAt(corner + 2)] - origin);
        }

        internal void CollectAnchors(MeshInstance3D instance, Vector2 center, List<DecalAnchor> candidates)
        {
            if (_uvs.Length == 0)
                return;

            int corners = _indices.Length == 0 ? _vertices.Length : _indices.Length;
            for (int corner = 0; corner < corners; corner += 3)
            {
                var a = _uvs[VertexAt(corner)];
                var b = _uvs[VertexAt(corner + 1)];
                var c = _uvs[VertexAt(corner + 2)];
                var firstTile = (a.Min(b).Min(c) - center).Ceil();
                var lastTile = (a.Max(b).Max(c) - center).Floor();
                if (firstTile.X > lastTile.X || firstTile.Y > lastTile.Y)
                    continue;

                var edgeB = b - a;
                var edgeC = c - a;
                float winding = edgeB.Cross(edgeC);
                if (winding == 0)
                    continue;

                var extent = lastTile - firstTile;
                if ((extent.X + 1) * (extent.Y + 1) > MaximumTilesPerTriangle)
                {
                    // A heavily repeated modded surface can have millions of equivalent copies on one triangle.
                    var middle = ((a + b + c) / 3f - center).Round().Clamp(firstTile, lastTile);
                    firstTile = firstTile.Max(middle - Vector2.One);
                    extent = lastTile.Min(middle + Vector2.One) - firstTile;
                }
                var firstOffset = center + firstTile - a;
                for (int y = 0; y <= extent.Y; y++)
                {
                    for (int x = 0; x <= extent.X; x++)
                    {
                        var offset = firstOffset + new Vector2(x, y);
                        float u = offset.Cross(edgeC) / winding;
                        float v = edgeB.Cross(offset) / winding;
                        if (u >= 0 && v >= 0 && u + v <= 1f)
                            candidates.Add(new(instance, this, corner, new(u, v)));
                    }
                }
            }
        }

        internal void DeformTriangle(MeshInstance3D instance, int corner, Span<Vector3> positions)
        {
            ReadOnlySpan<int> vertices = [VertexAt(corner), VertexAt(corner + 1), VertexAt(corner + 2)];
            Deform(instance, positions, vertices);
        }

        private void Deform(MeshInstance3D instance, Span<Vector3> positions, ReadOnlySpan<int> vertices)
        {
            if (vertices.IsEmpty)
            {
                _vertices.CopyTo(positions);
            }
            else
            {
                for (int index = 0; index < positions.Length; index++)
                    positions[index] = _vertices[vertices[index]];
            }

            for (int shape = 0; shape < _shapes.Length; shape++)
            {
                float weight = instance.GetBlendShapeValue(shape);
                if (weight == 0)
                    continue;

                var offsets = _shapes[shape];
                for (int index = 0; index < positions.Length; index++)
                    positions[index] += offsets[vertices.IsEmpty ? index : vertices[index]] * weight;
            }
            if (_bones.Length == 0 || instance.GetSkinReference() is not { } skin)
                return;

            var skeleton = skin.GetSkeleton();
            if (vertices.IsEmpty)
            {
                int count = RenderingServer.SkeletonGetBoneCount(skeleton);
                if (_palette.Length != count)
                    _palette = new Transform3D[count];
                for (int bind = 0; bind < count; bind++)
                    _palette[bind] = RenderingServer.SkeletonBoneGetTransform(skeleton, bind);
            }
            int influences = _bones.Length / _vertices.Length;
            for (int index = 0; index < positions.Length; index++)
            {
                int vertex = vertices.IsEmpty ? index : vertices[index];
                var position = Vector3.Zero;
                for (int influence = vertex * influences, end = influence + influences; influence < end; influence++)
                {
                    float weight = _weights[influence];
                    if (weight <= 0)
                        continue;
                    int bind = _bones[influence];
                    var transform = vertices.IsEmpty ? _palette[bind] : RenderingServer.SkeletonBoneGetTransform(skeleton, bind);
                    position += (transform * positions[index]) * weight;
                }
                positions[index] = position;
            }
        }
    }
}
