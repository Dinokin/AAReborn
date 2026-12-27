using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Face;

// Ordinary conversation overlays use the original face meshes and texture UVs.
// Native 0x50D260/0x50D2A0 update the two bound materials' diffuse alpha;
// 0x472290 separately controls the tear mesh and eye-highlight movement.
internal sealed class CharacterFaceEffects
{
    private const int TearRenderPriority = 2;
    private const int CheekRenderPriority = 1;
    private const float AlphaByteScale = byte.MaxValue;
    private readonly Overlay[] _overlays;
    private readonly List<NativeRendering.MaterialUpdate> _updates;

    internal CharacterFaceEffects(IEnumerable<MeshInstance3D> meshes)
    {
        var overlays = new List<Overlay>();

        foreach (MeshInstance3D mesh in meshes)
        {
            string name = mesh.Name;

            if (name.Contains("_O_mehi", StringComparison.Ordinal))
            {
                overlays.Add(new Overlay(mesh, Effect.Highlights));

                continue;
            }

            if (!IsEffectFrame(name))
                continue;

            mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            Effect effect = name.EndsWith("_O_namida", StringComparison.Ordinal) ? Effect.Tears : name.EndsWith("_O_hohosen", StringComparison.Ordinal) ? Effect.BlushLines : Effect.Blush;
            overlays.Add(new Overlay(mesh, effect));
        }

        _overlays = [.. overlays];
        _updates = new List<NativeRendering.MaterialUpdate>(_overlays.Length);
        Apply(0, 0, 0, null);
    }

    internal static bool IsEffectMaterial(string name) => name.EndsWith("_M_hoho", StringComparison.Ordinal) || name.EndsWith("_M_hohosen", StringComparison.Ordinal) || name.EndsWith("_M_namida", StringComparison.Ordinal);

    internal static bool IsEffectFrame(string name) => name.EndsWith("_O_hoho", StringComparison.Ordinal) || name.EndsWith("_O_hohosen", StringComparison.Ordinal) || name.EndsWith("_O_namida", StringComparison.Ordinal);

    internal static bool TearsVisible(int tearMode) => (TearMode)tearMode is TearMode.Tears or TearMode.TearsAndShimmer;

    internal static bool HighlightShimmer(int tearMode) => (TearMode)tearMode is TearMode.Shimmer or TearMode.TearsAndShimmer;

    internal static Material CreateMaterial(XxMaterial native, Texture2D? originalTexture, XxSurface surface)
    {
        bool tears = native.Name.EndsWith("_M_namida", StringComparison.Ordinal);

        var material = new ShaderMaterial
        {
            ResourceName = native.Name,
            Shader = tears ? CharacterModel.Shaders.FaceTears : CharacterModel.Shaders.FaceOverlay,
            // Both cheeks have native submesh priority100. Keep them over opaque
            // skin, without writing depth or introducing new outline passes.
            RenderPriority = tears ? TearRenderPriority : CheekRenderPriority
        };

        if (originalTexture is not null)
            material.SetShaderParameter(CharacterModel.Uniforms.Decal, originalTexture);

        var diffuse = new Vector3(native.Color.R, native.Color.G, native.Color.B);
        material.SetShaderParameter(CharacterModel.Uniforms.Diffuse, diffuse);
        Variant initialOpacity = tears ? native.Color.A : 0f;
        material.SetShaderParameter(CharacterModel.Uniforms.Opacity, initialOpacity);
        material.SetShaderParameter(CharacterModel.Uniforms.TwoSided, surface.TwoSided);

        if (native.Name.EndsWith("_M_hoho", StringComparison.Ordinal))
            material.SetShaderParameter("coplanar_blush", true);

        Variant alphaCutoff = surface.AlphaCutoff / AlphaByteScale;
        material.SetShaderParameter(CharacterModel.Uniforms.AlphaCutoff, alphaCutoff);

        return material;
    }

