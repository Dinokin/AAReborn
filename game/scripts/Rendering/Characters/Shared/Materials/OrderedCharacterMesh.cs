using System.Runtime.CompilerServices;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Rendering.Characters.Shared.Physics;
using Godot;
using Array = Godot.Collections.Array;

namespace AAReborn.Rendering.Characters.Shared.Materials;

internal sealed partial class OrderedCharacterMesh : CharacterSurface
{
    private static readonly StringName OrderedOutline = "ordered_outline";
    private static readonly ConditionalWeakTable<Material, MaterialChange> Changes = new();
    private static long _materialRevision;
    private static readonly ConditionalWeakTable<Viewport, ViewportMeshes> Groups = new();
    private readonly List<SurfaceDraws> _draws = [];
    private bool _directionalShadows;
    private NativeRendering.DrawSource _drawSource;
    private NativeRendering.DrawSurface[] _drawSurfaces = [];
    private bool _hasHardwareCullMaterials;
    private bool _hasShapes;
    private bool _mirrored;
    private MeshInstance3D? _shadowCaster;
    private ShaderMaterial?[] _shadowMaterials = [];
    private CharacterSkeleton? _sortRig;
    private ArrayMesh? _submittedMesh;
    private long _submittedRevision;
    private Skin? _submittedSkin;

    internal XxSortedDraw? SortedDraw { get; init; }

    internal Transform3D FrameTransform { get; set; }

    internal int RigFrame { get; set; } = -1;
    internal string SourceFrame { get; set; } = "";
    internal string? CreatorRuleModel { get; init; }

    internal CharacterDrawPass DrawPass { get; init; }

    internal XxMeshStencil Stencil { get; init; }

    internal bool CampusFootwear { get; set; }

    internal bool CastsNativeShadow { get; init; }

    internal bool NeedsDirectionalLight { get; private set; }

    internal static ViewportMeshes InViewport(Viewport viewport)
    {
        return Groups.GetValue(viewport, static owner => new ViewportMeshes(owner));
    }

    public override void _EnterTree()
    {
        _sortRig = null;
        ViewportMeshes meshes = InViewport(GetViewport());
        AddToGroup(meshes.Group);
        meshes.Revision++;
        base._EnterTree();
    }

    public override void _ExitTree()
    {
        _sortRig = null;
        ViewportMeshes meshes = InViewport(GetViewport());
        RemoveFromGroup(meshes.Group);
        meshes.Revision++;
    }

    internal void UpdateMirroring(in Basis world, bool spatialChain)
    {
        if (_hasHardwareCullMaterials)
            _mirrored = (spatialChain ? world : GlobalBasis).Determinant() < 0;
    }

    internal static ShaderMaterial? Outline(Material? material)
    {
        if (material?.HasMeta(OrderedOutline) != true)
            return material?.NextPass as ShaderMaterial;

        using Variant pass = material.GetMeta(OrderedOutline);

        return pass.As<ShaderMaterial>();
    }

    internal static void InvalidatePasses(Material material)
    {
        // Publish the stamp only after every user of this material can see it, including detached workers.
        lock (Changes)
        {
            long revision = _materialRevision + 1;
            Changes.GetOrCreateValue(material).Revision = revision;
            Volatile.Write(ref _materialRevision, revision);
        }
    }

    private bool HasChangedMaterial(long revision)
    {
        foreach (SurfaceDraws draws in _draws)
        {
            if (draws.Material is { } material && Changes.TryGetValue(material, out MaterialChange? change) && change.Revision > _submittedRevision)
                return true;
        }

        _submittedRevision = revision;

        return false;
    }

    internal static void SetOutline(Material material, ShaderMaterial? outline)
    {
        // Native submission checks material IDs. Only in-place edits need to invalidate existing draws.
        if (outline is null)
            material.RemoveMeta(OrderedOutline);
        else
            material.SetMeta(OrderedOutline, outline);
    }

    internal void ResetForTransfer(Skin skin)
    {
        Transform = Transform3D.Identity;
        Visible = true;
        Skin = skin;
        MaterialOverride = null;
        _drawSource = default;
        _sortRig = null;

        SyncDeformation(skin, false, false);
    }

