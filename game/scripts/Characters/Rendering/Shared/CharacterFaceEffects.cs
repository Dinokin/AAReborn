using Godot;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

// Ordinary conversation overlays use the original face meshes and texture UVs.
// Native 0x50D260/0x50D2A0 update the two bound materials' diffuse alpha;
// 0x472290 separately controls the tear mesh and eye-highlight movement.
internal sealed class CharacterFaceEffects
{
    internal enum TearMode
    {
        None = 0,
        Tears = 1,
        Shimmer = 2,
        TearsAndShimmer = 3
    }

    private const int TearRenderPriority = 2;
    private const int CheekRenderPriority = 1;
    private const float AlphaByteScale = byte.MaxValue;
    private readonly List<MeshInstance3D> _meshes = [];
    private float _blush;
    private float _blushLines;
    private int _tearMode;

    public CharacterFaceEffects(IEnumerable<MeshInstance3D> meshes)
    {
        Retarget(meshes);
    }

    internal static bool IsEffectMaterial(string name)
    {
        return name.EndsWith("_M_hoho", StringComparison.Ordinal) ||
        name.EndsWith("_M_hohosen", StringComparison.Ordinal) ||
        name.EndsWith("_M_namida", StringComparison.Ordinal);
    }

    internal static bool IsEffectFrame(string name)
    {
        return name.EndsWith("_O_hoho", StringComparison.Ordinal) ||
        name.EndsWith("_O_hohosen", StringComparison.Ordinal) ||
        name.EndsWith("_O_namida", StringComparison.Ordinal);
    }

    internal static bool TearsVisible(int tearMode)
    {
        return (TearMode)tearMode is TearMode.Tears or TearMode.TearsAndShimmer;
    }

    internal static bool HighlightShimmer(int tearMode)
    {
        return (TearMode)tearMode is TearMode.Shimmer or TearMode.TearsAndShimmer;
    }

    internal static Material CreateMaterial(XxMaterial native, Texture2D? originalTexture, XxSurface surface)
    {
        bool tears = native.Name.EndsWith("_M_namida", StringComparison.Ordinal);
        string shaderPath = tears ? "res://game/shaders/character_face_tears.gdshader"
            : "res://game/shaders/character_face_overlay.gdshader";
        var material = new ShaderMaterial
        {
            ResourceName = native.Name,
            Shader = GD.Load<Shader>(shaderPath),
            // Both cheeks have native submesh priority100. Keep them over opaque
            // skin, without writing depth or introducing new outline passes.
            RenderPriority = tears ? TearRenderPriority : CheekRenderPriority,
        };
        if (originalTexture is not null)
        {
            material.SetShaderParameter("decal", originalTexture);
        }

        var diffuse = new Vector3(native.Color.R, native.Color.G, native.Color.B);
        material.SetShaderParameter("diffuse", diffuse);
        global::Godot.ShaderMaterial opacityMaterial = material;
        global::Godot.StringName opacityParameter = "opacity";
        global::Godot.Variant initialOpacity = tears ? native.Color.A : 0f;
        opacityMaterial.SetShaderParameter(opacityParameter, initialOpacity);
        material.SetShaderParameter("two_sided", surface.TwoSided);
        if (native.Name.EndsWith("_M_hoho", StringComparison.Ordinal))
            material.SetShaderParameter("coplanar_blush", true);

        global::Godot.ShaderMaterial cutoutMaterial = material;
        global::Godot.StringName alphaCutoffParameter = "alpha_cutoff";
        global::Godot.Variant alphaCutoff = surface.AlphaCutoff / AlphaByteScale;
        cutoutMaterial.SetShaderParameter(alphaCutoffParameter, alphaCutoff);

        return material;
    }

    public void Retarget(IEnumerable<MeshInstance3D> meshes)
    {
        _meshes.Clear();
        global::System.Collections.Generic.List<global::Godot.MeshInstance3D> effectMeshes = _meshes;
        global::System.Collections.Generic.IEnumerable<global::Godot.MeshInstance3D> matchingEffectMeshes = meshes.Where(
            mesh => IsEffectFrame(mesh.Name));
        effectMeshes.AddRange(
            matchingEffectMeshes);
        foreach (var mesh in _meshes)
        {
            mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }

        Refresh();
    }

    // Inputs are normalized material alphas, already decoded from line columns.
    // Applying immediately matches the native setter, without an invented fade.
    public void Apply(float blush, float blushLines, int tearMode)
    {
        _blush = Alpha(blush);
        _blushLines = Alpha(blushLines);
        _tearMode = tearMode;
        Refresh();
    }

    private static float Alpha(float normalizedAlpha)
    {
        return float.IsFinite(normalizedAlpha) ? Mathf.Clamp(normalizedAlpha, 0, 1) : 0;
    }

    private void Refresh()
    {
        foreach (var mesh in _meshes)
        {
            string name = mesh.Name;
            bool tears = name.EndsWith("_O_namida", StringComparison.Ordinal);
            float opacity = tears ? 1 : name.EndsWith("_O_hohosen", StringComparison.Ordinal) ? _blushLines : _blush;
            mesh.Visible = tears ? TearsVisible(_tearMode) : opacity > 0;
            if (tears || mesh.Mesh is null)
            {
                continue;
            }

            for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
            {
                if (EncounterSimpleBody.OrdinaryMaterial(mesh, surface) is ShaderMaterial material)
                {
                    material.SetShaderParameter("opacity", opacity);
                    EncounterSimpleBody.SetSurfaceOpacity(mesh, surface, opacity);
                }
            }
        }
    }
}