    internal void Apply(float blush, float blushLines, int tearMode, bool? highlights)
    {
        _updates.Clear();

        foreach (Overlay overlay in _overlays)
        {
            MeshInstance3D mesh = overlay.Mesh;

            if (!GodotObject.IsInstanceValid(mesh))
                continue;

            switch (overlay.Effect)
            {
                case Effect.Highlights:
                    if (highlights.HasValue)
                        _updates.Add(new NativeRendering.MaterialUpdate(overlay.Instance, highlights.Value));

                    continue;
                case Effect.Tears:
                    _updates.Add(new NativeRendering.MaterialUpdate(overlay.Instance, TearsVisible(tearMode)));

                    continue;
                case Effect.Blush:
                case Effect.BlushLines:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(overlay));
            }

            float intensity = overlay.Effect == Effect.Blush ? blush : blushLines;
            float opacity = float.IsFinite(intensity) ? Math.Clamp(intensity, 0f, 1f) : 0f;
            _updates.Add(new NativeRendering.MaterialUpdate(overlay.Instance, opacity > 0));

            for (int surface = 0, count = mesh.Mesh?.GetSurfaceCount() ?? 0; surface < count; surface++)
            {
                EncounterSimpleBody.SurfaceMaterials materials = EncounterSimpleBody.Materials(mesh, surface);

                if (materials.Ordinary is not ShaderMaterial shader)
                    continue;

                _updates.Add(new NativeRendering.MaterialUpdate
                {
                    Material = shader.GetInstanceId(),
                    Secondary = materials.Simple?.GetInstanceId() ?? 0,
                    Write = NativeRendering.MaterialWrite.Scalar,
                    Color = new Vector4(0, 0, 0, opacity)
                });
            }
        }

