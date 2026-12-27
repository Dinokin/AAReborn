using AAReborn.Settings;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Materials;

internal sealed partial class CharacterDisplaySettings : Node
{
    internal const string GenitalAccessoryMetadata = "genital_accessory";

    public override void _Ready()
    {
        if (GameSettings.Instance is { } settings)
        {
            settings.ValueChanged += ApplySettings;
            ApplySettings("system", "");
        }
    }

    public override void _ExitTree()
    {
        if (GameSettings.Instance is { } settings)
            settings.ValueChanged -= ApplySettings;
    }

    private void ApplySettings(string group, string settingKey)
    {
        if (GameSettings.IsShadowSetting(group, settingKey))
        {
            var model = (Node3D)GetParent();
            CharacterLighting.ForModel(model)?.Refresh();
            model.GetNodeOrNull<CharacterShadows>("CharacterShadows")?.RefreshSettings();

            return;
        }

        if (group == "system")
            RefreshMeshes(GetParent(), settingKey);
    }

    internal static void RefreshMeshes(Node root, string settingKey = "")
    {
        if (GameSettings.Instance is not { } settings)
            return;

        bool updateOutlines = settingKey is "" or "show_outlines";
        bool updateBodyDetail = settingKey is "" or "show_body_detail";

        if (!updateOutlines && !updateBodyDetail)
            return;

        bool outlines = updateOutlines && settings.GetValue("system", "show_outlines").AsBool();
        bool showGenitalAccessory = updateBodyDetail && settings.GetValue("system", "show_body_detail").AsBool();

        foreach (MeshInstance3D mesh in CharacterModel.Meshes(root))
        {
            if (updateBodyDetail && mesh.GetMeta(GenitalAccessoryMetadata, false).AsBool())
                mesh.Visible = CharacterModel.GenitalAccessoryVisible(mesh, showGenitalAccessory);

            if (!updateOutlines)
                continue;

            for (int surface = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
            {
                Material? material = EncounterSimpleBody.OrdinaryMaterial(mesh, surface);

                if (material is null || OrderedCharacterMesh.Outline(material) is not { } pass || CharacterMaterialPasses.SourceShaderPath(pass.Shader) is not ("res://game/shaders/characters/character_outline.gdshader" or "res://game/shaders/characters/character_torso_outline.gdshader"))
                    continue;

                if (pass.GetShaderParameter(CharacterModel.Uniforms.OutlineEnabled).AsBool() == outlines)
                    continue;

                pass.SetShaderParameter(CharacterModel.Uniforms.OutlineEnabled, outlines);
                OrderedCharacterMesh.InvalidatePasses(material);
            }
        }
    }
}