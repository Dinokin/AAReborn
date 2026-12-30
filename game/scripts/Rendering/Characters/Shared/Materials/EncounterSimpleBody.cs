using Godot;

namespace AAReborn.Rendering.Characters.Shared.Materials;

internal static class EncounterSimpleBody
{
    private const string ShaderPath = "res://game/shaders/characters/encounter_simple_body.gdshader";
    private const string MeshOverrideMetadata = "ordinary_mesh_material";
    private const string SurfaceOverrideMetadata = "ordinary_surface_material";

    internal static int Revision { get; private set; }

    internal static void Apply(Node model, Color? color)
    {
        Revision++;

        if (color is not { } tint)
        {
            foreach (MeshInstance3D mesh in CharacterModel.Meshes(model))
                Restore(mesh);

            return;
        }

        Shader shader = GD.Load<Shader>(ShaderPath);

        foreach (MeshInstance3D mesh in CharacterModel.Meshes(model))
        {
            if (mesh.MaterialOverride is { } meshOverride)
            {
                mesh.SetMeta(MeshOverrideMetadata, meshOverride);
                mesh.MaterialOverride = null;
            }

            for (int surface = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
            {
                ShaderMaterial? simple = SimpleMaterial(mesh, surface);

                if (simple is null)
                {
                    simple = new ShaderMaterial
                    {
                        Shader = shader,
                        RenderPriority = CharacterMaterialPasses.SimpleBodyPriority
                    };

                    if (mesh.GetSurfaceOverrideMaterial(surface) is { } surfaceOverride)
                        simple.SetMeta(SurfaceOverrideMetadata, surfaceOverride);

                    mesh.SetSurfaceOverrideMaterial(surface, simple);
                    SetCoverage(simple, OrdinaryMaterial(mesh, surface));
                }

                simple.SetShaderParameter("simple_color", new Vector4(tint.R, tint.G, tint.B, tint.A));
            }
        }
    }

    private static void Restore(MeshInstance3D mesh)
    {
        for (int surface = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
        {
            if (SimpleMaterial(mesh, surface) is { } simple)
                mesh.SetSurfaceOverrideMaterial(surface, SavedMaterial(simple, SurfaceOverrideMetadata));
        }

        if (mesh.HasMeta(MeshOverrideMetadata))
        {
            mesh.MaterialOverride ??= SavedMaterial(mesh, MeshOverrideMetadata);
            mesh.RemoveMeta(MeshOverrideMetadata);
        }
    }

    internal static Material? OrdinaryMaterial(MeshInstance3D mesh, int surface) => Materials(mesh, surface).Ordinary;

    internal static SurfaceMaterials Materials(MeshInstance3D mesh, int surface)
    {
        ShaderMaterial? simple = SimpleMaterial(mesh, surface);
        Material? ordinary = simple is null ? mesh.GetActiveMaterial(surface) : SavedMaterial(mesh, MeshOverrideMetadata) ?? SavedMaterial(simple, SurfaceOverrideMetadata) ?? mesh.Mesh.SurfaceGetMaterial(surface);

        return new SurfaceMaterials(ordinary, simple);
    }

    internal static void SetOrdinaryMaterial(MeshInstance3D mesh, int surface, Material material)
    {
        if (SimpleMaterial(mesh, surface) is { } simple)
        {
            simple.SetMeta(SurfaceOverrideMetadata, material);
            SetCoverage(simple, OrdinaryMaterial(mesh, surface));
        }
        else
        {
            mesh.SetSurfaceOverrideMaterial(surface, material);
        }
    }

    internal static ShaderMaterial? SimpleMaterial(MeshInstance3D mesh, int surface) => mesh.GetSurfaceOverrideMaterial(surface) is ShaderMaterial { Shader.ResourcePath: ShaderPath } simple ? simple : null;

    private static Material? SavedMaterial(GodotObject owner, string key) => owner.HasMeta(key) ? owner.GetMeta(key).As<Material>() : null;

    private static void SetCoverage(ShaderMaterial simple, Material? ordinary)
    {
        BaseMaterial3D.CullModeEnum cullMode;
        Texture2D? mask = null;
        var alphaCutoff = 0f;
        var opacity = 1f;
        var sharpMask = false;

        switch (ordinary)
        {
            case BaseMaterial3D standard:
                cullMode = standard.CullMode;

                if (standard.Transparency == BaseMaterial3D.TransparencyEnum.Disabled)
                    break;

                mask = standard.AlbedoTexture;
                alphaCutoff = standard.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor ? standard.AlphaScissorThreshold : 0f;
                opacity = standard.AlbedoColor.A;
                sharpMask = standard.TextureFilter == BaseMaterial3D.TextureFilterEnum.Linear;

                break;
            case ShaderMaterial { Shader: { } shader } material:
                cullMode = material.GetShaderParameter("two_sided").AsBool() ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front;

                switch (CharacterMaterialPasses.SourceShaderPath(shader))
                {
                    case CharacterLighting.ToonAdditiveShader:
                    case CharacterLighting.ToonTransparentShader:
                    case CharacterLighting.ToonTransparentNoDepthShader:
                        opacity = material.GetShaderParameter("opacity").AsSingle();
                        sharpMask = material.GetShaderParameter("use_sharp_decal").AsBool();
                        mask = material.GetShaderParameter(sharpMask ? "sharp_decal" : "decal").As<Texture2D>();
                        alphaCutoff = material.GetShaderParameter("alpha_cutoff").AsSingle() * opacity;

                        break;
                    case CharacterLighting.ToonShader:
                    case CharacterModel.OrderedUnlitShader:
                    case CharacterModel.OrderedUnlitNoDepthShader:
                    case CharacterModel.OrderedUnlitAdditiveShader:
                        alphaCutoff = material.GetShaderParameter("alpha_cutoff").AsSingle();
                        sharpMask = material.GetShaderParameter("use_sharp_decal").AsBool();
                        bool unlitAlpha = material.GetShaderParameter("alpha_blend").AsBool();

                        if (unlitAlpha)
                            opacity = material.GetShaderParameter("tint").AsVector4().W;

                        if (alphaCutoff > 0f || unlitAlpha)
                            mask = material.GetShaderParameter(sharpMask ? "sharp_decal" : "decal").As<Texture2D>();

                        break;
                    case "res://game/shaders/characters/character_face_overlay.gdshader":
                    case "res://game/shaders/characters/character_face_tears.gdshader":
                        mask = material.GetShaderParameter("decal").As<Texture2D>();
                        alphaCutoff = material.GetShaderParameter("alpha_cutoff").AsSingle();
                        opacity = material.GetShaderParameter("opacity").AsSingle();
                        sharpMask = true;

                        break;
                    case "res://game/shaders/characters/character_reflection.gdshader":
                    case "res://game/shaders/characters/character_reflection_multiply.gdshader":
                        mask = material.GetShaderParameter("reflection_mask").As<Texture2D>();
                        opacity = material.GetShaderParameter("opacity").AsSingle();
                        alphaCutoff = material.GetShaderParameter("alpha_cutoff").AsSingle() * opacity;
                        sharpMask = true;

                        break;
                    case "res://game/shaders/characters/encounter_prop_additive.gdshader":
                        mask = material.GetShaderParameter("decal").As<Texture2D>();
                        alphaCutoff = material.GetShaderParameter("alpha_cutoff").AsSingle();
                        opacity = material.GetShaderParameter("diffuse_alpha").AsSingle();

                        break;
                    case "res://game/shaders/characters/character_body_hair.gdshader":
                        sharpMask = material.GetShaderParameter("use_sharp_hair_mask").AsBool();
                        mask = material.GetShaderParameter(sharpMask ? "sharp_hair_mask" : "hair_mask").As<Texture2D>();
                        opacity = material.GetShaderParameter("card_tint").AsVector4().W;

                        break;
                    default:
                        cullMode = BaseMaterial3D.CullModeEnum.Disabled;

                        break;
                }

                break;
            default:
                cullMode = BaseMaterial3D.CullModeEnum.Back;

                break;
        }

        simple.SetShaderParameter("cull_mode", (int)cullMode);
        simple.SetShaderParameter("alpha_cutoff", alphaCutoff);
        simple.SetShaderParameter("material_alpha", opacity);
        simple.SetShaderParameter("use_sharp_decal", sharpMask);
        Variant maskTexture = mask is null ? default : Variant.From(mask);
        simple.SetShaderParameter("decal", sharpMask ? default : maskTexture);
        simple.SetShaderParameter("sharp_decal", sharpMask ? maskTexture : default);
    }

    internal readonly record struct SurfaceMaterials(Material? Ordinary, ShaderMaterial? Simple);
}