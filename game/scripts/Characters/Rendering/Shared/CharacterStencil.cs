using Godot;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal static class CharacterStencil
{
    private const int WritePriority = -2;
    private const int ReadPriority = -1;
    private const string SpatialDeclaration = "shader_type spatial;";
    private static readonly StringName SourcePathMetadata = "stencil_source_path";
    private static readonly StringName TwoSided = "two_sided";
    private const string DirectToonSource = "direct_toon_source";
    private static readonly Dictionary<StencilShaderKey, Shader> Shaders = [];
    private static readonly Dictionary<Shader, StencilShaderKey> VariantKeys = [];
    private static readonly Dictionary<Shader, Shader> DirectToonShaders = [];
    private static readonly bool UseHardwareToonCulling = OperatingSystem.IsWindows() && RenderingServer.GetCurrentRenderingDriverName() == "vulkan";

    private readonly record struct StencilShaderKey(Shader Shader, XxStencilOperation Operation, int Reference, CharacterDrawPass Pass)
    {
        internal bool CullFront { get; init; }
        internal bool StageLighting { get; init; }
        internal bool SkinDecals { get; init; }
    }

    internal static void Apply(Material material, XxMeshStencil stencil)
    {
        var operation = stencil.Operation(outline: false);
        if (operation != XxStencilOperation.None)
            Apply(material, operation, stencil.Reference, CharacterDrawPass.Early);
    }

    internal static void ApplyCharacterPass(Material material, XxMeshStencil stencil, CharacterDrawPass pass, bool outline = false)
    {
        // AA2Edit 0x401ac1 and AA2Play 0x401b5a enable stencil on the shared character renderer.
        var operation = stencil.Operation(outline);
        int reference = operation == XxStencilOperation.None ? 0 : stencil.Reference;
        Apply(material, operation, reference, pass);
    }

    private static void Apply(Material material, XxStencilOperation operation, int reference, CharacterDrawPass pass)
    {
        bool read = operation == XxStencilOperation.Read;
        material.RenderPriority = pass switch
        {
            CharacterDrawPass.Early or CharacterDrawPass.OrderedEarly => read ? ReadPriority : WritePriority,
            CharacterDrawPass.SortByCamera or CharacterDrawPass.SortWithoutDepthTest => (int)Material.RenderPriorityMax,
            _ => throw new ArgumentOutOfRangeException(nameof(pass))
        };

        if (material is ShaderMaterial custom)
        {
            var source = custom.Shader;
            bool cullFront = UseHardwareToonCulling && CharacterLighting.IsToonShader(source.ResourcePath) && !custom.GetShaderParameter(TwoSided).AsBool();
            custom.Shader = ShaderVariant(new(source, operation, reference, pass) { CullFront = cullFront });
        }
        else if (material is BaseMaterial3D standard)
        {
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
        return shader.ResourcePath.Length == 0 && shader.HasMeta(SourcePathMetadata) ? shader.GetMeta(SourcePathMetadata).AsString() : shader.ResourcePath;
    }

    internal static bool HasHardwareToonCulling(Material? material)
    {
        return UseHardwareToonCulling && material is ShaderMaterial { Shader: { } shader } && HardwareCullKey(shader, shader.HasMeta(DirectToonSource)).HasValue;
    }

    internal static void EnableStageLighting(ShaderMaterial material)
    {
        lock (Shaders)
            if (VariantKeys.TryGetValue(material.Shader, out var key))
                material.Shader = ShaderVariant(key with { StageLighting = true });
    }

    internal static void EnableSkinDecals(ShaderMaterial material)
    {
        lock (Shaders)
            material.Shader = ShaderVariant(VariantKeys[material.Shader] with { SkinDecals = true });
    }

    internal static void SetFaceHairStencil(ShaderMaterial material, XxMeshStencil stencil)
    {
        var shader = material.Shader;
        bool direct = shader.HasMeta(DirectToonSource);
        var variant = direct ? shader.GetMeta(DirectToonSource).As<Shader>() : shader;
        StencilShaderKey key;
        lock (Shaders)
            key = VariantKeys[variant];

        var operation = stencil.Operation(outline: false);
        material.Shader = ShaderVariant(key with { Operation = operation, Reference = operation == XxStencilOperation.None ? 0 : stencil.Reference });
        if (direct)
            SetDirectToonLighting(material, true);
    }

    internal static void UseFragmentToonCulling(Material? material)
    {
        if (material is not ShaderMaterial { Shader: { } shader } custom)
            return;

        bool direct = shader.HasMeta(DirectToonSource);
        if (HardwareCullKey(shader, direct) is not { } key)
            return;

        // An in-place change also keeps any other draws sharing this material safe.
        custom.Shader = ShaderVariant(key with { CullFront = false });
        SetDirectToonLighting(custom, direct);
    }

    private static StencilShaderKey? HardwareCullKey(Shader shader, bool direct)
    {
        var source = direct ? shader.GetMeta(DirectToonSource).As<Shader>() : shader;
        lock (Shaders)
            return VariantKeys.TryGetValue(source, out var key) && key.CullFront ? key : null;
    }

    internal static void SetDirectToonLighting(ShaderMaterial material, bool direct)
    {
        var source = material.Shader;
        if (source.HasMeta(DirectToonSource))
        {
            if (!direct)
                material.Shader = source.GetMeta(DirectToonSource).As<Shader>();

            return;
        }
        if (!direct)
            return;

        lock (Shaders)
        {
            if (VariantKeys.TryGetValue(source, out var key) && key.StageLighting)
                return;

            if (!DirectToonShaders.TryGetValue(source, out var variant))
            {
                variant = new Shader
                {
                    Code = source.Code.Replace(SpatialDeclaration, SpatialDeclaration + "\n#define CHARACTER_DIRECT_TOON_LIGHTING", StringComparison.Ordinal)
                };
                variant.SetMeta(SourcePathMetadata, SourceShaderPath(source));
                variant.SetMeta(DirectToonSource, source);
                DirectToonShaders.Add(source, variant);
            }

            material.Shader = variant;
        }
    }

    private static Shader ShaderVariant(StencilShaderKey key)
    {
        lock (Shaders)
        {
            if (Shaders.TryGetValue(key, out var cached))
                return cached;

            string stencilMode = key.Operation == XxStencilOperation.Read ? "read, compare_not_equal" : "write, compare_always";
            string stencilRead = key.Operation == XxStencilOperation.Read ? "\n#define CHARACTER_STENCIL_READ" : "";
            string orderedDraw = key.Pass == CharacterDrawPass.Early ? "" : "\n#define CHARACTER_ORDERED_DRAW";
            string depthTest = key.Pass == CharacterDrawPass.SortWithoutDepthTest ? "\nrender_mode depth_test_disabled;" : "";
            string cull = key.CullFront ? "\n#define CHARACTER_CULL_FRONT" : "";
            string decals = key.SkinDecals ? "\n#define CHARACTER_SKIN_DECALS" : "";
            string lighting = key.StageLighting ? "\n#define CHARACTER_STAGE_LIGHTING" : "";
            string header = FormattableString.Invariant($"{SpatialDeclaration}\nstencil_mode {stencilMode}, {key.Reference};{stencilRead}{orderedDraw}{depthTest}{cull}{decals}{lighting}");
            var variant = new Shader { Code = key.Shader.Code.Replace(SpatialDeclaration, header, StringComparison.Ordinal) };
            variant.SetMeta(SourcePathMetadata, key.Shader.ResourcePath);
            Shaders.Add(key, variant);
            VariantKeys.Add(variant, key);

            return variant;
        }
    }
}