        Submit(CollectionsMarshal.AsSpan(_updates));
    }

    private static unsafe void Submit(ReadOnlySpan<NativeRendering.MaterialUpdate> updates)
    {
        if (updates.IsEmpty)
            return;

        fixed (NativeRendering.MaterialUpdate* changes = updates)
        {
            fixed (byte* scalar = "opacity"u8, vector = "tint"u8, secondary = "material_alpha"u8)
            {
                var names = new NativeRendering.MaterialParameters((nint)scalar, (nint)vector, (nint)secondary);
                NativeRendering.Runtime->SubmitMaterials(changes, updates.Length, names);
            }
        }
    }

    private enum Effect
    {
        Blush,
        BlushLines,
        Tears,
        Highlights
    }

    private readonly record struct Overlay(MeshInstance3D Mesh, Effect Effect)
    {
        internal ulong Instance { get; } = Mesh.GetInstanceId();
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
        private readonly bool _hasLeftHighlight;
        private readonly bool _hasRightHighlight;
        private readonly MotionOverlay[] _overlays;
        private readonly NativeRendering.MaterialUpdate[] _updates;
        private Strengths? _applied;
        private Strengths _basis;
        private int _revision;

        internal MotionEffects(IEnumerable<MeshInstance3D> meshes)
        {
            var overlays = new List<MotionOverlay>();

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

                var target = new Overlay(mesh, kind);
                var bound = false;

                for (int surface = 0, count = mesh.Mesh.GetSurfaceCount(); surface < count; surface++)
                {
                    EncounterSimpleBody.SurfaceMaterials materials = EncounterSimpleBody.Materials(mesh, surface);
                    Material? material = materials.Ordinary;
                    Vector4? tint = null;

                    if (kind == Effect.Highlights && material is ShaderMaterial highlighted)
                    {
                        Variant parameter = highlighted.GetShaderParameter(CharacterModel.Uniforms.Tint);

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
                            ShaderMaterial shader => tint?.W ?? shader.GetShaderParameter(CharacterModel.Uniforms.Opacity).AsSingle(),
                            BaseMaterial3D standard => standard.AlbedoColor.A,
                            _ => 0
                        };

                    if (nativeOpacity <= 0 || material is not (ShaderMaterial or BaseMaterial3D))
                        continue;

                    overlays.Add(new MotionOverlay(target, surface)
                    {
                        Left = kind == Effect.Highlights && name[^2] == 'L',
                        Material = material.GetInstanceId(),
                        Simple = materials.Simple?.GetInstanceId() ?? 0,
                        NativeOpacity = nativeOpacity,
                        Write = material is BaseMaterial3D ? NativeRendering.MaterialWrite.AlbedoAlpha : tint.HasValue ? NativeRendering.MaterialWrite.Vector : NativeRendering.MaterialWrite.Scalar,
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

                        if (name[^2] == 'L')
                            _hasLeftHighlight = true;
                        else
                            _hasRightHighlight = true;

                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(kind));
                }
            }

            _overlays = [.. overlays];
            _updates = new NativeRendering.MaterialUpdate[_overlays.Length];
            _revision = EncounterSimpleBody.Revision;
        }

        internal bool HasBlush { get; }
        internal bool HasBlushLines { get; }
        internal bool HasTears { get; }
        internal bool HasHighlights { get; }

        internal void Apply(CharacterFaceExpression authored, Weights weights)
        {
            bool tears = TearsVisible(authored.TearMode) || ((TearMode)authored.TearMode == TearMode.None && authored.Tears);
            float highlights = weights.HideHighlights > 0 || authored.EyeHighlights ? 1f - weights.HideHighlights : 0f;
            _basis = new Strengths(weights.Blush > 0 ? weights.Blush : authored.Blush, weights.BlushLines > 0 ? weights.BlushLines : authored.BlushLines, weights.Tears > 0 ? weights.Tears : tears ? 1f : 0f, highlights, highlights);
            ApplyStrengths(_basis);
        }

        internal Vector2 Range(FaceAdjustment field)
        {
            return field switch
            {
                FaceAdjustment.Tears => HasTears ? new Vector2(-_basis.Tears, 1 - _basis.Tears) : default,
                FaceAdjustment.HighlightLeft => _hasLeftHighlight ? new Vector2(-_basis.Left, 1 - _basis.Left) : default,
                FaceAdjustment.HighlightRight => _hasRightHighlight ? new Vector2(-_basis.Right, 1 - _basis.Right) : default,
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };
        }

        internal void Adjust(float tears, float left, float right)
        {
            ApplyStrengths(_basis with
            {
                Tears = Math.Clamp(_basis.Tears + tears, 0, 1),
                Left = Math.Clamp(_basis.Left + left, 0, 1),
                Right = Math.Clamp(_basis.Right + right, 0, 1)
            });
        }

        private void ApplyStrengths(Strengths strengths)
        {
            if (_applied == strengths && _revision == EncounterSimpleBody.Revision)
                return;

            var count = 0;
            bool refresh = _revision != EncounterSimpleBody.Revision;

            foreach (ref MotionOverlay overlay in _overlays.AsSpan())
            {
                if (refresh && GodotObject.IsInstanceValid(overlay.Target.Mesh))
                    overlay.Simple = EncounterSimpleBody.SimpleMaterial(overlay.Target.Mesh, overlay.Surface)?.GetInstanceId() ?? 0;

                float strength = strengths[overlay];

                if (!refresh && _applied is { } applied && applied[overlay] == strength)
                    continue;

                float opacity = overlay.NativeOpacity * strength;

                _updates[count++] = new NativeRendering.MaterialUpdate(overlay.Target.Instance, opacity > 0)
                {
                    Material = overlay.Material,
                    Secondary = overlay.Simple,
                    Write = overlay.Write,
                    Color = overlay.Tint with
                    {
                        W = opacity
                    }
                };
            }

            Submit(_updates.AsSpan(0, count));
            _revision = EncounterSimpleBody.Revision;
            _applied = strengths;
        }

        internal readonly record struct Weights(float Blush, float BlushLines, float Tears, float HideHighlights);

        private readonly record struct Strengths(float Blush, float Lines, float Tears, float Left, float Right)
        {
            internal float this[in MotionOverlay overlay] => overlay.Target.Effect switch
            {
                Effect.Blush => Blush,
                Effect.BlushLines => Lines,
                Effect.Tears => Tears,
                Effect.Highlights => overlay.Left ? Left : Right,
                _ => throw new ArgumentOutOfRangeException(nameof(overlay))
            };
        }

        private record struct MotionOverlay(Overlay Target, int Surface)
        {
            internal bool Left { get; init; }
            internal ulong Material { get; init; }
            internal ulong Simple { get; set; }
            internal float NativeOpacity { get; init; }
            internal NativeRendering.MaterialWrite Write { get; init; }
            internal Vector4 Tint { get; init; }
        }
    }
}