using Godot;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal static class CharacterStencil
{
    private const int WritePriority = -2;
    private const int ReadPriority = -1;
    private const string SpatialDeclaration = "shader_type spatial;";
    private const string SourcePathMetadata = "stencil_source_path";
    private static readonly Dictionary<(Shader Shader, XxStencilOperation Operation, int Reference), Shader> Shaders = [];

    internal static void Apply(Material material, XxMeshStencil stencil, bool outline = false)
    {
        var operation = stencil.Operation(outline);
        if (operation == XxStencilOperation.None)
            return;

        // The mask must exist before Godot draws the transparent pass that reads it.
        bool read = operation == XxStencilOperation.Read;
        material.RenderPriority = read ? ReadPriority : WritePriority;

        if (material is ShaderMaterial custom)
        {
            custom.Shader = ShaderVariant(custom.Shader, operation, stencil.Reference);
        }
        else if (material is BaseMaterial3D standard)
        {
            standard.StencilMode = BaseMaterial3D.StencilModeEnum.Custom;
            standard.StencilFlags = (int)(read ? BaseMaterial3D.StencilFlagsEnum.Read : BaseMaterial3D.StencilFlagsEnum.Write);
            standard.StencilCompare = read ? BaseMaterial3D.StencilCompareEnum.NotEqual : BaseMaterial3D.StencilCompareEnum.Always;
            standard.StencilReference = stencil.Reference;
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

    private static Shader ShaderVariant(Shader shader, XxStencilOperation operation, int reference)
    {
        var key = (shader, operation, reference);
        lock (Shaders)
        {
            if (Shaders.TryGetValue(key, out var cached))
                return cached;

            string stencilMode = operation == XxStencilOperation.Read ? "read, compare_not_equal" : "write, compare_always";
            string define = operation == XxStencilOperation.Read ? "\n#define CHARACTER_STENCIL_READ" : "";
            string header = FormattableString.Invariant($"{SpatialDeclaration}\nstencil_mode {stencilMode}, {reference};{define}");
            var variant = new Shader { Code = shader.Code.Replace(SpatialDeclaration, header, StringComparison.Ordinal) };
            variant.SetMeta(SourcePathMetadata, shader.ResourcePath);
            Shaders.Add(key, variant);

            return variant;
        }
    }
}
