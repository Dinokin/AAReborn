using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Materials;

// Reusable native lighting inputs for the shared high-quality material. Views
// that do not supply a binding retain the shader's existing defaults.
internal sealed partial class CharacterLighting : Node
{
    internal const string ToonShader = "res://game/shaders/characters/character_toon.gdshader";
    internal const string ToonAdditiveShader = "res://game/shaders/characters/character_toon_additive.gdshader";
    internal const string ToonTransparentShader = "res://game/shaders/characters/character_toon_transparent.gdshader";
    internal const string ToonTransparentNoDepthShader = "res://game/shaders/characters/character_toon_transparent_no_depth.gdshader";
    private const uint DirectionalD3DType = 3;
    private const int ToonRampLightFlagMask = 0x20;
    private const int ShadowSuppressionLightFlagMask = 0x40;
    private const float MinimumShadowDirectionSquared = 0.5f;
    private static readonly StringName NativeLighting = "native_lighting";
    private static readonly StringName NativeLightCount = "native_light_count";
    private static readonly StringName NativeLightDirections = "native_light_directions";
    private static readonly StringName NativeLightDiffuse = "native_light_diffuse";
    private static readonly StringName NativeLightSpecular = "native_light_specular";
    private static readonly StringName NativeLightAmbient = "native_light_ambient";
    private static readonly StringName NativeShadowDirection = "native_shadow_direction";
    private static readonly StringName NativeShadowEnabled = "native_shadow_enabled";
    private readonly List<ShaderMaterial> _materials = [];
    private readonly HashSet<ShaderMaterial> _visited = [];
    internal CharacterLightingBinding Binding { get; private set; } = null!;

    internal Vector3 ShadowDirection => Binding.ShadowSource.ShadowDirection;

    internal void Configure(CharacterLightingBinding binding)
    {
        if (!IsInsideTree())
        {
            Binding = binding;

            return;
        }

        DisconnectLighting();
        Binding = binding;
        ConnectLighting();
    }

    public override void _Ready()
    {
        ConnectLighting();
    }

    private void ConnectLighting()
    {
        Binding.Actor.Changed += Refresh;

        if (Binding.ShadowSource != Binding.Actor)
            Binding.ShadowSource.ShadowChanged += RefreshShadow;

        Refresh();
    }

    public override void _ExitTree()
    {
        DisconnectLighting();
    }

    private void DisconnectLighting()
    {
        Binding.Actor.Changed -= Refresh;

        if (Binding.ShadowSource != Binding.Actor)
            Binding.ShadowSource.ShadowChanged -= RefreshShadow;
    }

    private void RefreshShadow(CharacterLightingState? pairedActor, CharacterLightingState? pairedProp)
    {
        // Paired actors receive a full refresh as soon as the source orientation is copied.
        if (Binding.Actor == pairedActor || Binding.Actor == pairedProp)
            return;

        CollectMaterials(GetParent());
        _visited.Clear();
        Vector3 direction = ShadowDirection;
        bool enabled = direction.LengthSquared() > MinimumShadowDirectionSquared && GameSettings.ShadowsEnabled;

        foreach (ShaderMaterial material in _materials)
        {
            material.SetShaderParameter(NativeShadowDirection, direction);
            material.SetShaderParameter(NativeShadowEnabled, enabled);
            RefreshToonLighting(material, shadowsEnabled: enabled);
        }

        _materials.Clear();
    }

    internal void Refresh()
    {
        // Shadow receivers duplicate materials after this node becomes ready.
        // Resolve active materials again rather than updating a stale source.
        Refresh(GetParent());
    }

    internal void Refresh(Node root)
    {
        CollectMaterials(root);
        _visited.Clear();
        ApplyTo(CollectionsMarshal.AsSpan(_materials), Binding);
        _materials.Clear();
    }

    internal static CharacterLighting? ForModel(Node model) => model.GetNodeOrNull<CharacterLighting>("CharacterLighting");

    internal static bool UsesCharacterLightingShader(Shader shader)
    {
        string path = CharacterMaterialPasses.SourceShaderPath(shader);

        return IsToonShader(path) || path is "res://game/shaders/characters/encounter_prop.gdshader" or "res://game/shaders/characters/encounter_prop_additive.gdshader" or "res://game/shaders/characters/encounter_prop_transparent.gdshader" or "res://game/shaders/characters/encounter_prop_transparent_no_depth.gdshader";
    }

    internal static bool IsToonShader(string path) => path is ToonShader or ToonAdditiveShader or ToonTransparentShader or ToonTransparentNoDepthShader;

