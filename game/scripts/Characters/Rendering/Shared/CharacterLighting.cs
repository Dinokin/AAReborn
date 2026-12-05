using System.Runtime.InteropServices;
using Godot;
using AAReborn.Settings;

namespace AAReborn.Characters.Rendering.Shared;

// Reusable native lighting inputs for the shared high-quality material. Views
// that do not supply a binding retain the shader's existing defaults.
internal sealed partial class CharacterLighting : Node
{
    internal const string ToonShader = "res://game/shaders/character_toon.gdshader";
    internal const string ToonAdditiveShader = "res://game/shaders/character_toon_additive.gdshader";
    internal const string ToonTransparentShader = "res://game/shaders/character_toon_transparent.gdshader";
    internal const string ToonTransparentNoDepthShader = "res://game/shaders/character_toon_transparent_no_depth.gdshader";
    private const uint DirectionalD3DType = 3;
    private const int ToonRampLightFlagMask = 0x20;
    private const int ShadowSuppressionLightFlagMask = 0x40;
    private const float MinimumShadowDirectionSquared = 0.5f;
    private CharacterLightingBinding _binding = null!;
    private readonly List<ShaderMaterial> _materials = [];
    internal CharacterLightingBinding Binding => _binding;
    internal Vector3 ShadowDirection
    {
        get
        {
            return _binding.ShadowSource.ShadowDirection;
        }
    }

    internal void Configure(CharacterLightingBinding binding)
    {
        _binding = binding;
    }

    public override void _Ready()
    {
        _binding.Actor.Changed += Refresh;
        if (_binding.ShadowSource != _binding.Actor)
        {
            _binding.ShadowSource.Changed += Refresh;
        }

        Refresh();
    }

    public override void _ExitTree()
    {
        _binding.Actor.Changed -= Refresh;
        if (_binding.ShadowSource != _binding.Actor)
        {
            _binding.ShadowSource.Changed -= Refresh;
        }
    }

    internal void Refresh()
    {
        // Shadow receivers duplicate materials after this node becomes ready.
        // Resolve active materials again rather than updating a stale source.
        _materials.Clear();
        Node modelRoot = GetParent();
        foreach (var mesh in Meshes(modelRoot))
        {
            for (int surfaceIndex = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surfaceIndex < surfaceCount; surfaceIndex++)
            {
                if (EncounterSimpleBody.OrdinaryMaterial(mesh, surfaceIndex) is ShaderMaterial material &&
                    UsesCharacterLightingShader(material) &&
                    !_materials.Contains(material))
                {
                    _materials.Add(material);
                }
            }
        }

        ApplyTo(CollectionsMarshal.AsSpan(_materials), _binding);
    }

    internal static CharacterLighting? ForModel(Node model)
    {
        return model.GetNodeOrNull<CharacterLighting>("CharacterLighting");
    }

    private static bool UsesCharacterLightingShader(ShaderMaterial material)
    {
        string path = CharacterStencil.SourceShaderPath(material.Shader);

        return IsToonShader(path) || path is
        "res://game/shaders/encounter_prop.gdshader" or "res://game/shaders/encounter_prop_additive.gdshader" or
        "res://game/shaders/encounter_prop_transparent.gdshader" or
        "res://game/shaders/encounter_prop_transparent_no_depth.gdshader";
    }

    internal static bool IsToonShader(string path)
    {
        return path is ToonShader or ToonAdditiveShader or ToonTransparentShader or ToonTransparentNoDepthShader;
    }

