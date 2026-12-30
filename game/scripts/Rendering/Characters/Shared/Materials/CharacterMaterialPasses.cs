using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Materials;

internal static class CharacterMaterialPasses
{
    internal const int WritePriority = -2;

    private const int ReadPriority = -1;

    // The body replaces the stencil byte, so even camera-sorted readers must finish first.
    internal const int SimpleBodyPriority = (int)Material.RenderPriorityMax;
    private const int CameraPriority = SimpleBodyPriority - 1;
    private const string SpatialDeclaration = "shader_type spatial;";
    internal static readonly StringName CreatorHairGlossMetadata = "creator_hair_gloss";
    private static readonly StringName DirectToonSource = "direct_toon_source";
    private static readonly StringName ShadowFreeToon = "shadow_free_toon";
    private static readonly StringName SourcePathMetadata = "stencil_source_path";
    private static readonly Dictionary<StencilShaderKey, Shader> Shaders = [];
    private static readonly Dictionary<Shader, StencilShaderKey> VariantKeys = [];
    private static readonly Dictionary<DirectToonKey, Shader> DirectToonShaders = [];

    internal static void Apply(Material material, XxMeshStencil stencil)
    {
        XxStencilOperation operation = stencil.Operation(false);

        if (operation != XxStencilOperation.None)
            Apply(material, operation, stencil.Reference, CharacterDrawPass.Early);
    }

    internal static void ApplyCharacterPass(Material material, XxMeshStencil stencil, CharacterDrawPass pass, bool outline = false)
    {
        // AA2Edit 0x401ac1 and AA2Play 0x401b5a enable stencil on the shared character renderer.
        XxStencilOperation operation = stencil.Operation(outline);
        int reference = operation == XxStencilOperation.None ? 0 : stencil.Reference;
        Apply(material, operation, reference, pass);
    }

    internal static ShaderMaterial CreateToonPass(Shader source, XxSurface surface, CharacterDrawPass pass, float? outlineCutoff = null)
    {
        XxStencilOperation operation = surface.Stencil.Operation(outlineCutoff.HasValue);
        int reference = operation == XxStencilOperation.None ? 0 : surface.Stencil.Reference;

        // Bind the final shader directly while the surface settings are still available.
        return new ShaderMaterial
        {
            RenderPriority = Priority(operation, pass),
            Shader = ShaderVariant(new StencilShaderKey(source, operation, reference, pass)
            {
                CullFront = !outlineCutoff.HasValue && !surface.TwoSided,
                SolidOutline = outlineCutoff == 0
            })
        };
    }

    private static int Priority(XxStencilOperation operation, CharacterDrawPass pass)
    {
        return pass switch
        {
            CharacterDrawPass.Early or CharacterDrawPass.OrderedEarly => operation == XxStencilOperation.Read ? ReadPriority : WritePriority,
            CharacterDrawPass.SortByCamera or CharacterDrawPass.SortWithoutDepthTest => CameraPriority,
            _ => throw new ArgumentOutOfRangeException(nameof(pass))
        };
    }

    private static void Apply(Material material, XxStencilOperation operation, int reference, CharacterDrawPass pass)
    {
        material.RenderPriority = Priority(operation, pass);

        if (material is ShaderMaterial custom)
        {
            Shader source = custom.Shader;
            string sourcePath = source.ResourcePath;

            custom.Shader = ShaderVariant(new StencilShaderKey(source, operation, reference, pass)
            {
                CullFront = CharacterLighting.IsToonShader(sourcePath) && !custom.GetShaderParameter(CharacterModel.Uniforms.TwoSided).AsBool(),
                SolidOutline = sourcePath is "res://game/shaders/characters/character_outline.gdshader" or "res://game/shaders/characters/character_torso_outline.gdshader" && custom.GetShaderParameter(CharacterModel.Uniforms.AlphaCutoff).AsSingle() == 0
            });
        }
        else if (material is BaseMaterial3D standard)
        {
            bool read = operation == XxStencilOperation.Read;

            if (pass == CharacterDrawPass.SortWithoutDepthTest)
                standard.NoDepthTest = true;

            standard.StencilMode = BaseMaterial3D.StencilModeEnum.Custom;
            standard.StencilFlags = (int)(read ? BaseMaterial3D.StencilFlagsEnum.Read : BaseMaterial3D.StencilFlagsEnum.Write);
            standard.StencilCompare = read ? BaseMaterial3D.StencilCompareEnum.NotEqual : BaseMaterial3D.StencilCompareEnum.Always;
            standard.StencilReference = reference;

            if (read && standard.Transparency == BaseMaterial3D.TransparencyEnum.Disabled)
            {
                standard.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                standard.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Always;
            }
            else if (read && standard.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor)
            {
                standard.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled;
            }
        }
    }

