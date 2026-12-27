using AAReborn.Rendering.Characters.Shared;
using Godot;
using CharacterLighting = AAReborn.Rendering.Characters.Shared.Materials.CharacterLighting;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    internal const string OrderedUnlitShader = "res://game/shaders/characters/character_ordered_unlit.gdshader";
    internal const string OrderedUnlitNoDepthShader = "res://game/shaders/characters/character_ordered_unlit_no_depth.gdshader";
    internal const string OrderedUnlitAdditiveShader = "res://game/shaders/characters/character_ordered_unlit_additive.gdshader";

    internal static class Shaders
    {
        internal static readonly Shader Opaque = GD.Load<Shader>(OrderedUnlitShader);
        internal static readonly Shader Alpha = GD.Load<Shader>(OrderedUnlitNoDepthShader);
        internal static readonly Shader Additive = GD.Load<Shader>(OrderedUnlitAdditiveShader);
        internal static readonly Shader Toon = GD.Load<Shader>(CharacterLighting.ToonShader);
        internal static readonly Shader Transparent = GD.Load<Shader>(CharacterLighting.ToonTransparentShader);
        internal static readonly Shader TransparentNoDepth = GD.Load<Shader>(CharacterLighting.ToonTransparentNoDepthShader);
        internal static readonly Shader ToonAdditive = GD.Load<Shader>(CharacterLighting.ToonAdditiveShader);
        internal static readonly Shader Outline = GD.Load<Shader>("res://game/shaders/characters/character_outline.gdshader");
        internal static readonly Shader BodyHair = GD.Load<Shader>("res://game/shaders/characters/character_body_hair.gdshader");
        internal static readonly Shader Reflection = GD.Load<Shader>("res://game/shaders/characters/character_reflection.gdshader");
        internal static readonly Shader ReflectionMultiply = GD.Load<Shader>("res://game/shaders/characters/character_reflection_multiply.gdshader");
        internal static readonly Shader FaceTears = GD.Load<Shader>("res://game/shaders/characters/character_face_tears.gdshader");
        internal static readonly Shader FaceOverlay = GD.Load<Shader>("res://game/shaders/characters/character_face_overlay.gdshader");
        internal static readonly Shader Prop = GD.Load<Shader>("res://game/shaders/characters/encounter_prop.gdshader");
        internal static readonly Shader PropAdditive = GD.Load<Shader>("res://game/shaders/characters/encounter_prop_additive.gdshader");
        internal static readonly Shader PropTransparent = GD.Load<Shader>("res://game/shaders/characters/encounter_prop_transparent.gdshader");
        internal static readonly Shader PropTransparentNoDepth = GD.Load<Shader>("res://game/shaders/characters/encounter_prop_transparent_no_depth.gdshader");
        internal static readonly Shader ShadowDepth = GD.Load<Shader>("res://game/shaders/characters/character_shadow_depth.gdshader");
    }

    internal static class Uniforms
    {
        internal static readonly StringName AlphaBlend = "alpha_blend";
        internal static readonly StringName AlphaCutoff = "alpha_cutoff";
        internal static readonly StringName Ambient = "ambient";
        internal static readonly StringName BaseColor = "base_color";
        internal static readonly StringName CameraNormalCoordinates = "camera_normal_coordinates";
        internal static readonly StringName CardTint = "card_tint";
        internal static readonly StringName CasterRegion = "caster_region";
        internal static readonly StringName CharacterShadowDirection = "character_shadow_direction";
        internal static readonly StringName CharacterShadowJitter = "character_shadow_jitter";
        internal static readonly StringName CharacterShadowJoints = "character_shadow_joints";
        internal static readonly StringName CharacterShadowMap = "character_shadow_map";
        internal static readonly StringName CharacterShadowRight = "character_shadow_right";
        internal static readonly StringName CharacterShadowUp = "character_shadow_up";
        internal static readonly StringName Decal = "decal";
        internal static readonly StringName Diffuse = "diffuse";
        internal static readonly StringName EdgeColor = "edge_color";
        internal static readonly StringName EdgeLimits = "edge_limits";
        internal static readonly StringName EdgeRate = "edge_rate";
        internal static readonly StringName Emissive = "emissive";
        internal static readonly StringName FilteredShadowRadius = "filtered_shadow_radius";
        internal static readonly StringName GlossColor = "gloss_color";
        internal static readonly StringName GlossDotMax = "gloss_dot_max";
        internal static readonly StringName GlossMap = "gloss_map";
        internal static readonly StringName GlossMode = "gloss_mode";
        internal static readonly StringName GlossOpacity = "gloss_opacity";
        internal static readonly StringName GlossPower = "gloss_power";
        internal static readonly StringName HairMask = "hair_mask";
        internal static readonly StringName HasCardShadow = "has_card_shadow";
        internal static readonly StringName MultiplyMap = "multiply_map";
        internal static readonly StringName NativeShadowFacing = "native_shadow_facing";
        internal static readonly StringName NativeShadowReceiver = "native_shadow_receiver";
        internal static readonly StringName NativeShadowTint = "native_shadow_tint";
        internal static readonly StringName Opacity = "opacity";
        internal static readonly StringName OutlineEnabled = "outline_enabled";
        internal static readonly StringName PoserOpaqueGloss = "poser_opaque_gloss";
        internal static readonly StringName PoserResponse = "poser_response";
        internal static readonly StringName ReceiveFilteredShadow = "receive_filtered_shadow";
        internal static readonly StringName ReflectionMap = "reflection_map";
        internal static readonly StringName ReflectionMask = "reflection_mask";
        internal static readonly StringName ShadowTint = "shadow_tint";
        internal static readonly StringName SharpDecal = "sharp_decal";
        internal static readonly StringName SharpHairMask = "sharp_hair_mask";
        internal static readonly StringName SkinLighting = "skin_lighting";
        internal static readonly StringName SkipSurface = "skip_surface";
        internal static readonly StringName Tint = "tint";
        internal static readonly StringName ToonRamp = "toon_ramp";
        internal static readonly StringName TwoSided = "two_sided";
        internal static readonly StringName UseCharacterContactShadow = "use_character_contact_shadow";
        internal static readonly StringName UseMultiplyMap = "use_multiply_map";
        internal static readonly StringName UseReflectionMap = "use_reflection_map";
        internal static readonly StringName UseSharpDecal = "use_sharp_decal";
        internal static readonly StringName UseSharpHairMask = "use_sharp_hair_mask";
    }
}