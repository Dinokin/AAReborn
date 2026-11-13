using Godot;

internal static class EncounterPropMaterial
{
    internal static Material Create(
        XxFrame frame,
        XxSurface surface,
        XxMaterial native,
        Texture2D? texture,
        CharacterLightingBinding lighting)
    {
        int blend = surface.Flags >> 2 & 7;
        string suffix = blend == 1 ? "_additive" : blend == 3
            ? (surface.Flags & 0x80) == 0 ? "_transparent" : "_transparent_no_depth"
            : native.Color.A != 1 || (surface.Flags & 0x80) != 0 ? "_transparent_no_depth" : "";
        var material = new ShaderMaterial
        {
            ResourceName = native.Name,
            Shader = GD.Load<Shader>($"res://game/shaders/encounter_prop{suffix}.gdshader"),
        };
        if (texture is not null)
        {
            material.SetShaderParameter("decal", texture);
        }

        material.SetShaderParameter("diffuse", Rgb(native.Color));
        material.SetShaderParameter("diffuse_alpha", native.Color.A);
        material.SetShaderParameter("ambient", Rgb(native.Ambient));
        material.SetShaderParameter("emissive", Rgb(native.Emissive));
        material.SetShaderParameter("material_specular", Rgb(native.Specular));
        material.SetShaderParameter("material_power", MathF.Max(native.Power, 0.001f));
        material.SetShaderParameter("two_sided", surface.TwoSided);
        material.SetShaderParameter("alpha_cutoff", surface.AlphaCutoff / 255f);
        material.SetShaderParameter("receive_native_shadow", frame.ShadowReceiver && surface.ShadowReceiver &&
            GameSettings.Instance.GetValue("system", "show_shadows").AsBool());
        var shadow = surface.ShadowColor;
        material.SetShaderParameter("prop_shadow", new Vector4(
            shadow.R,
            shadow.G,
            shadow.B,
            shadow.A));
        material.SetShaderParameter("prop_shadow_facing", surface.ShadowFacing);
        CharacterLighting.ApplyTo(material, lighting);

        return material;
    }

    private static Vector3 Rgb(Color color)
    {
        return new(color.R, color.G, color.B);
    }
}