    internal NativeRendering.DrawBounds DrawBounds(in XxSortedDraw sorted, Transform3D world)
    {
        if (RigFrame >= 0 && _sortRig is null)
            _sortRig = GetNodeOrNull<CharacterSkeleton>(Skeleton);

        if (_sortRig is null)
            world *= FrameTransform;

        return new NativeRendering.DrawBounds
        {
            Rig = _sortRig?.Handle ?? 0,
            Bone = RigFrame,
            World = world,
            Minimum = sorted.BoundsMin,
            Maximum = sorted.BoundsMax
        };
    }

    internal NativeRendering.DrawCommand QueueDraws(List<NativeRendering.DrawSurface> surfaces, float depth, bool directionalShadows, bool detachedThumbnail)
    {
        if (_drawSource.Instance == 0 || directionalShadows != _directionalShadows || (_hasHardwareCullMaterials && (detachedThumbnail || _mirrored)))
            return default;

        long revision = Volatile.Read(ref _materialRevision);

        if (_submittedRevision != revision && HasChangedMaterial(revision))
            return default;

        if (directionalShadows && _shadowCaster is null && DrawPass == CharacterDrawPass.OrderedEarly && Stencil.Operation(false) != XxStencilOperation.Read && CastShadow != ShadowCastingSetting.Off)
            return default;

        int first = surfaces.Count;
        surfaces.AddRange(_drawSurfaces.AsSpan());

        return new NativeRendering.DrawCommand(_drawSource, first, _drawSurfaces.Length, depth, _hasShapes ? 1 : 0);
    }

    internal static void PrepareDraws(Node parent, JoltGarment? cloth, bool directionalShadows)
    {
        for (int i = 0, count = parent.GetChildCount(); i < count; i++)
        {
            Node child = parent.GetChild(i);

            if (child is Node3D { Visible: false })
                continue;

            if (child is OrderedCharacterMesh mesh)
            {
                if (cloth?.PendingMesh(mesh) != true)
                    mesh.SubmitDraws(0, 0, directionalShadows);
            }
            else if (child.GetChildCount() > 0)
            {
                PrepareDraws(child, cloth, directionalShadows);
            }
        }
    }

    internal int SubmitDraws(float rendererDepth, int drawIndex, bool directionalShadows, bool detachedThumbnail = false)
    {
        var mesh = (ArrayMesh)Mesh;
        bool meshChanged = _submittedMesh != mesh;
        Skin? skin = Skin;

        if (meshChanged)
            SplitSurfaces(mesh, skin);

        bool hadCaster = _shadowCaster is not null;
        UpdateShadowCaster(mesh, meshChanged, directionalShadows, skin);
        bool newCaster = !hadCaster && _shadowCaster is not null;
        long revision = Volatile.Read(ref _materialRevision);
        bool refreshMaterials = meshChanged || newCaster || _drawSource.Instance == 0 || _submittedRevision != revision;
        var shadowChanged = false;
        _submittedRevision = revision;
        _directionalShadows = directionalShadows;

        // Godot flips the hardware cull mode for mirrored instances, while FRONT_FACING retains the rasterized orientation.
        bool useFragmentCulling = _hasHardwareCullMaterials && (detachedThumbnail || _mirrored);
        NeedsDirectionalLight = false;

        for (var surface = 0; surface < _draws.Count; surface++)
        {
            SurfaceDraws draws = _draws[surface];
            Material? material = GetActiveMaterial(surface);
            bool materialChanged = meshChanged || draws.Material != material;

            if (materialChanged && !_hasHardwareCullMaterials && CharacterMaterialPasses.HasHardwareToonCulling(material))
            {
                _hasHardwareCullMaterials = true;

                if (!detachedThumbnail)
                    _mirrored = IsInsideTree() && GlobalBasis.Determinant() < 0;

                useFragmentCulling = detachedThumbnail || _mirrored;
            }

            if (useFragmentCulling)
                CharacterMaterialPasses.UseFragmentToonCulling(material);

            if (materialChanged || refreshMaterials)
            {
                draws.Material = material;
                draws.Color.MaterialOverride = material;
                draws.NeedsDirectionalLight = CharacterMaterialPasses.NeedsDirectionalLight(material);

                ShaderMaterial? pass = Outline(material);
                draws.OutlineEnabled = pass is not null && pass.GetShaderParameter(CharacterModel.Uniforms.OutlineEnabled).AsBool();

                if (draws.OutlineEnabled && draws.Outline is null)
                    draws.Outline = CreateDraw((ArrayMesh)draws.Color.Mesh, skin);

                if (draws.Outline is { } outline)
                {
                    outline.Visible = draws.OutlineEnabled;
                    outline.MaterialOverride = pass;
                }

                if (_shadowCaster is not null)
                {
                    SubmitShadow(surface, material);
                    shadowChanged = true;
                }
            }

            NeedsDirectionalLight |= draws.NeedsDirectionalLight;
            MeshInstance3D? visibleOutline = draws.OutlineEnabled ? draws.Outline : null;

            // Godot sorts alpha instances by decreasing distance minus the sorting offset.
            _drawSurfaces[surface] = new NativeRendering.DrawSurface(draws.Color.GetInstanceId(), visibleOutline?.GetInstanceId() ?? 0, material?.GetInstanceId() ?? 0);
            draws.Color.SortingOffset = rendererDepth + drawIndex;

            drawIndex++;

            if (visibleOutline is null)
                continue;

            visibleOutline.SortingOffset = rendererDepth + drawIndex;

            drawIndex++;
        }

        SyncDeformation(skin, meshChanged, newCaster);
        _drawSource = new NativeRendering.DrawSource(GetInstanceId(), mesh.GetInstanceId(), _submittedSkin?.GetInstanceId() ?? 0, _hasShapes && _shadowCaster is not null ? _shadowCaster.GetInstanceId() : 0);

        if (shadowChanged)
            _shadowCaster!.Visible = System.Array.Exists(_shadowMaterials, CastsShadow);

        if (useFragmentCulling)
            _hasHardwareCullMaterials = false;

        return drawIndex;

        static bool CastsShadow(ShaderMaterial? depth) => depth is not null && !depth.GetShaderParameter(CharacterModel.Uniforms.SkipSurface).AsBool();
    }

