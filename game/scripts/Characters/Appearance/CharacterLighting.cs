using Godot;

// Reusable native lighting inputs for the shared high-quality material. Views
// that do not supply a binding retain the shader's existing defaults.
internal sealed partial class CharacterLighting : Node
{
    private const string ShaderPath = "res://game/shaders/character_toon.gdshader";
    private CharacterLightingBinding _binding = null!;
    private readonly List<ShaderMaterial> _materials = [];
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
        foreach (var mesh in Meshes(GetParent()))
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
        var directions = new Vector3[3];
        var diffuse = new Vector3[3];
        var specular = new Vector3[3];
        var flags = new Vector3[3];
        var ambient = Vector3.Zero;
        int count = 0;
        foreach (int index in actor.OrdinaryLights)
        {
            var light = actor.Profile.Lights[index];
            if (light.D3DType != 3 || light.Attachment.Length != 0)
            {
                throw new NotSupportedException("The native profile requires an unsupported attached or positional light.");
            }

            directions[count] = actor.Direction(index);
            diffuse[count] = Rgb(light.Diffuse);
            specular[count] = Rgb(light.Specular);
            ambient += Rgb(light.Ambient);
            // 50AF70/50BAF0 identify camera lights by their three-byte prefix.
            flags[count] = new((light.Flags & 0x20) != 0 ? 1 : 0,
                (light.Flags & 0x40) != 0 ? 1 : 0, light.Name.StartsWith("cam", StringComparison.Ordinal) ? 1 : 0);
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
        material.SetShaderParameter("native_shadow_enabled", binding.ShadowSource.ShadowDirection.LengthSquared() > 0.5f &&
            (GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true));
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
