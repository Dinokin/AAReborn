using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

// Ordinary conversation overlays use the original face meshes and texture UVs.
// Native 0x50D260/0x50D2A0 update the two bound materials' diffuse alpha;
// 0x472290 separately controls the tear mesh and eye-highlight movement.
internal sealed class CharacterFaceEffects
{
    private const int TearRenderPriority = 2;
    private const int CheekRenderPriority = 1;
    private const float AlphaByteScale = byte.MaxValue;
    private static readonly StringName OpacityParameter = "opacity";
    private readonly List<MeshInstance3D> _meshes = [];
    private float _blush;
    private float _blushLines;
    private int _tearMode;

    public CharacterFaceEffects(IEnumerable<MeshInstance3D> meshes)
    {
        Retarget(meshes);
    }

    internal static bool IsEffectMaterial(string name) => name.EndsWith("_M_hoho", StringComparison.Ordinal) || name.EndsWith("_M_hohosen", StringComparison.Ordinal) || name.EndsWith("_M_namida", StringComparison.Ordinal);

    internal static bool IsEffectFrame(string name) => name.EndsWith("_O_hoho", StringComparison.Ordinal) || name.EndsWith("_O_hohosen", StringComparison.Ordinal) || name.EndsWith("_O_namida", StringComparison.Ordinal);

    internal static bool TearsVisible(int tearMode) => (TearMode)tearMode is TearMode.Tears or TearMode.TearsAndShimmer;

    internal static bool HighlightShimmer(int tearMode) => (TearMode)tearMode is TearMode.Shimmer or TearMode.TearsAndShimmer;

    internal static Material CreateMaterial(XxMaterial native, Texture2D? originalTexture, XxSurface surface)
    {
        bool tears = native.Name.EndsWith("_M_namida", StringComparison.Ordinal);
        string shaderPath = tears ? "res://game/shaders/characters/character_face_tears.gdshader" : "res://game/shaders/characters/character_face_overlay.gdshader";

        var material = new ShaderMaterial
        {
            ResourceName = native.Name,
            Shader = GD.Load<Shader>(shaderPath),
            // Both cheeks have native submesh priority100. Keep them over opaque
            // skin, without writing depth or introducing new outline passes.
            RenderPriority = tears ? TearRenderPriority : CheekRenderPriority
        };

        if (originalTexture is not null)
            material.SetShaderParameter("decal", originalTexture);

        var diffuse = new Vector3(native.Color.R, native.Color.G, native.Color.B);
        material.SetShaderParameter("diffuse", diffuse);
        StringName opacityParameter = "opacity";
        Variant initialOpacity = tears ? native.Color.A : 0f;
        material.SetShaderParameter(opacityParameter, initialOpacity);
        material.SetShaderParameter("two_sided", surface.TwoSided);

        if (native.Name.EndsWith("_M_hoho", StringComparison.Ordinal))
            material.SetShaderParameter("coplanar_blush", true);

        StringName alphaCutoffParameter = "alpha_cutoff";
        Variant alphaCutoff = surface.AlphaCutoff / AlphaByteScale;
        material.SetShaderParameter(alphaCutoffParameter, alphaCutoff);

        return material;
    }

