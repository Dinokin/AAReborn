using Godot;
using AAReborn.Settings;

namespace AAReborn.Characters.Rendering.Shared;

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
        {
            settings.ValueChanged -= ApplySettings;
        }
    }

    internal void RefreshMeshes()
    {
        if (GameSettings.Instance is not null)
            ApplySettings("system", "");
    }

    private void ApplySettings(string group, string settingKey)
    {
        if (group != "system")
        {
            return;
        }

        var settings = GameSettings.Instance;
        if (settingKey == "show_shadows")
        {
            var model = (Node3D)GetParent();
            CharacterLighting.ForModel(model)?.Refresh();
            model.GetNodeOrNull<CharacterShadows>("CharacterShadows")?.RefreshSettings();
            return;
        }
        bool updateOutlines = settingKey is "" or "show_outlines";
        bool updateBodyDetail = settingKey is "" or "show_body_detail";
        if (!updateOutlines && !updateBodyDetail)
            return;

        bool outlines = updateOutlines && settings.GetValue("system", "show_outlines").AsBool();
        bool showGenitalAccessory = updateBodyDetail && settings.GetValue("system", "show_body_detail").AsBool();
        foreach (var mesh in CharacterModel.Meshes(GetParent()))
        {
            if (updateBodyDetail && mesh.GetMeta(GenitalAccessoryMetadata, false).AsBool())
            {
                mesh.Visible = CharacterModel.GenitalAccessoryVisible(mesh, showGenitalAccessory);
            }

            if (!updateOutlines)
                continue;

            for (int surface = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
            {
                if (OrderedCharacterMesh.Outline(EncounterSimpleBody.OrdinaryMaterial(mesh, surface)) is { } pass &&
                    CharacterStencil.SourceShaderPath(pass.Shader) is "res://game/shaders/character_outline.gdshader" or "res://game/shaders/character_torso_outline.gdshader")
                {
                    pass.SetShaderParameter("outline_enabled", outlines);
                }
            }
        }
    }
}
