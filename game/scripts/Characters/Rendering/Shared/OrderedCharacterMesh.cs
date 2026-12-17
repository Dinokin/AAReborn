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
    private static int _materialRevision;
    private int _submittedRevision;
    private float _submittedDepth;
    private int _submittedIndex;
    private Skin? _submittedSkin;
    private Skeleton3D? _sortRig;
    private ArrayMesh? _submittedMesh;
    private MeshInstance3D? _shadowCaster;
    private ShaderMaterial?[] _shadowMaterials = [];
    private float[] _blendWeights = [];
    internal static readonly StringName DrawGroup = "_aa_ordered_meshes";
    internal static ulong TreeRevision { get; private set; }
    private bool _hasHardwareCullMaterials;
    private bool _mirrored;

    private sealed record SurfaceDraws(MeshInstance3D Color, MeshInstance3D? Outline)
    {
        internal Material? Material { get; set; }
    }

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
        get; init;
    }
    internal bool CastsNativeShadow
    {
        get; init;
    }
    internal float DeformedOutlineDepth { get; set; }

    public override void _Notification(int what)
    {
        if (what == NotificationEnterTree)
            AddToGroup(DrawGroup);

        if ((long)what is NotificationEnterTree or NotificationExitTree)
        {
            _sortRig = null;
            TreeRevision++;
        }

        if (_hasHardwareCullMaterials && (long)what is NotificationTransformChanged or NotificationEnterTree)
            _mirrored = GlobalBasis.Determinant() < 0;
    }

    internal static ShaderMaterial? Outline(Material? material)
    {
        return material?.HasMeta(OrderedOutline) == true ? material.GetMeta(OrderedOutline).As<ShaderMaterial>() : material?.NextPass as ShaderMaterial;
    }

    internal static void InvalidatePasses()
    {
        _materialRevision++;
    }

    internal static void SetOutline(Material material, ShaderMaterial? outline)
    {
        InvalidatePasses();
        if (outline is null)
            material.RemoveMeta(OrderedOutline);
        else
            material.SetMeta(OrderedOutline, outline);
    }

    internal float DistanceToBounds(Transform3D world, Vector3 eye)
    {
        if (SortedDraw is not { } sorted)
            return 0f;

        if (RigFrame >= 0 && _sortRig is null)
            _sortRig = GetNodeOrNull<Skeleton3D>(Skeleton);

        var frame = _sortRig is null ? FrameTransform : _sortRig.GetBoneGlobalPose(RigFrame);
        var boundsWorld = world * frame;

        return eye.DistanceTo(boundsWorld * sorted.BoundsMin) + eye.DistanceTo(boundsWorld * sorted.BoundsMax);
    }

    internal int SubmitDraws(float rendererDepth, int drawIndex, bool directionalShadows, bool detachedThumbnail = false)
    {
        var mesh = (ArrayMesh)Mesh;
        bool meshChanged = _submittedMesh != mesh;

        if (meshChanged)
            SplitSurfaces(mesh);

        bool hadCaster = _shadowCaster is not null;
        UpdateShadowCaster(mesh, meshChanged, directionalShadows);
        bool newCaster = !hadCaster && _shadowCaster is not null;
        bool refreshMaterials = meshChanged || newCaster || _submittedRevision != _materialRevision;
        bool reposition = meshChanged || rendererDepth != _submittedDepth || drawIndex != _submittedIndex;
        _submittedRevision = _materialRevision;
        _submittedDepth = rendererDepth;
        _submittedIndex = drawIndex;
        SyncDeformation(meshChanged || newCaster);

        // Godot flips the hardware cull mode for mirrored instances, while FRONT_FACING retains the rasterized orientation.
        bool useFragmentCulling = _hasHardwareCullMaterials && (detachedThumbnail || _mirrored);

        for (var surface = 0; surface < _draws.Count; surface++)
        {
            SurfaceDraws draws = _draws[surface];
            Material material = GetActiveMaterial(surface);
            bool materialChanged = draws.Material != material;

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

            if (materialChanged || refreshMaterials)
            {
                draws.Material = material;
                draws.Color.MaterialOverride = material;

                if (draws.Outline is { } outline)
                {
                    ShaderMaterial? pass = Outline(material);
                    outline.Visible = pass is not null;
                    outline.MaterialOverride = pass;
                }

                if (_shadowCaster is not null)
                    SubmitShadow(surface, material);
            }

            // Godot sorts alpha instances by decreasing distance minus the sorting offset.
            if (reposition)
                draws.Color.SortingOffset = rendererDepth + drawIndex;

            drawIndex++;

            if (draws.Outline is null)
                continue;

            if (reposition)
                draws.Outline.SortingOffset = rendererDepth + drawIndex;

            drawIndex++;
        }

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

    private void SyncDeformation(bool initialize)
    {
        Skin? skin = Skin;

        if (skin != _submittedSkin)
        {
            _submittedSkin = skin;

            foreach (SurfaceDraws draws in _draws)
            {
                draws.Color.Skin = skin;

                if (draws.Outline is { } outline)
                    outline.Skin = skin;
            }

            if (_shadowCaster is { } caster)
                caster.Skin = skin;
        }

        for (var shape = 0; shape < _blendWeights.Length; shape++)
        {
            float weight = GetBlendShapeValue(shape);

            if (!initialize && _blendWeights[shape] == weight)
                continue;

            _blendWeights[shape] = weight;

            foreach (SurfaceDraws draws in _draws)
            {
                draws.Color.SetBlendShapeValue(shape, weight);
                draws.Outline?.SetBlendShapeValue(shape, weight);
            }

            _shadowCaster?.SetBlendShapeValue(shape, weight);
        }
    }
}
