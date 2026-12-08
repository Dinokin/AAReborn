using Godot;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class OrderedCharacterMesh : MeshInstance3D
{
    private static readonly StringName OrderedOutline = "ordered_outline";
    private static readonly StringName SkipSurface = "skip_surface";
    private static readonly StringName AlphaBlend = "alpha_blend";
    private static readonly StringName TwoSided = "two_sided";
    private static readonly StringName AlphaCutoff = "alpha_cutoff";
    private static readonly StringName UseSharpDecal = "use_sharp_decal";
    private static readonly StringName SharpDecal = "sharp_decal";
    private static readonly StringName Decal = "decal";
    private static readonly StringName DeformedOutlineDepthParameter = "deformed_outline_depth";
    private readonly List<SurfaceDraws> _draws = [];
    private ArrayMesh? _submittedMesh;
    private MeshInstance3D? _shadowCaster;
    private ShaderMaterial?[] _shadowMaterials = [];
    private float[] _blendWeights = [];
    private bool _hasHardwareCullMaterials;
    private bool _mirrored;

    private sealed record SurfaceDraws(MeshInstance3D Color, MeshInstance3D? Outline);

    internal XxSortedDraw? SortedDraw
    {
        get; init;
    }
    internal Transform3D FrameTransform
    {
        get; init;
    }
    internal int RigFrame { get; init; } = -1;
    internal string? CreatorRuleModel { get; init; }
    internal CharacterDrawPass DrawPass
    {
        get; init;
    }
    internal XxMeshStencil Stencil
    {
        get; set;
    }
    internal bool CastsNativeShadow
    {
        get; init;
    }
    internal float DeformedOutlineDepth { get; set; }

    public override void _Notification(int what)
    {
        if (_hasHardwareCullMaterials && (long)what is NotificationTransformChanged or NotificationEnterTree)
            _mirrored = GlobalBasis.Determinant() < 0;
    }

    internal static ShaderMaterial? Outline(Material? material)
    {
        return material?.HasMeta(OrderedOutline) == true ? material.GetMeta(OrderedOutline).As<ShaderMaterial>() : material?.NextPass as ShaderMaterial;
    }

    internal static void SetOutline(Material material, ShaderMaterial? outline)
    {
        if (outline is null)
            material.RemoveMeta(OrderedOutline);
        else
            material.SetMeta(OrderedOutline, outline);
    }

    internal float DistanceToBounds(Transform3D world, Vector3 eye)
    {
        if (SortedDraw is not { } sorted)
            return 0f;

        var frame = RigFrame >= 0 && GetNodeOrNull<Skeleton3D>(Skeleton) is { } rig ? rig.GetBoneGlobalPose(RigFrame) : FrameTransform;
        var boundsWorld = world * frame;

        return eye.DistanceTo(boundsWorld * sorted.BoundsMin) + eye.DistanceTo(boundsWorld * sorted.BoundsMax);
    }

    internal int SubmitDraws(float rendererDepth, int drawIndex, bool directionalShadows, bool detachedThumbnail = false)
    {
        var mesh = (ArrayMesh)Mesh;
        bool meshChanged = _submittedMesh != mesh;
        if (meshChanged)
            SplitSurfaces(mesh);

        UpdateShadowCaster(mesh, meshChanged, directionalShadows);
        var skin = Skin;
        for (int shape = 0; shape < _blendWeights.Length; shape++)
            _blendWeights[shape] = GetBlendShapeValue(shape);

        // Godot flips the hardware cull mode for mirrored instances, while FRONT_FACING retains the rasterized orientation.
        bool useFragmentCulling = _hasHardwareCullMaterials && (detachedThumbnail || _mirrored);
        for (int surface = 0; surface < _draws.Count; surface++)
        {
            var draws = _draws[surface];
            var material = GetActiveMaterial(surface);
            bool materialChanged = draws.Color.MaterialOverride != material;
            if (materialChanged && !_hasHardwareCullMaterials && CharacterStencil.HasHardwareToonCulling(material))
            {
                _hasHardwareCullMaterials = true;
                if (!detachedThumbnail)
                {
                    _mirrored = GlobalBasis.Determinant() < 0;
                    SetNotifyTransform(true);
                }

                useFragmentCulling = detachedThumbnail || _mirrored;
            }

            if (useFragmentCulling)
                CharacterStencil.UseFragmentToonCulling(material);
            if (materialChanged)
                draws.Color.MaterialOverride = material;

            if (_shadowCaster is not null)
                SubmitShadow(surface, material);

            // Godot sorts alpha instances by decreasing distance minus the sorting offset.
            PositionDraw(draws.Color, rendererDepth + drawIndex++, skin);
            if (draws.Outline is { } outline)
                SubmitPass(outline, Outline(material), rendererDepth + drawIndex++, skin);
        }

        if (_shadowCaster is { } caster)
            UpdateDeformation(caster, skin);

        if (useFragmentCulling)
            ClearHardwareCullBinding();

        return drawIndex;
    }

    private void SplitSurfaces(ArrayMesh source)
    {
        foreach (var draws in _draws)
        {
            RemoveDraw(draws.Color);
            RemoveDraw(draws.Outline);
        }

        _draws.Clear();
        if (_hasHardwareCullMaterials)
            ClearHardwareCullBinding();
        for (int surface = 0, surfaceCount = source.GetSurfaceCount(); surface < surfaceCount; surface++)
        {
            var geometry = DrawGeometry(source, surface);
            var material = source.SurfaceGetMaterial(surface);
            var color = CreateDraw(geometry);
            var outline = Outline(material) is null ? null : CreateDraw(geometry);
            if (outline is not null && DeformedOutlineDepth > 0f)
                outline.SetInstanceShaderParameter(DeformedOutlineDepthParameter, DeformedOutlineDepth);
            _draws.Add(new(color, outline));
        }

        int blendShapeCount = source.GetBlendShapeCount();
        if (blendShapeCount != _blendWeights.Length)
            _blendWeights = new float[blendShapeCount];

        Layers = 0;
        _submittedMesh = source;
    }

    private void ClearHardwareCullBinding()
    {
        _hasHardwareCullMaterials = false;
        SetNotifyTransform(false);
    }

    private static ArrayMesh DrawGeometry(ArrayMesh source, int surface)
    {
        if (source.GetSurfaceCount() == 1)
            return source;

        var geometry = new ArrayMesh { BlendShapeMode = source.BlendShapeMode };
        for (int shape = 0, blendShapeCount = source.GetBlendShapeCount(); shape < blendShapeCount; shape++)
            geometry.AddBlendShape(source.GetBlendShapeName(shape));

        using var arrays = source.SurfaceGetArrays(surface);
        var skinFormat = source.SurfaceGetFormat(surface) & Mesh.ArrayFormat.FlagUse8BoneWeights;
        geometry.AddSurfaceFromArrays(source.SurfaceGetPrimitiveType(surface), arrays, source.SurfaceGetBlendShapeArrays(surface), flags: skinFormat);

        return geometry;
    }

    internal void UpdateSurfaceDrawVertices(ArrayMesh source, int surface, ReadOnlySpan<byte> vertices)
    {
        // Multi-surface meshes draw from separate copies shared by the color and outline passes.
        if (_submittedMesh == source && _draws[surface].Color.Mesh is ArrayMesh geometry && geometry != source)
            geometry.SurfaceUpdateVertexRegion(0, 0, vertices);
    }

    private void UpdateShadowCaster(ArrayMesh source, bool meshChanged, bool directionalShadows)
    {
        if (directionalShadows && _shadowCaster is not null && !meshChanged)
            return;

        if (!directionalShadows || DrawPass != CharacterDrawPass.OrderedEarly || Stencil.Operation(outline: false) == XxStencilOperation.Read || CastShadow == ShadowCastingSetting.Off)
        {
            if (_shadowCaster is not null)
            {
                RemoveDraw(_shadowCaster);
                _shadowCaster = null;
                _shadowMaterials = [];
            }

            return;
        }

        // The light uses its own opaque caster alongside the ordered color draws.
        _shadowCaster ??= CreateDraw(source);
        _shadowCaster.Mesh = source;
        _shadowCaster.CastShadow = ShadowCastingSetting.ShadowsOnly;
        _shadowMaterials = new ShaderMaterial?[source.GetSurfaceCount()];
    }

    private static void RemoveDraw(MeshInstance3D? draw)
    {
        if (draw is null)
            return;

        draw.Hide();
        draw.QueueFree();
    }

    private void SubmitPass(MeshInstance3D draw, ShaderMaterial? material, float offset, Skin? skin)
    {
        draw.Visible = material is not null;
        if (draw.MaterialOverride != material)
            draw.MaterialOverride = material;

        PositionDraw(draw, offset, skin);
    }

    private void SubmitShadow(int surface, Material? material)
    {
        var depth = _shadowMaterials[surface] ??= new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/character_shadow_depth.gdshader")
        };
        var caster = _shadowCaster!;
        if (caster.GetSurfaceOverrideMaterial(surface) != depth)
            caster.SetSurfaceOverrideMaterial(surface, depth);

        if (material is not ShaderMaterial shader || CharacterStencil.SourceShaderPath(shader.Shader) is not (CharacterLighting.ToonShader or CharacterModel.OrderedUnlitShader) ||
            shader.GetShaderParameter(AlphaBlend).AsBool())
        {
            SetShadowFlag(depth, SkipSurface, true);

            return;
        }

        SetShadowFlag(depth, SkipSurface, false);
        SetShadowFlag(depth, TwoSided, shader.GetShaderParameter(TwoSided).AsBool());
        float cutoff = shader.GetShaderParameter(AlphaCutoff).AsSingle();
        if (depth.GetShaderParameter(AlphaCutoff).AsSingle() != cutoff)
            depth.SetShaderParameter(AlphaCutoff, cutoff);

        if (cutoff <= 0f)
            return;

        bool sharp = shader.GetShaderParameter(UseSharpDecal).AsBool();
        SetShadowFlag(depth, UseSharpDecal, sharp);
        var decal = sharp ? SharpDecal : Decal;
        using var texture = shader.GetShaderParameter(decal);
        using var casterTexture = depth.GetShaderParameter(decal);
        if (texture.AsGodotObject() != casterTexture.AsGodotObject())
            depth.SetShaderParameter(decal, texture);
    }

    private static void SetShadowFlag(ShaderMaterial material, StringName parameter, bool enabled)
    {
        if (material.GetShaderParameter(parameter).AsBool() != enabled)
            material.SetShaderParameter(parameter, enabled);
    }

    private MeshInstance3D CreateDraw(ArrayMesh geometry)
    {
        var draw = new MeshInstance3D
        {
            Mesh = geometry,
            Skin = Skin,
            SortingUseAabbCenter = false,
            CastShadow = ShadowCastingSetting.Off
        };
        if (Skin is not null)
            draw.Skeleton = new NodePath($"../{Skeleton}");

        AddChild(draw);
        // FramePreDraw creates these instances after the scene tree flushes transforms.
        if (draw.IsInsideTree())
            draw.ForceUpdateTransform();

        return draw;
    }

    private void PositionDraw(MeshInstance3D draw, float offset, Skin? skin)
    {
        if (draw.SortingOffset != offset)
            draw.SortingOffset = offset;

        UpdateDeformation(draw, skin);
    }

    private void UpdateDeformation(MeshInstance3D draw, Skin? skin)
    {
        if (draw.Skin != skin)
            draw.Skin = skin;

        for (int shape = 0; shape < _blendWeights.Length; shape++)
            if (draw.GetBlendShapeValue(shape) != _blendWeights[shape])
                draw.SetBlendShapeValue(shape, _blendWeights[shape]);
    }
}