    internal static void ApplyTo(ReadOnlySpan<ShaderMaterial> materials, CharacterLightingBinding binding)
    {
        if (materials.IsEmpty)
            return;

        var actor = binding.Actor;
        var directions = new Vector3[CharacterLightingState.MaximumOrdinaryLights];
        var diffuse = new Vector3[CharacterLightingState.MaximumOrdinaryLights];
        var specular = new Vector3[CharacterLightingState.MaximumOrdinaryLights];
        var shaderLightFlags = new Vector3[CharacterLightingState.MaximumOrdinaryLights];
        var ambient = Vector3.Zero;
        int shaderLightCount = 0;
        foreach (int profileLightIndex in actor.OrdinaryLights)
        {
            var light = actor.Profile.Lights[profileLightIndex];
            if (light.D3DType != DirectionalD3DType || light.Attachment.Length != 0)
            {
                throw new NotSupportedException("The native profile requires an unsupported attached or positional light.");
            }

            directions[shaderLightCount] = actor.Direction(profileLightIndex);
            diffuse[shaderLightCount] = Rgb(light.Diffuse);
            specular[shaderLightCount] = Rgb(light.Specular);
            ambient += Rgb(light.Ambient);
            // 50AF70/50BAF0 identify camera lights by their three-byte prefix.
            float toonRampFlag = (light.Flags & ToonRampLightFlagMask) != 0 ? 1 : 0;
            float shadowSuppressionFlag = (light.Flags & ShadowSuppressionLightFlagMask) != 0 ? 1 : 0;
            float cameraFlag = light.Name.StartsWith("cam", StringComparison.Ordinal) ? 1 : 0;
            shaderLightFlags[shaderLightCount] = new(toonRampFlag, shadowSuppressionFlag, cameraFlag);
            shaderLightCount++;
        }
        var shadowDirection = binding.ShadowSource.ShadowDirection;
        bool shadowsEnabled = shadowDirection.LengthSquared() > MinimumShadowDirectionSquared && GameSettings.ShadowsEnabled;
        using Variant lightDirections = directions;
        using Variant lightDiffuse = diffuse;
        using Variant lightSpecular = specular;
        using Variant lightFlags = shaderLightFlags;
        var globalAmbient = actor.GlobalAmbient;
        foreach (var material in materials)
        {
            material.SetShaderParameter("native_lighting", true);
            material.SetShaderParameter("native_light_count", shaderLightCount);
            material.SetShaderParameter("native_light_directions", lightDirections);
            material.SetShaderParameter("native_light_diffuse", lightDiffuse);
            material.SetShaderParameter("native_light_specular", lightSpecular);
            material.SetShaderParameter("native_light_flags", lightFlags);
            material.SetShaderParameter("native_light_ambient", ambient);
            material.SetShaderParameter("native_global_ambient", globalAmbient);
            material.SetShaderParameter("native_shadow_direction", shadowDirection);
            material.SetShaderParameter("native_shadow_enabled", shadowsEnabled);
            RefreshToonLighting(material);
        }
    }

    internal static void RefreshToonLighting(ShaderMaterial material)
    {
        if (!IsToonShader(CharacterStencil.SourceShaderPath(material.Shader)) || !material.GetShaderParameter("native_lighting").AsBool())
            return;

        bool filteredReceiver = material.GetShaderParameter("receive_filtered_shadow").AsBool();
        // A filtered contact receiver replaces Godot's light attenuation with its own shadow map.
        bool usesDirectionalShadows = material.GetShaderParameter("native_shadow_enabled").AsBool() &&
            material.GetShaderParameter("native_shadow_receiver").AsBool() &&
            (filteredReceiver || !material.GetShaderParameter("has_card_shadow").AsBool()) &&
            (!filteredReceiver || !material.GetShaderParameter("use_character_contact_shadow").AsBool());
        CharacterStencil.SetDirectToonLighting(material, !usesDirectionalShadows);
    }

    private static Vector3 Rgb(System.Numerics.Vector4 rgba)
    {
        return new(rgba.X, rgba.Y, rgba.Z);
    }

    private static IEnumerable<MeshInstance3D> Meshes(Node subtreeNode)
    {
        if (subtreeNode is MeshInstance3D mesh)
        {
            yield return mesh;
        }

        foreach (var childNode in subtreeNode.GetChildren())
        {
            foreach (var nested in Meshes(childNode))
            {
                yield return nested;
            }
        }
    }
}
