using Godot;

// Reusable native lighting inputs for the shared high-quality material. Views
// that do not supply a binding retain the shader's existing defaults.
internal sealed partial class CharacterLighting : Node
{
    private const string ShaderPath = "res://game/shaders/character_toon.gdshader";
    private const uint DirectionalD3DType = 3;
    private const int FirstShaderFlagMask = 0x20;
    private const int SecondShaderFlagMask = 0x40;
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

    internal void Refresh()
    {
        Apply();
    }

    public override void _Ready()
    {
        _binding.Actor.Changed += Apply;
        if (_binding.ShadowSource != _binding.Actor)
        {
            _binding.ShadowSource.Changed += Apply;
        }

        Apply();
    }

    public override void _ExitTree()
    {
        _binding.Actor.Changed -= Apply;
        if (_binding.ShadowSource != _binding.Actor)
        {
            _binding.ShadowSource.Changed -= Apply;
        }
    }

    private void Apply()
    {
        // Shadow receivers duplicate materials after this node becomes ready.
        // Resolve active materials again rather than updating a stale source.
        _materials.Clear();
        global::Godot.Node computedNode5 = GetParent();
        foreach (var mesh in Meshes(computedNode5))
        {
            for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
            {
                if (mesh.GetActiveMaterial(i) is ShaderMaterial material &&
                    IsNativeMaterial(material) &&
                    !_materials.Contains(material))
                {
                    _materials.Add(material);
                }
            }
        }

        foreach (var material in _materials)
        {
            ApplyTo(material, _binding);
        }
    }

    internal static CharacterLighting? ForModel(Node model)
    {
        return model.GetNodeOrNull<CharacterLighting>("CharacterLighting");
    }

    private static bool IsNativeMaterial(ShaderMaterial material)
    {
        return material.Shader.ResourcePath is ShaderPath or
        "res://game/shaders/encounter_prop.gdshader" or "res://game/shaders/encounter_prop_additive.gdshader" or
        "res://game/shaders/encounter_prop_transparent.gdshader" or
        "res://game/shaders/encounter_prop_transparent_no_depth.gdshader";
    }

    internal static void ApplyTo(ShaderMaterial material, CharacterLightingBinding binding)
    {
        var actor = binding.Actor;
        var directions = new Vector3[CharacterLightingState.MaximumOrdinaryLights];
        var diffuse = new Vector3[CharacterLightingState.MaximumOrdinaryLights];
        var specular = new Vector3[CharacterLightingState.MaximumOrdinaryLights];
        var flags = new Vector3[CharacterLightingState.MaximumOrdinaryLights];
        var ambient = Vector3.Zero;
        int count = 0;
        foreach (int index in actor.OrdinaryLights)
        {
            var light = actor.Profile.Lights[index];
            if (light.D3DType != DirectionalD3DType || light.Attachment.Length != 0)
            {
                throw new NotSupportedException("The native profile requires an unsupported attached or positional light.");
            }

            directions[count] = actor.Direction(index);
            diffuse[count] = Rgb(light.Diffuse);
            specular[count] = Rgb(light.Specular);
            ambient += Rgb(light.Ambient);
            // 50AF70/50BAF0 identify camera lights by their three-byte prefix.
            float firstFlag = (light.Flags & FirstShaderFlagMask) != 0 ? 1 : 0;
            float secondFlag = (light.Flags & SecondShaderFlagMask) != 0 ? 1 : 0;
            float cameraFlag = light.Name.StartsWith("cam", StringComparison.Ordinal) ? 1 : 0;
            flags[count] = new(firstFlag, secondFlag, cameraFlag);
            count++;
        }
        material.SetShaderParameter("native_lighting", true);
        material.SetShaderParameter("native_light_count", count);
        material.SetShaderParameter("native_light_directions", directions);
        material.SetShaderParameter("native_light_diffuse", diffuse);
        material.SetShaderParameter("native_light_specular", specular);
        material.SetShaderParameter("native_light_flags", flags);
        material.SetShaderParameter("native_light_ambient", ambient);
        material.SetShaderParameter("native_global_ambient", actor.GlobalAmbient);
        material.SetShaderParameter("native_shadow_direction", binding.ShadowSource.ShadowDirection);
        global::Godot.ShaderMaterial receiverMaterial = material;
        global::Godot.StringName computedParam = "native_shadow_enabled";
        global::Godot.Variant computedNativeShadowEnabled = binding.ShadowSource.ShadowDirection.LengthSquared() > MinimumShadowDirectionSquared &&
            (GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true);
        receiverMaterial.SetShaderParameter(computedParam, computedNativeShadowEnabled);
    }

    private static Vector3 Rgb(System.Numerics.Vector4 value)
    {
        return new(value.X, value.Y, value.Z);
    }

    private static IEnumerable<MeshInstance3D> Meshes(Node node)
    {
        if (node is MeshInstance3D mesh)
        {
            yield return mesh;
        }

        foreach (var child in node.GetChildren())
        {
            foreach (var nested in Meshes(child))
            {
                yield return nested;
            }
        }
    }
}