    internal static void ApplyTo(ReadOnlySpan<ShaderMaterial> materials, CharacterLightingBinding binding)
    {
        if (materials.IsEmpty)
            return;

        CharacterLightingState actor = binding.Actor;
        Span<Vector4> directions = stackalloc Vector4[CharacterLightingState.MaximumOrdinaryLights];
        Span<Vector4> diffuse = stackalloc Vector4[CharacterLightingState.MaximumOrdinaryLights];
        Span<Vector4> specular = stackalloc Vector4[CharacterLightingState.MaximumOrdinaryLights];
        directions.Clear();
        diffuse.Clear();
        specular.Clear();
        Vector3 ambient = Vector3.Zero;
        var shaderLightCount = 0;

        foreach (int profileLightIndex in actor.OrdinaryLights)
        {
            XlLight light = actor.Profile.Lights[profileLightIndex];

            if (light.D3DType != DirectionalD3DType || light.Attachment.Length != 0)
                throw new NotSupportedException("The native profile requires an unsupported attached or positional light.");

            // 50AF70/50BAF0 identify camera lights by their three-byte prefix.
            Vector3 direction = actor.Direction(profileLightIndex);
            directions[shaderLightCount] = new Vector4(direction.X, direction.Y, direction.Z, light.Name.StartsWith("cam", StringComparison.Ordinal) ? 1 : 0);
            diffuse[shaderLightCount] = RgbWithFlag(light.Diffuse, light.Flags & ToonRampLightFlagMask);
            specular[shaderLightCount] = RgbWithFlag(light.Specular, light.Flags & ShadowSuppressionLightFlagMask);
            ambient += new Vector3(light.Ambient.X, light.Ambient.Y, light.Ambient.Z);
            shaderLightCount++;
        }

        Vector3 shadowDirection = binding.ShadowSource.ShadowDirection;
        bool shadowsEnabled = shadowDirection.LengthSquared() > MinimumShadowDirectionSquared && GameSettings.ShadowsEnabled;
        using Variant lightDirections = directions;
        using Variant lightDiffuse = diffuse;
        using Variant lightSpecular = specular;
        Vector3 combinedAmbient = actor.GlobalAmbient + ambient;

        foreach (ShaderMaterial material in materials)
        {
            material.SetShaderParameter(NativeLighting, true);
            material.SetShaderParameter(NativeLightCount, shaderLightCount);
            material.SetShaderParameter(NativeLightDirections, lightDirections);
            material.SetShaderParameter(NativeLightDiffuse, lightDiffuse);
            material.SetShaderParameter(NativeLightSpecular, lightSpecular);
            material.SetShaderParameter(NativeLightAmbient, combinedAmbient);
            material.SetShaderParameter(NativeShadowDirection, shadowDirection);
            material.SetShaderParameter(NativeShadowEnabled, shadowsEnabled);
            RefreshToonLighting(material, true, shadowsEnabled);
        }
    }

    internal static void RefreshToonLighting(ShaderMaterial material, bool? lighting = null, bool? shadowsEnabled = null)
    {
        if (!IsToonShader(CharacterMaterialPasses.SourceShaderPath(material.Shader)) || !(lighting ?? material.GetShaderParameter(NativeLighting).AsBool()))
            return;

        bool shadowPass = (shadowsEnabled ?? material.GetShaderParameter(NativeShadowEnabled).AsBool()) && material.GetShaderParameter(CharacterModel.Uniforms.NativeShadowReceiver).AsBool();

        // A filtered contact receiver replaces Godot's light attenuation with its own shadow map.
        bool direct = !shadowPass || (material.GetShaderParameter(CharacterModel.Uniforms.ReceiveFilteredShadow).AsBool() ? material.GetShaderParameter(CharacterModel.Uniforms.UseCharacterContactShadow).AsBool() : material.GetShaderParameter(CharacterModel.Uniforms.HasCardShadow).AsBool());
        CharacterMaterialPasses.SetDirectToonLighting(material, direct, shadowPass);
    }

    private static Vector4 RgbWithFlag(System.Numerics.Vector4 color, int flag) => new(color.X, color.Y, color.Z, flag != 0 ? 1 : 0);

    private void CollectMaterials(Node node)
    {
        if (node is MeshInstance3D mesh)
        {
            for (int surface = 0, count = mesh.Mesh.GetSurfaceCount(); surface < count; surface++)
            {
                if (EncounterSimpleBody.OrdinaryMaterial(mesh, surface) is ShaderMaterial material && _visited.Add(material) && UsesCharacterLightingShader(material.Shader))
                    _materials.Add(material);
            }

            // Ordered surfaces own the color materials. Their children are split draws, outlines and depth casters.
            if (mesh is OrderedCharacterMesh)
                return;
        }

        for (int child = 0, count = node.GetChildCount(); child < count; child++)
            CollectMaterials(node.GetChild(child));
    }
}