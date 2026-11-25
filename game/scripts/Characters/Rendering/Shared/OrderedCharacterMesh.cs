using Godot;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class OrderedCharacterMesh : MeshInstance3D
{
    private const string OrderedOutline = "ordered_outline";
    private const string ScreenSourcePass = "screen_source_pass";
    private readonly List<SurfaceDraws> _draws = [];
    private ArrayMesh? _submittedMesh;
    private MeshInstance3D? _shadowCaster;
    private ShaderMaterial?[] _shadowMaterials = [];

    private sealed record SurfaceDraws(MeshInstance3D Color, MeshInstance3D? ScreenSource, MeshInstance3D? Outline);

    internal XxSortedDraw? SortedDraw
    {
        get; init;
    }
    internal Transform3D FrameTransform
    {
        get; init;
    }
    internal int RigFrame { get; init; } = -1;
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

    internal static ShaderMaterial? ScreenSource(Material? material)
    {
        return material?.HasMeta(ScreenSourcePass) == true ? material.GetMeta(ScreenSourcePass).As<ShaderMaterial>() : null;
    }

    internal static void SetScreenSource(ShaderMaterial material, ShaderMaterial source)
    {
        material.SetMeta(ScreenSourcePass, source);
    }

    internal float DistanceToBounds(Transform3D world, Vector3 eye)
    {
        if (SortedDraw is not { } sorted)
            return 0f;

        var frame = RigFrame >= 0 && GetNodeOrNull<Skeleton3D>(Skeleton) is { } rig ? rig.GetBoneGlobalPose(RigFrame) : FrameTransform;
        var boundsWorld = world * frame;

        return eye.DistanceTo(boundsWorld * sorted.BoundsMin) + eye.DistanceTo(boundsWorld * sorted.BoundsMax);
    }

    internal int SubmitDraws(float rendererDepth, int drawIndex)
    {
        if (_submittedMesh != Mesh)
            SplitSurfaces((ArrayMesh)Mesh);

        for (int surface = 0; surface < _draws.Count; surface++)
        {
            var draws = _draws[surface];
            var material = GetActiveMaterial(surface);
            if (draws.Color.MaterialOverride != material)
                draws.Color.MaterialOverride = material;

            if (_shadowCaster is not null)
                SubmitShadow(surface, material);

            // Godot sorts alpha instances by decreasing distance minus the sorting offset.
            PositionDraw(draws.Color, rendererDepth + drawIndex++);
            if (draws.ScreenSource is { } screenSource)
                SubmitPass(screenSource, ScreenSource(material), rendererDepth + drawIndex++);

            if (draws.Outline is { } outline)
                SubmitPass(outline, Outline(material), rendererDepth + drawIndex++);
        }

        if (_shadowCaster is { } caster)
            UpdateDeformation(caster);

        return drawIndex;
    }

    private void SplitSurfaces(ArrayMesh source)
    {
        foreach (var draws in _draws)
        {
            RemoveDraw(draws.Color);
            RemoveDraw(draws.ScreenSource);
            RemoveDraw(draws.Outline);
        }

        _draws.Clear();
        if (DrawPass == CharacterDrawPass.OrderedEarly && Stencil.Operation(outline: false) != XxStencilOperation.Read && CastShadow != ShadowCastingSetting.Off)
        {
            // Keep the light's original opaque casters separate from the ordered color draws.
            _shadowCaster ??= CreateDraw(source);
            _shadowCaster.Mesh = source;
            _shadowCaster.CastShadow = ShadowCastingSetting.ShadowsOnly;
            _shadowMaterials = new ShaderMaterial?[source.GetSurfaceCount()];
        }

        for (int surface = 0; surface < source.GetSurfaceCount(); surface++)
        {
            var geometry = new ArrayMesh { BlendShapeMode = source.BlendShapeMode };
            for (int shape = 0; shape < source.GetBlendShapeCount(); shape++)
                geometry.AddBlendShape(source.GetBlendShapeName(shape));

            geometry.AddSurfaceFromArrays(source.SurfaceGetPrimitiveType(surface), source.SurfaceGetArrays(surface), source.SurfaceGetBlendShapeArrays(surface));
            var material = source.SurfaceGetMaterial(surface);
            var color = CreateDraw(geometry);
            var screenSource = ScreenSource(material) is null ? null : CreateDraw(geometry);
            var outline = Outline(material) is null ? null : CreateDraw(geometry);
            _draws.Add(new(color, screenSource, outline));
        }

        Layers = 0;
        _submittedMesh = source;
    }

    private static void RemoveDraw(MeshInstance3D? draw)
    {
        if (draw is null)
            return;

        draw.Hide();
        draw.QueueFree();
    }

    private void SubmitPass(MeshInstance3D draw, ShaderMaterial? material, float offset)
    {
        draw.Visible = material is not null;
        if (draw.MaterialOverride != material)
            draw.MaterialOverride = material;

        PositionDraw(draw, offset);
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
            shader.GetShaderParameter("alpha_blend").AsBool())
        {
            SetShadowUniform(depth, "skip_surface", true);

            return;
        }

        SetShadowUniform(depth, "skip_surface", false);
        SetShadowUniform(depth, "two_sided", shader.GetShaderParameter("two_sided"));
        var cutoff = shader.GetShaderParameter("alpha_cutoff");
        SetShadowUniform(depth, "alpha_cutoff", cutoff);
        if (cutoff.AsSingle() <= 0f)
            return;

        var sharp = shader.GetShaderParameter("use_sharp_decal");
        SetShadowUniform(depth, "use_sharp_decal", sharp);
        string decal = sharp.AsBool() ? "sharp_decal" : "decal";
        SetShadowUniform(depth, decal, shader.GetShaderParameter(decal));
    }

    private static void SetShadowUniform(ShaderMaterial material, StringName parameter, Variant uniform)
    {
        if (!material.GetShaderParameter(parameter).Equals(uniform))
            material.SetShaderParameter(parameter, uniform);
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

    private void PositionDraw(MeshInstance3D draw, float offset)
    {
        if (draw.SortingOffset != offset)
            draw.SortingOffset = offset;

        UpdateDeformation(draw);
    }

    private void UpdateDeformation(MeshInstance3D draw)
    {
        if (draw.Skin != Skin)
            draw.Skin = Skin;

        for (int shape = 0; shape < GetBlendShapeCount(); shape++)
        {
            float weight = GetBlendShapeValue(shape);
            if (draw.GetBlendShapeValue(shape) != weight)
                draw.SetBlendShapeValue(shape, weight);
        }
    }
}
