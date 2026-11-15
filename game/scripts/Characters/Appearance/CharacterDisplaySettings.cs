using Godot;

internal sealed partial class CharacterDisplaySettings : Node
{
    internal const string BodyDetailMetadata = "body_detail";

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

    private void ApplySettings(string group, string key)
    {
        if (group != "system")
        {
            return;
        }

        var settings = GameSettings.Instance;
        bool outlines = settings.GetValue("system", "show_outlines").AsBool();
        bool bodyDetail = settings.GetValue("system", "show_body_detail").AsBool();
        foreach (var mesh in GetParent().GetChildren().OfType<MeshInstance3D>())
        {
            if (mesh.GetMeta(BodyDetailMetadata, false).AsBool())
            {
                mesh.Visible = CharacterMeshVisibility.Visible(mesh, bodyDetail);
            }

            for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
            {
                if (mesh.GetActiveMaterial(surface)?.NextPass is ShaderMaterial pass &&
                    pass.Shader.ResourcePath is "res://game/shaders/character_outline.gdshader" or "res://game/shaders/character_torso_outline.gdshader")
                {
                    pass.SetShaderParameter("outline_enabled", outlines);
                }
            }
        }

        if (key == "show_shadows")
        {
            var model = (Node3D)GetParent();
            CharacterLighting.ForModel(model)?.Refresh();
            model.GetNodeOrNull<CharacterShadows>("CharacterShadows")?.RefreshSettings();
        }
    }
}