    internal static string SourceShaderPath(Shader shader)
    {
        string path = shader.ResourcePath;

        if (path.Length == 0 && shader.HasMeta(SourcePathMetadata))
        {
            using Variant source = shader.GetMeta(SourcePathMetadata);

            return source.AsString();
        }

        return path;
    }

    internal static bool HasHardwareToonCulling(Material? material) => material is ShaderMaterial { Shader: { } shader } && HardwareCullKey(shader, shader.HasMeta(DirectToonSource)).HasValue;

    internal static bool NeedsDirectionalLight(Material? material) => material is ShaderMaterial { Shader: { } shader } && !shader.HasMeta(DirectToonSource) && CharacterLighting.UsesCharacterLightingShader(shader);

    internal static void EnableStageLighting(ShaderMaterial material)
    {
        lock (Shaders)
        {
            if (VariantKeys.TryGetValue(material.Shader, out StencilShaderKey key))
                material.Shader = ShaderVariant(key with
                {
                    StageLighting = true
                });
        }
    }

    internal static void UseFragmentToonCulling(Material? material)
    {
        if (material is not ShaderMaterial { Shader: { } shader } custom)
            return;

        bool direct = shader.HasMeta(DirectToonSource);

        if (HardwareCullKey(shader, direct) is not { } key)
            return;

        // An in-place change also keeps any other draws sharing this material safe.
        custom.Shader = ShaderVariant(key with
        {
            CullFront = false
        });

        if (direct)
            SetDirectToonLighting(custom, true, !shader.HasMeta(ShadowFreeToon));
    }

    private static StencilShaderKey? HardwareCullKey(Shader shader, bool direct)
    {
        using Variant original = direct ? shader.GetMeta(DirectToonSource) : default;
        Shader source = direct ? original.As<Shader>() : shader;

        lock (Shaders)
        {
            return VariantKeys.TryGetValue(source, out StencilShaderKey key) && key.CullFront ? key : null;
        }
    }

    internal static void SetDirectToonLighting(ShaderMaterial material, bool direct, bool shadowPass)
    {
        Shader source = material.Shader;
        bool shadowFree = !shadowPass;

        if (source.HasMeta(DirectToonSource))
        {
            if (direct && source.HasMeta(ShadowFreeToon) == shadowFree)
                return;

            using Variant original = source.GetMeta(DirectToonSource);
            source = original.As<Shader>();

            if (!direct)
            {
                material.Shader = source;
                OrderedCharacterMesh.InvalidatePasses(material);

                return;
            }
        }
        else if (!direct)
        {
            return;
        }

        if (DirectToonVariant(material, source, shadowPass) is not { } variant)
            return;

        material.Shader = variant;
        OrderedCharacterMesh.InvalidatePasses(material);
    }

    internal static void PrepareToonShader(ShaderMaterial material, bool directionalShadows)
    {
        Shader source = material.Shader;

        if (!CharacterLighting.IsToonShader(SourceShaderPath(source)))
            return;

        // Contact receivers switch to direct lighting when their shadow map attaches.
        bool shadowPass = directionalShadows && material.GetShaderParameter(CharacterModel.Uniforms.NativeShadowReceiver).AsBool();
        DirectToonVariant(material, source, shadowPass)?.GetRid();
    }

