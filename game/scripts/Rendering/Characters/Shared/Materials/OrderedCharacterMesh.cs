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
    private bool _directionalShadows;
    private NativeRendering.DrawSource _drawSource;
    private NativeRendering.DrawSurface[] _drawSurfaces = [];
    private SurfaceDraws[] _draws = [];
    private bool _hasHardwareCullMaterials;
    private bool _hasShapes;
    private bool _mirrored;
    private OutlineOrder? _outlineOrder;
    private MeshInstance3D? _shadowCaster;
    private ShaderMaterial?[] _shadowMaterials = [];
    private nint _skinning;
    private bool _skinningChecked;
    private CharacterSkeleton? _sortRig;
    private float _submittedDepth;
    private ArrayMesh? _submittedMesh;
    private int _submittedOffset = -1;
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

    internal ShadowMaterials SharedShadows { get; init; } = null!;

    internal bool NeedsDirectionalLight { get; private set; }
    internal ReadOnlySpan<NativeRendering.DrawSurface> DrawSurfaces => _drawSurfaces;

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

        // Already split draws attach their own skin when the model enters or changes viewports.
        if (_submittedMesh is null || _hasShapes || _submittedMesh != Mesh || _submittedSkin != Skin)
            base._EnterTree();
    }

    public override void _ExitTree()
    {
        ReleaseSkinning();
        _outlineOrder?.Reset();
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
        foreach (ref readonly SurfaceDraws draws in _draws.AsSpan())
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
        ReleaseSkinning();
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

        return new NativeRendering.DrawCommand(_drawSource, first, _drawSurfaces.Length, depth, _hasShapes ? 1 : 0, depth == _submittedDepth ? _submittedOffset : -1);
    }

    internal void RecordDrawOffset(float depth, int offset)
    {
        _submittedDepth = depth;
        _submittedOffset = offset;
    }

    internal static void PrepareDraws(Node parent, JoltGarment? cloth, bool directionalShadows, bool prepareToonShaders = false)
    {
        for (int i = 0, count = parent.GetChildCount(); i < count; i++)
        {
            Node child = parent.GetChild(i);

            if (child is Node3D { Visible: false })
                continue;

            if (child is OrderedCharacterMesh mesh)
            {
                if (cloth?.PendingMesh(mesh) == true)
                    continue;

                mesh.SubmitDraws(0, 0, directionalShadows);

                if (prepareToonShaders && mesh.NeedsDirectionalLight)
                    foreach (ref readonly SurfaceDraws draw in mesh._draws.AsSpan())
                    {
                        if (draw.NeedsDirectionalLight && draw.Material is ShaderMaterial material)
                            CharacterMaterialPasses.PrepareToonShader(material, directionalShadows);
                    }
            }
            else if (child.GetChildCount() > 0)
            {
                PrepareDraws(child, cloth, directionalShadows, prepareToonShaders);
            }
        }
    }

    internal unsafe nint SharedSkinning()
    {
        if (_skinningChecked)
            return _skinning;

        _skinningChecked = true;

        if (_hasShapes || _submittedSkin is null)
            return 0;

        foreach (ref readonly NativeRendering.DrawSurface draw in _drawSurfaces.AsSpan())
        {
            if (draw.SecondPass == 0)
                continue;

            if ((_sortRig ?? GetNodeOrNull<CharacterSkeleton>(Skeleton)) is { } rig)
                fixed (NativeRendering.DrawSurface* surfaces = _drawSurfaces)
                {
                    var request = new NativeRendering.SkinRequest(rig.Handle, _drawSource.Mesh, (nint)surfaces, _drawSurfaces.Length);
                    _skinning = NativeRendering.Runtime->BindSkinning(request);
                }

            break;
        }

        return _skinning;
    }

    internal unsafe void ReleaseSkinning()
    {
        _skinningChecked = false;

        if (_skinning == 0)
            return;

        NativeRendering.Runtime->ReleaseSkinning(_skinning);
        _skinning = 0;
    }

    internal int SubmitDraws(float rendererDepth, int drawIndex, bool directionalShadows, bool detachedThumbnail = false)
    {
        RecordDrawOffset(rendererDepth, drawIndex);
        ReleaseSkinning();
        _outlineOrder?.Reset();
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
        var castsShadow = false;
        _submittedRevision = revision;
        _directionalShadows = directionalShadows;

        // Godot flips the hardware cull mode for mirrored instances, while FRONT_FACING retains the rasterized orientation.
        bool useFragmentCulling = _hasHardwareCullMaterials && (detachedThumbnail || _mirrored);
        NeedsDirectionalLight = false;

        for (var surface = 0; surface < _draws.Length; surface++)
        {
            ref SurfaceDraws draws = ref _draws[surface];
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
                    SubmitShadow(surface, material);

                _drawSurfaces[surface] = new NativeRendering.DrawSurface(draws.Color.GetInstanceId(), draws.VisibleOutline?.GetInstanceId() ?? 0, material?.GetInstanceId() ?? 0);
            }

            if (_shadowCaster is not null && _shadowMaterials[surface] != SharedShadows.Skipped)
                castsShadow = true;

            NeedsDirectionalLight |= draws.NeedsDirectionalLight;

            // Godot sorts alpha instances by decreasing distance minus the sorting offset.
            draws.Color.SortingOffset = rendererDepth + drawIndex;

            drawIndex++;

            if (draws.VisibleOutline is not { } visibleOutline)
                continue;

            visibleOutline.SortingOffset = rendererDepth + drawIndex;

            drawIndex++;
        }

        SyncDeformation(skin, meshChanged, newCaster);
        _drawSource = new NativeRendering.DrawSource(GetInstanceId(), mesh.GetInstanceId(), _submittedSkin?.GetInstanceId() ?? 0, _hasShapes && _shadowCaster is not null ? _shadowCaster.GetInstanceId() : 0);

        if (_shadowCaster is not null && _shadowCaster.Visible != castsShadow)
            _shadowCaster.Visible = castsShadow;

        if (useFragmentCulling)
            _hasHardwareCullMaterials = false;

        return drawIndex;
    }

    private void SplitSurfaces(ArrayMesh source, Skin? skin)
    {
        foreach (ref readonly SurfaceDraws draws in _draws.AsSpan())
        {
            RemoveDraw(draws.Color);
            RemoveDraw(draws.Outline);
        }

        _hasHardwareCullMaterials = false;

        long[]? copies = null;

        int surfaceCount = source.GetSurfaceCount();
        int blendShapeCount = source.GetBlendShapeCount();

        if (_draws.Length != surfaceCount)
        {
            _draws = new SurfaceDraws[surfaceCount];
            _drawSurfaces = new NativeRendering.DrawSurface[surfaceCount];
        }

        // Keep Godot's packed vertices, skin and blend shapes intact across split draws.
        using Array? packed = surfaceCount > 1 ? source._Surfaces : null;

        for (var surface = 0; surface < surfaceCount; surface++)
        {
            ArrayMesh geometry = packed is null ? source : DrawGeometry(source, packed, surface, blendShapeCount);
            _draws[surface] = new SurfaceDraws(CreateDraw(geometry, skin));

            if (geometry != source && (source.SurfaceGetFormat(surface) & Mesh.ArrayFormat.FlagUseDynamicUpdate) != 0)
            {
                copies ??= new long[surfaceCount];
                copies[surface] = unchecked((long)geometry.GetInstanceId());
            }
        }

        if (copies is not null)
            source.SetMeta("_aa_split_draws", copies);

        _hasShapes = blendShapeCount != 0;

        Layers = 0;
        _submittedMesh = source;

        // Godot allocates a skinned vertex buffer even for the layer-zero source. Blend shapes still need its weights.
        if (skin is not null && !_hasShapes && IsInsideTree())
            RenderingServer.InstanceAttachSkeleton(GetInstance(), default);
    }

    private static ArrayMesh DrawGeometry(ArrayMesh source, Array packed, int surface, int blendShapeCount)
    {
        var geometry = new ArrayMesh
        {
            BlendShapeMode = source.BlendShapeMode
        };

        for (var shape = 0; shape < blendShapeCount; shape++)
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
        _shadowMaterials = new ShaderMaterial?[_draws.Length];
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
        ShaderMaterial depth;

        if (material is not ShaderMaterial shader || CharacterMaterialPasses.SourceShaderPath(shader.Shader) is not (CharacterLighting.ToonShader or CharacterModel.OrderedUnlitShader) || shader.GetShaderParameter(CharacterModel.Uniforms.AlphaBlend).AsBool())
        {
            depth = SharedShadows.Skipped ??= ShadowMaterials.Create(CharacterModel.Uniforms.SkipSurface);
        }
        else
        {
            bool twoSided = shader.GetShaderParameter(CharacterModel.Uniforms.TwoSided).AsBool();
            float cutoff = shader.GetShaderParameter(CharacterModel.Uniforms.AlphaCutoff).AsSingle();
            depth = cutoff <= 0f ? SharedShadows.Opaque(twoSided) : CutoutShadow(_shadowMaterials[surface], shader, twoSided, cutoff);
        }

        if (_shadowMaterials[surface] == depth)
            return;

        _shadowMaterials[surface] = depth;
        _shadowCaster!.SetSurfaceOverrideMaterial(surface, depth);
    }

    private ShaderMaterial CutoutShadow(ShaderMaterial? depth, ShaderMaterial shader, bool twoSided, float cutoff)
    {
        // Only cutout casters have mutable per-surface texture bindings.
        if (depth is null || SharedShadows.Contains(depth))
            depth = ShadowMaterials.Create();

        SetShadowFlag(depth, CharacterModel.Uniforms.TwoSided, twoSided);

        if (depth.GetShaderParameter(CharacterModel.Uniforms.AlphaCutoff).AsSingle() != cutoff)
            depth.SetShaderParameter(CharacterModel.Uniforms.AlphaCutoff, cutoff);

        bool sharp = shader.GetShaderParameter(CharacterModel.Uniforms.UseSharpDecal).AsBool();
        SetShadowFlag(depth, CharacterModel.Uniforms.UseSharpDecal, sharp);
        StringName decal = sharp ? CharacterModel.Uniforms.SharpDecal : CharacterModel.Uniforms.Decal;
        using Variant texture = shader.GetShaderParameter(decal);
        using Variant casterTexture = depth.GetShaderParameter(decal);

        if (texture.AsGodotObject() != casterTexture.AsGodotObject())
            depth.SetShaderParameter(decal, texture);

        return depth;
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
                foreach (ref readonly SurfaceDraws draws in _draws.AsSpan())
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

        foreach (ref readonly SurfaceDraws draws in _draws.AsSpan())
        {
            NativeRendering.CopyWeights(this, draws.Color);

            if (draws.VisibleOutline is { } outline)
                NativeRendering.CopyWeights(this, outline);
        }

        if (_shadowCaster is { } shadow)
            NativeRendering.CopyWeights(this, shadow);
    }

    internal sealed class ShadowMaterials
    {
        internal ShaderMaterial? Skipped;
        private ShaderMaterial? _singleSided;
        private ShaderMaterial? _twoSided;

        internal ShaderMaterial Opaque(bool twoSided)
        {
            if (twoSided)
                return _twoSided ??= Create(CharacterModel.Uniforms.TwoSided);

            return _singleSided ??= Create();
        }

        internal bool Contains(ShaderMaterial material) => material == _singleSided || material == _twoSided || material == Skipped;

        internal static ShaderMaterial Create(StringName? enabled = null)
        {
            var material = new ShaderMaterial
            {
                Shader = CharacterModel.Shaders.ShadowDepth
            };

            if (enabled is not null)
                material.SetShaderParameter(enabled, true);

            return material;
        }
    }

    internal sealed class ViewportMeshes(Viewport viewport)
    {
        internal readonly StringName Group = new($"_aa_ordered_meshes_{viewport.GetInstanceId()}");
        internal int LiquidEffects;
        internal OutlineOrder? Outlines;
        internal ulong Revision;
    }

    internal sealed class OutlineOrder
    {
        // The backdrop and simple body occupy the first two priorities.
        private const int FirstPriority = (int)Material.RenderPriorityMin + 2;
        internal readonly List<OrderedCharacterMesh> Meshes = [];
        private readonly Dictionary<Material, int> _lastUse = [];
        private readonly List<int> _paired = [];
        private readonly List<Passes> _passes = [];

        internal void Add(OrderedCharacterMesh mesh)
        {
            Meshes.Add(mesh);
            mesh._outlineOrder = this;

            foreach (ref readonly SurfaceDraws draw in mesh._draws.AsSpan())
            {
                if (draw.Material is not { RenderPriority: CharacterMaterialPasses.WritePriority } color)
                    continue;

                Material? outline = draw.VisibleOutline?.MaterialOverride;
                _lastUse[color] = _passes.Count;

                if (outline is { RenderPriority: CharacterMaterialPasses.WritePriority })
                    _lastUse[outline] = _passes.Count;
                else
                    outline = null;

                _passes.Add(new Passes(draw.Color, draw.VisibleOutline, color, outline));
            }
        }

        internal void Apply()
        {
            int lastShared = -1;

            // A shared material has only one priority. Keep its entire interval in depth order.
            // Only an isolated outline can use the color instance's skinned vertices and depth.
            for (var index = 0; index < _passes.Count && FirstPriority + _paired.Count < CharacterMaterialPasses.WritePriority; index++)
            {
                Passes draw = _passes[index];
                int last = _lastUse[draw.Color];

                if (draw.Outline is { } outline)
                {
                    last = Math.Max(last, _lastUse[outline]);

                    if (lastShared < index && last == index)
                    {
                        draw.Instance.MaterialOverlay = outline;
                        draw.Edge!.Visible = false;
                        _paired.Add(index);
                    }
                }

                lastShared = Math.Max(lastShared, last);
            }

            if (_paired.Count == 0)
                return;

            // Keep the final outline and all following draws at their original priority.
            var pair = 0;

            for (var index = 0; index <= _paired[^1]; index++)
            {
                Passes draw = _passes[index];

                if (_lastUse[draw.Color] == index)
                    draw.Color.RenderPriority = FirstPriority + pair;

                if (_paired[pair] == index)
                    pair++;

                if (pair < _paired.Count && draw.Outline is { } outline && _lastUse[outline] == index)
                    outline.RenderPriority = FirstPriority + pair;
            }
        }

        internal void Reset()
        {
            foreach (OrderedCharacterMesh mesh in Meshes)
            {
                mesh._outlineOrder = null;
                mesh._skinningChecked = mesh._skinning != 0;
            }

            foreach (int index in _paired)
            {
                Passes draw = _passes[index];
                draw.Instance.MaterialOverlay = null;
                draw.Edge!.Visible = true;
            }

            if (_paired.Count != 0)
                foreach (Material material in _lastUse.Keys)
                {
                    if (material.RenderPriority < CharacterMaterialPasses.WritePriority)
                        material.RenderPriority = CharacterMaterialPasses.WritePriority;
                }

            Meshes.Clear();
            _passes.Clear();
            _lastUse.Clear();
            _paired.Clear();
        }

        private readonly record struct Passes(MeshInstance3D Instance, MeshInstance3D? Edge, Material Color, Material? Outline);
    }

    private sealed class MaterialChange
    {
        internal long Revision;
    }

    private record struct SurfaceDraws(MeshInstance3D Color)
    {
        internal MeshInstance3D? Outline { get; set; }
        internal Material? Material { get; set; }
        internal bool OutlineEnabled { get; set; }
        internal readonly MeshInstance3D? VisibleOutline => OutlineEnabled ? Outline : null;
        internal bool NeedsDirectionalLight { get; set; }
    }
}