    public void Retarget(IEnumerable<MeshInstance3D> meshes)
    {
        _meshes.Clear();
        IEnumerable<MeshInstance3D> matchingEffectMeshes = meshes.Where(mesh => IsEffectFrame(mesh.Name));
        _meshes.AddRange(matchingEffectMeshes);

        foreach (MeshInstance3D mesh in _meshes)
            mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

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

    private static float Alpha(float normalizedAlpha) => float.IsFinite(normalizedAlpha) ? Mathf.Clamp(normalizedAlpha, 0, 1) : 0;

    private void Refresh()
    {
        foreach (MeshInstance3D mesh in _meshes)
        {
            string name = mesh.Name;
            bool tears = name.EndsWith("_O_namida", StringComparison.Ordinal);
            float opacity = tears ? 1 : name.EndsWith("_O_hohosen", StringComparison.Ordinal) ? _blushLines : _blush;
            mesh.Visible = tears ? TearsVisible(_tearMode) : opacity > 0;

            if (tears || mesh.Mesh is null)
                continue;

            for (int surface = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
            {
                if (EncounterSimpleBody.OrdinaryMaterial(mesh, surface) is ShaderMaterial material)
                {
                    material.SetShaderParameter("opacity", opacity);
                    EncounterSimpleBody.SetSurfaceOpacity(mesh, surface, opacity);
                }
            }
        }
    }

    internal enum TearMode
    {
        None = 0,
        Tears = 1,
        Shimmer = 2,
        TearsAndShimmer = 3
    }

    internal sealed class MotionEffects
    {
        private static readonly StringName TintParameter = "tint";

        private readonly Overlay[] _overlays;
        private Weights? _applied;

        internal MotionEffects(IEnumerable<MeshInstance3D> meshes)
        {
            var overlays = new List<Overlay>();

            foreach (MeshInstance3D mesh in meshes)
            {
                string name = mesh.Name;

                Effect? effect = name switch
                {
                    _ when name.EndsWith("_O_hoho", StringComparison.Ordinal) => Effect.Blush,
                    _ when name.EndsWith("_O_hohosen", StringComparison.Ordinal) => Effect.BlushLines,
                    _ when name.EndsWith("_O_namida", StringComparison.Ordinal) => Effect.Tears,
                    _ when name.AsSpan() is [.., '_', 'O', '_', 'm', 'e', 'h', 'i', 'L' or 'R', >= '0' and <= '3'] => Effect.Highlights,
                    _ => null
                };

                if (effect is not { } kind || mesh.Mesh is null)
                    continue;

                var bound = false;

                for (int surface = 0, count = mesh.Mesh.GetSurfaceCount(); surface < count; surface++)
                {
                    Material? material = EncounterSimpleBody.OrdinaryMaterial(mesh, surface);
                    Vector4? tint = null;

                    if (kind == Effect.Highlights && material is ShaderMaterial highlighted)
                    {
                        Variant parameter = highlighted.GetShaderParameter(TintParameter);

                        if (parameter.VariantType == Variant.Type.Vector4)
                        {
                            tint = parameter.AsVector4();
                        }
                        else if (parameter.VariantType == Variant.Type.Color)
                        {
                            Color color = parameter.AsColor();
                            tint = new Vector4(color.R, color.G, color.B, color.A);
                        }
                    }

                    float nativeOpacity = kind is Effect.Blush or Effect.BlushLines
                        ? 1
                        : material switch
                        {
                            ShaderMaterial shader => tint?.W ?? shader.GetShaderParameter(OpacityParameter).AsSingle(),
                            BaseMaterial3D standard => standard.AlbedoColor.A,
                            _ => 0
                        };

                    if (nativeOpacity <= 0 || material is not (ShaderMaterial or BaseMaterial3D))
                        continue;

                    overlays.Add(new Overlay(mesh, surface, material, nativeOpacity, kind) { Tint = tint });
                    bound = true;
                }

                if (!bound)
                    continue;

                switch (kind)
                {
                    case Effect.Blush:
                        HasBlush = true;

                        break;
                    case Effect.BlushLines:
                        HasBlushLines = true;

                        break;
                    case Effect.Tears:
                        HasTears = true;

                        break;
                    case Effect.Highlights:
                        HasHighlights = true;

                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(kind));
                }
            }

            _overlays = [.. overlays];
        }

        internal bool HasBlush { get; }
        internal bool HasBlushLines { get; }
        internal bool HasTears { get; }
        internal bool HasHighlights { get; }

        internal void Apply(CharacterFaceExpression authored, Weights weights)
        {
            bool showTears = TearsVisible(authored.TearMode) || (authored.TearMode == (int)TearMode.None && authored.Tears);
            var state = new Weights(weights.Blush > 0 ? weights.Blush : authored.Blush, weights.BlushLines > 0 ? weights.BlushLines : authored.BlushLines, weights.Tears > 0 ? weights.Tears : showTears ? 1 : 0, weights.HideHighlights > 0 || authored.EyeHighlights ? weights.HideHighlights : 1);

            if (_applied == state)
                return;

            Weights? previous = _applied;
            _applied = state;

            foreach (Overlay overlay in _overlays)
            {
                float strength = Strength(state, overlay.Effect);

                if (previous is { } last && Strength(last, overlay.Effect) == strength)
                    continue;

                float opacity = overlay.NativeOpacity * strength;
                overlay.Mesh.Visible = opacity > 0;

                if (overlay.Material is ShaderMaterial shader)
                {
                    if (overlay.Tint is { } tint)
                        shader.SetShaderParameter(TintParameter, tint with { W = opacity });
                    else
                        shader.SetShaderParameter(OpacityParameter, opacity);
                }
                else if (overlay.Material is BaseMaterial3D material)
                {
                    material.AlbedoColor = material.AlbedoColor with { A = opacity };
                }

                EncounterSimpleBody.SetSurfaceOpacity(overlay.Mesh, overlay.Surface, opacity);
            }
        }

        private static float Strength(Weights weights, Effect effect)
        {
            return effect switch
            {
                Effect.Blush => weights.Blush,
                Effect.BlushLines => weights.BlushLines,
                Effect.Tears => weights.Tears,
                Effect.Highlights => 1 - weights.HideHighlights,
                _ => throw new ArgumentOutOfRangeException(nameof(effect))
            };
        }

        internal readonly record struct Weights(float Blush, float BlushLines, float Tears, float HideHighlights);

        private enum Effect
        {
            Blush,
            BlushLines,
            Tears,
            Highlights
        }

        private readonly record struct Overlay(MeshInstance3D Mesh, int Surface, Material Material, float NativeOpacity, Effect Effect)
        {
            internal Vector4? Tint { get; init; }
        }
    }
}