    private void SplitSurfaces(ArrayMesh source, Skin? skin)
    {
        foreach (SurfaceDraws draws in _draws)
        {
            RemoveDraw(draws.Color);
            RemoveDraw(draws.Outline);
        }

        _draws.Clear();

        _hasHardwareCullMaterials = false;

        long[]? copies = null;

        int surfaceCount = source.GetSurfaceCount();
        // Keep Godot's packed vertices, skin and blend shapes intact across split draws.
        using Array? packed = surfaceCount > 1 ? source._Surfaces : null;

        for (var surface = 0; surface < surfaceCount; surface++)
        {
            ArrayMesh geometry = packed is null ? source : DrawGeometry(source, packed, surface);
            _draws.Add(new SurfaceDraws(CreateDraw(geometry, skin)));

            if (geometry != source && (source.SurfaceGetFormat(surface) & Mesh.ArrayFormat.FlagUseDynamicUpdate) != 0)
            {
                copies ??= new long[surfaceCount];
                copies[surface] = unchecked((long)geometry.GetInstanceId());
            }
        }

        if (copies is not null)
            source.SetMeta("_aa_split_draws", copies);

        _hasShapes = source.GetBlendShapeCount() != 0;

        Layers = 0;
        _submittedMesh = source;

        if (_drawSurfaces.Length != _draws.Count)
            _drawSurfaces = new NativeRendering.DrawSurface[_draws.Count];
    }

    private static ArrayMesh DrawGeometry(ArrayMesh source, Array packed, int surface)
    {
        var geometry = new ArrayMesh
        {
            BlendShapeMode = source.BlendShapeMode
        };

        for (int shape = 0, blendShapeCount = source.GetBlendShapeCount(); shape < blendShapeCount; shape++)
            geometry.AddBlendShape(source.GetBlendShapeName(shape));

        using Variant entry = packed[surface];

        using var single = new Array
        {
            entry
        };

        geometry._Surfaces = single;
        geometry.SurfaceSetMaterial(0, null);

        return geometry;
    }

