using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal static class EncounterPropMaterial
{
    private const int AdditiveBlend = 1;
    private const int TransparentBlend = 3;
    private const int BlendShift = 2;
    private const int BlendMask = 7;
    private const int NoDepthFlag = 0x80;
    private const float MinimumSpecularPower = 0.001f;
    private const float MaximumAlphaByte = 255f;

    internal static Material Create(XxFrame frame, XxSurface surface, XxMaterial native, Texture2D? texture, CharacterLightingBinding? lighting, Texture2D? secondary = null)
    {
        ShaderMaterial material = Create(surface, native, texture, secondary);
        bool receiveShadow = frame.ShadowReceiver && surface.ShadowReceiver && GameSettings.Instance.GetValue("system", "show_shadows").AsBool();
        material.SetShaderParameter("receive_native_shadow", receiveShadow);

        if (lighting is not null)
            CharacterLighting.ApplyTo([material], lighting);

        return material;
    }

    internal static ShaderMaterial Create(XxSurface surface, XxMaterial native, Texture2D? texture, Texture2D? secondary)
    {
        int blend = (surface.Flags >> BlendShift) & BlendMask;

        string suffix = blend switch
        {
            AdditiveBlend => "_additive",
            TransparentBlend => (surface.Flags & NoDepthFlag) == 0 ? "_transparent" : "_transparent_no_depth",
            _ => native.Color.A != 1 || (surface.Flags & NoDepthFlag) != 0 ? "_transparent_no_depth" : ""
        };

        var shaderPath = $"res://game/shaders/characters/encounter_prop{suffix}.gdshader";

        var material = new ShaderMaterial
        {
            ResourceName = native.Name,
            Shader = GD.Load<Shader>(shaderPath)
        };

        if (texture is not null)
            material.SetShaderParameter("decal", texture);

        if (secondary is not null && native.SecondaryLayer is { } layer)
        {
            material.SetShaderParameter("secondary_decal", secondary);
            material.SetShaderParameter("secondary_blend", (int)layer.Blend);
            material.SetShaderParameter("secondary_coordinates", (int)layer.Coordinates);
        }

        Vector3 diffuse = Rgb(native.Color);
        material.SetShaderParameter("diffuse", diffuse);
        material.SetShaderParameter("diffuse_alpha", native.Color.A);
        Vector3 ambient = Rgb(native.Ambient);
        material.SetShaderParameter("ambient", ambient);
        Vector3 emissive = Rgb(native.Emissive);
        material.SetShaderParameter("emissive", emissive);
        Vector3 specular = Rgb(native.Specular);
        material.SetShaderParameter("material_specular", specular);
        float power = MathF.Max(native.Power, MinimumSpecularPower);
        material.SetShaderParameter("material_power", power);
        material.SetShaderParameter("two_sided", surface.TwoSided);
        float alphaCutoff = surface.AlphaCutoff / MaximumAlphaByte;
        material.SetShaderParameter("alpha_cutoff", alphaCutoff);
        Color shadow = surface.ShadowColor;
        var shadowColor = new Vector4(shadow.R, shadow.G, shadow.B, shadow.A);
        material.SetShaderParameter("prop_shadow", shadowColor);
        material.SetShaderParameter("prop_shadow_facing", surface.ShadowFacing);

        return material;
    }

    private static Vector3 Rgb(Color color) => new(color.R, color.G, color.B);
}