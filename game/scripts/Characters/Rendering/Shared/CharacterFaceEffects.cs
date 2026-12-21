using AAReborn.Characters.Rendering.Mmd;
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
    private readonly Overlay[] _overlays;

    internal CharacterFaceEffects(IEnumerable<MeshInstance3D> meshes)
    {
        var overlays = new List<Overlay>();

        foreach (MeshInstance3D mesh in meshes)
        {
            string name = mesh.Name;

            if (name.Contains("_O_mehi", StringComparison.Ordinal))
            {
                overlays.Add(new Overlay(mesh.GetInstanceId(), Effect.Highlights));

                continue;
            }

            if (!IsEffectFrame(name))
                continue;

            mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            Effect effect = name.EndsWith("_O_namida", StringComparison.Ordinal) ? Effect.Tears : name.EndsWith("_O_hohosen", StringComparison.Ordinal) ? Effect.BlushLines : Effect.Blush;
            overlays.Add(new Overlay(mesh.GetInstanceId(), effect));
        }

        _overlays = [.. overlays];
        Apply(0, 0, 0, null);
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

    internal unsafe void Apply(float blush, float blushLines, int tearMode, bool? highlights)
    {
        var input = new Appearance(blush, blushLines, tearMode, highlights.HasValue ? highlights.Value ? 1 : 0 : -1);

        fixed (Overlay* overlays = _overlays)
        {
            NativeFace.Runtime->ApplyEffects(overlays, _overlays.Length, input);
        }
    }

    internal readonly record struct Appearance(float Blush, float Lines, int TearMode, int Highlights);

    internal enum Effect
    {
        Blush = 0,
        BlushLines = 1,
        Tears = 2,
        Highlights = 3
    }

    internal readonly record struct Overlay(ulong Mesh, Effect Effect)
    {
        internal int Surface { get; init; }
        internal ulong Material { get; init; }
        internal float NativeOpacity { get; init; }
        internal int HasTint { get; init; }
        internal Vector4 Tint { get; init; }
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
        private EffectState _state;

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

                    overlays.Add(new Overlay(mesh.GetInstanceId(), kind)
                    {
                        Surface = surface,
                        Material = material.GetInstanceId(),
                        NativeOpacity = nativeOpacity,
                        HasTint = tint.HasValue ? 1 : 0,
                        Tint = tint.GetValueOrDefault()
                    });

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

        internal unsafe void Apply(CharacterFaceExpression authored, Weights weights, MmdFaceMotion.Overrides keyed = default)
        {
            var input = new EffectInput(weights, authored.Blush, authored.BlushLines, authored.TearMode)
            {
                Tears = authored.Tears ? 1 : 0,
                Highlights = authored.EyeHighlights ? 1 : 0,
                OverrideBlush = keyed.Blush ? 1 : 0,
                OverrideLines = keyed.Lines ? 1 : 0,
                OverrideTears = keyed.Tears ? 1 : 0
            };

            fixed (Overlay* overlays = _overlays)
            {
                NativeFace.Runtime->MotionEffects(overlays, _overlays.Length, input, ref _state);
            }
        }

        internal readonly record struct Weights(float Blush, float BlushLines, float Tears, float HideHighlights);

        internal readonly record struct EffectInput(Weights Weights, float Blush, float Lines, int TearMode)
        {
            internal int Tears { get; init; }
            internal int Highlights { get; init; }
            internal int OverrideBlush { get; init; }
            internal int OverrideLines { get; init; }
            internal int OverrideTears { get; init; }
        }

        internal record struct EffectState(Weights Applied, int Initialized);
    }
}