    private void UpdateShadowCaster(ArrayMesh source, bool meshChanged, bool directionalShadows, Skin? skin)
    {
        if (directionalShadows && _shadowCaster is not null && !meshChanged)
            return;

        if (!directionalShadows || DrawPass != CharacterDrawPass.OrderedEarly || Stencil.Operation(false) == XxStencilOperation.Read || CastShadow == ShadowCastingSetting.Off)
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
        _shadowCaster ??= CreateDraw(source, skin);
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
        ShaderMaterial depth = _shadowMaterials[surface] ??= new ShaderMaterial
        {
            Shader = CharacterModel.Shaders.ShadowDepth
        };

        MeshInstance3D caster = _shadowCaster!;

        if (caster.GetSurfaceOverrideMaterial(surface) != depth)
            caster.SetSurfaceOverrideMaterial(surface, depth);

        if (material is not ShaderMaterial shader || CharacterMaterialPasses.SourceShaderPath(shader.Shader) is not (CharacterLighting.ToonShader or CharacterModel.OrderedUnlitShader) || shader.GetShaderParameter(CharacterModel.Uniforms.AlphaBlend).AsBool())
        {
            SetShadowFlag(depth, CharacterModel.Uniforms.SkipSurface, true);

            return;
        }

        SetShadowFlag(depth, CharacterModel.Uniforms.SkipSurface, false);
        SetShadowFlag(depth, CharacterModel.Uniforms.TwoSided, shader.GetShaderParameter(CharacterModel.Uniforms.TwoSided).AsBool());
        float cutoff = shader.GetShaderParameter(CharacterModel.Uniforms.AlphaCutoff).AsSingle();

        if (depth.GetShaderParameter(CharacterModel.Uniforms.AlphaCutoff).AsSingle() != cutoff)
            depth.SetShaderParameter(CharacterModel.Uniforms.AlphaCutoff, cutoff);

        if (cutoff <= 0f)
            return;

        bool sharp = shader.GetShaderParameter(CharacterModel.Uniforms.UseSharpDecal).AsBool();
        SetShadowFlag(depth, CharacterModel.Uniforms.UseSharpDecal, sharp);
        StringName decal = sharp ? CharacterModel.Uniforms.SharpDecal : CharacterModel.Uniforms.Decal;
        using Variant texture = shader.GetShaderParameter(decal);
        using Variant casterTexture = depth.GetShaderParameter(decal);

        if (texture.AsGodotObject() != casterTexture.AsGodotObject())
            depth.SetShaderParameter(decal, texture);
    }

    private static void SetShadowFlag(ShaderMaterial material, StringName parameter, bool enabled)
    {
        if (material.GetShaderParameter(parameter).AsBool() != enabled)
            material.SetShaderParameter(parameter, enabled);
    }

    private MeshInstance3D CreateDraw(ArrayMesh geometry, Skin? skin)
    {
        var draw = new CharacterSurface
        {
            Mesh = geometry,
            Skin = skin,
            SortingUseAabbCenter = false,
            CastShadow = ShadowCastingSetting.Off
        };

        if (skin is not null)
            draw.Skeleton = new NodePath($"../{Skeleton}");

        AddChild(draw);

        // FramePreDraw creates these instances after the scene tree flushes transforms.
        if (draw.IsInsideTree())
            draw.ForceUpdateTransform();

        return draw;
    }

    private void SyncDeformation(Skin? skin, bool newDraws, bool newCaster)
    {
        if (skin != _submittedSkin)
        {
            _submittedSkin = skin;

            if (!newDraws)
                foreach (SurfaceDraws draws in _draws)
                {
                    Rebind(draws.Color, skin);

                    if (draws.Outline is { } outline)
                        Rebind(outline, skin);
                }

            if (!newCaster && _shadowCaster is { } caster)
                Rebind(caster, skin);
        }

        if (!_hasShapes)
            return;

        foreach (SurfaceDraws draws in _draws)
        {
            NativeRendering.CopyWeights(this, draws.Color);

            if (draws.OutlineEnabled && draws.Outline is { } outline)
                NativeRendering.CopyWeights(this, outline);
        }

        if (_shadowCaster is { } shadow)
            NativeRendering.CopyWeights(this, shadow);
    }

    internal sealed class ViewportMeshes(Viewport viewport)
    {
        internal readonly StringName Group = new($"_aa_ordered_meshes_{viewport.GetInstanceId()}");
        internal int LiquidEffects;
        internal ulong Revision;
    }

    private sealed class MaterialChange
    {
        internal long Revision;
    }

    private sealed record SurfaceDraws(MeshInstance3D Color)
    {
        internal MeshInstance3D? Outline { get; set; }
        internal Material? Material { get; set; }
        internal bool OutlineEnabled { get; set; }
        internal bool NeedsDirectionalLight { get; set; }
    }
}