    private static Shader? DirectToonVariant(ShaderMaterial material, Shader source, bool shadowPass)
    {
        lock (Shaders)
        {
            if (VariantKeys.TryGetValue(source, out StencilShaderKey key) && key.StageLighting)
                return null;

            // Secondary layers are fixed at material creation. The shadow pass suppresses multiply layers.
            bool shadowFree = !shadowPass;
            bool singleLayer = !material.GetShaderParameter(CharacterModel.Uniforms.UseReflectionMap).AsBool() && (shadowPass || !material.GetShaderParameter(CharacterModel.Uniforms.UseMultiplyMap).AsBool());

            // Live hair projections can switch between reflection and specular as their reference frame changes.
            CharacterModel.ShaderGlossMode? glossMode = material.HasMeta(CreatorHairGlossMetadata) ? null : (CharacterModel.ShaderGlossMode)material.GetShaderParameter(CharacterModel.Uniforms.GlossMode).AsInt32();
            var directKey = new DirectToonKey(source, shadowFree, singleLayer, glossMode);

            if (!DirectToonShaders.TryGetValue(directKey, out Shader? variant))
            {
                const string directHeader = SpatialDeclaration + "\n#define CHARACTER_DIRECT_TOON_LIGHTING";
                string header = directHeader + (shadowFree ? "\n#define CHARACTER_SHADOW_FREE_TOON" : "") + (singleLayer ? "\n#define CHARACTER_SINGLE_LAYER_TOON" : "");

                if (glossMode is { } fixedGloss)
                    header += $"\n#define TOON_GLOSS_MODE {(int)fixedGloss}";

                variant = new Shader
                {
                    Code = source.Code.Replace(SpatialDeclaration, header, StringComparison.Ordinal)
                };

                variant.SetMeta(SourcePathMetadata, SourceShaderPath(source));
                variant.SetMeta(DirectToonSource, source);

                if (shadowFree)
                    variant.SetMeta(ShadowFreeToon, true);

                DirectToonShaders.Add(directKey, variant);
            }

            return variant;
        }
    }

    private static Shader ShaderVariant(StencilShaderKey key)
    {
        // Camera sorting changes draw priority, but uses the same shader as an ordered early draw.
        if (key.Pass == CharacterDrawPass.SortByCamera)
            key = key with
            {
                Pass = CharacterDrawPass.OrderedEarly
            };

        lock (Shaders)
        {
            if (Shaders.TryGetValue(key, out Shader? cached))
                return cached;

            string stencilMode = key.Operation == XxStencilOperation.Read ? "read, compare_not_equal" : "write, compare_always";
            string stencilRead = key.Operation == XxStencilOperation.Read ? "\n#define CHARACTER_STENCIL_READ" : "";
            string orderedDraw = key.Pass == CharacterDrawPass.Early ? "" : "\n#define CHARACTER_ORDERED_DRAW";
            string depthTest = key.Pass == CharacterDrawPass.SortWithoutDepthTest ? "\nrender_mode depth_test_disabled;" : "";
            string cull = key.CullFront ? "\n#define CHARACTER_CULL_FRONT" : "";
            string lighting = key.StageLighting ? "\n#define CHARACTER_STAGE_LIGHTING" : "";
            string outline = key.SolidOutline ? "\n#define CHARACTER_SOLID_OUTLINE" : "";
            string header = FormattableString.Invariant($"{SpatialDeclaration}\nstencil_mode {stencilMode}, {key.Reference};{stencilRead}{orderedDraw}{depthTest}{cull}{lighting}{outline}");

            var variant = new Shader
            {
                Code = key.Shader.Code.Replace(SpatialDeclaration, header, StringComparison.Ordinal)
            };

            variant.SetMeta(SourcePathMetadata, key.Shader.ResourcePath);
            Shaders.Add(key, variant);
            VariantKeys.Add(variant, key);

            return variant;
        }
    }

    private readonly record struct DirectToonKey(Shader Source, bool ShadowFree, bool SingleLayer, CharacterModel.ShaderGlossMode? GlossMode);

    private readonly record struct StencilShaderKey(Shader Shader, XxStencilOperation Operation, int Reference, CharacterDrawPass Pass)
    {
        internal bool CullFront { get; init; }
        internal bool SolidOutline { get; init; }
        internal bool StageLighting { get; init; }
    }
}