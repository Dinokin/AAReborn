using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    internal event Action<SkinDecalRegion, Vector2>? SkinDecalPicked;
    internal event Action? SkinDecalDragEnded;

    private DecalPicker? _decalDrag;
    private int? _decalTouch;

    internal bool PickSkinDecal
    {
        get;
        set
        {
            field = value;
            if (!value)
                FinishSkinDecalDrag();
        }
    }

    private bool HandleSkinDecalInput(InputEvent input)
    {
        if (!PickSkinDecal || _mouseModeBeforeDrag.HasValue)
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
                    QueueSkinDecalSample(drag.Position);
                return true;
            case InputEventMouse mouse when mouse.Device == InputEvent.DeviceIdEmulation:
                return true;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                if (button.Pressed)
                    BeginSkinDecalDrag(button.Position);
                else
                    ReleaseSkinDecal(button.Position);
                return true;
            case InputEventMouseMotion motion when _decalDrag is not null:
                QueueSkinDecalSample(motion.Position);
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
        SampleSkinDecal(pixel);
    }

    private void QueueSkinDecalSample(Vector2 pixel)
    {
        if (_decalDrag is { } drag && _HasPoint(pixel))
        {
            drag.Pixel = pixel;
            drag.SamplePending = true;
        }
    }

    private void SamplePendingSkinDecal()
    {
        if (_decalDrag is { SamplePending: true } drag)
        {
            drag.SamplePending = false;
            SampleSkinDecal(drag.Pixel);
        }
    }

    private void ReleaseSkinDecal(Vector2 pixel)
    {
        if (_decalDrag is not { } drag)
            return;

        if (drag.Pixel == pixel || !SampleSkinDecal(pixel))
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

        drag.Picked = true;
        SkinDecalPicked?.Invoke(region, hit.Uv.PosMod(1f));

        return true;
    }

    private readonly record struct PickRay(Vector3 Near, Vector3 Far);
    private readonly record struct DecalHit(float Fraction, SkinDecalRegion? Region, Vector2 Uv);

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
                if (InstanceFromId((ulong)id) is not MeshInstance3D instance || !model.IsAncestorOf(instance) ||
                    (instance.Layers & camera.CullMask) == 0 || instance.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly ||
                    !instance.IsVisibleInTree() || instance.Mesh is not ArrayMesh mesh)
                    continue;

                var inverse = instance.GlobalTransform.AffineInverse();
                var localRay = new PickRay(inverse * ray.Near, inverse * ray.Far);
                for (int surface = 0, count = mesh.GetSurfaceCount(); surface < count; surface++)
                {
                    if (mesh.SurfaceGetPrimitiveType(surface) != Mesh.PrimitiveType.Triangles || instance.GetActiveMaterial(surface) is not { } material)
                        continue;
                    if (!_materials.TryGetValue(material, out var coverage))
                    {
                        string name = material.ResourceName;
                        const string separator = "_M_";
                        int part = name.IndexOf(separator, StringComparison.Ordinal);
                        coverage = PickMaterial.Read(material) with
                        {
                            Region = SkinDecal.RegionForPart(part < 0 ? name : name.AsSpan(part + separator.Length)),
                            Images = _alphaImages
                        };
                        _materials.Add(material, coverage);
                    }
                    if (!coverage.Visible)
                        continue;
                    if (!_surfaces.TryGetValue((mesh, surface), out var geometry))
                    {
                        geometry = new(mesh, surface);
                        _surfaces.Add((mesh, surface), geometry);
                    }
                    nearest = geometry.Intersect(localRay, instance, nearest, coverage);
                }
            }

            return nearest;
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
            if (path == "res://game/shaders/character_outline.gdshader")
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
        private readonly Vector3[] _vertices;
        private readonly Vector2[] _uvs;
        private readonly int[] _indices;
        private readonly int[] _bones;
        private readonly float[] _weights;
        private readonly Vector3[][] _shapes;
        private readonly Vector3[] _deformed;
        private Transform3D[] _palette = [];

        internal PickSurface(ArrayMesh mesh, int surface)
        {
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
            Deform(instance);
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
                int a = _indices.Length == 0 ? corner : _indices[corner];
                int b = _indices.Length == 0 ? corner + 1 : _indices[corner + 1];
                int c = _indices.Length == 0 ? corner + 2 : _indices[corner + 2];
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
                    nearest = new(fraction, coverage.Region, uv);
            }

            return nearest;
        }

        private void Deform(MeshInstance3D instance)
        {
            if (ReferenceEquals(_vertices, _deformed))
                return;

            _vertices.CopyTo(_deformed, 0);
            for (int shape = 0; shape < _shapes.Length; shape++)
            {
                float weight = instance.GetBlendShapeValue(shape);
                if (weight != 0)
                    for (int vertex = 0; vertex < _deformed.Length; vertex++)
                        _deformed[vertex] += _shapes[shape][vertex] * weight;
            }
            if (_bones.Length == 0 || instance.GetSkinReference() is not { } skin)
                return;

            var skeleton = skin.GetSkeleton();
            int count = RenderingServer.SkeletonGetBoneCount(skeleton);
            if (_palette.Length != count)
                _palette = new Transform3D[count];
            for (int bind = 0; bind < count; bind++)
                _palette[bind] = RenderingServer.SkeletonBoneGetTransform(skeleton, bind);

            int influences = _bones.Length / _vertices.Length;
            for (int vertex = 0; vertex < _deformed.Length; vertex++)
            {
                var position = Vector3.Zero;
                for (int influence = vertex * influences, end = influence + influences; influence < end; influence++)
                    if (_weights[influence] > 0)
                        position += (_palette[_bones[influence]] * _deformed[vertex]) * _weights[influence];
                _deformed[vertex] = position;
            }
        }
    }
}
