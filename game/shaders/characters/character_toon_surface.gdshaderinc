uniform vec2 poser_response = vec2(0.2, 0.0);
#ifdef CHARACTER_STAGE_LIGHTING
const float HAIR_GLOSS_GAIN = 1.35;
const float HAIR_GLOSS_RETENTION = 0.85;
varying vec3 poser_retention;
#define POSER_TOON
#include "res://game/shaders/characters/poser_character_lighting.gdshaderinc"
#else
render_mode ambient_light_disabled, specular_disabled, fog_disabled;
#endif
#ifdef CHARACTER_CULL_FRONT
render_mode cull_front;
#else
render_mode cull_disabled;
#endif
#ifdef CHARACTER_DIRECT_TOON_LIGHTING
render_mode unshaded;
// CharacterLighting.RefreshToonLighting selects direct variants only for native lighting.
#define TOON_NATIVE_LIGHTING true
#else
#define TOON_NATIVE_LIGHTING native_lighting
#endif
#ifndef TOON_GLOSS_MODE
#define TOON_GLOSS_MODE gloss_mode
#endif
#ifdef CHARACTER_SHADOW_FREE_TOON
#define TOON_SHADOW_PASS false
#elif defined(CHARACTER_DIRECT_TOON_LIGHTING)
#define TOON_SHADOW_PASS true
#else
#define TOON_SHADOW_PASS (native_shadow_enabled && native_shadow_receiver)
#endif
#if (defined(CHARACTER_STENCIL_READ) || defined(CHARACTER_ORDERED_DRAW)) && !defined(CHARACTER_TOON_ALPHA)
render_mode depth_draw_always;
#endif

#include "res://game/shaders/characters/character_contact_shadow.gdshaderinc"

// Base and ramp stages from the prototype's Unified S1T shader.
uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform sampler2D sharp_decal : hint_default_white, filter_linear, repeat_enable;
uniform sampler2D toon_ramp : hint_default_white, filter_linear, repeat_disable;
// The original specular pass wraps UVs, including the repeated skin atlas on the legs.
uniform sampler2D gloss_map : hint_default_black, filter_linear, repeat_enable;
uniform bool use_sharp_decal = false;
uniform bool skin_lighting = false;
uniform vec3 base_color = vec3(1.0);
uniform vec3 diffuse;
uniform vec3 ambient;
uniform vec3 emissive;
uniform vec3 shadow_tint = vec3(0.11764706);
uniform bool two_sided = false;
uniform float alpha_cutoff = 0.0;
#ifdef CHARACTER_TOON_ALPHA
uniform float opacity = 1.0;
#endif
uniform sampler2D reflection_map : hint_default_black, filter_linear, repeat_enable;
uniform bool use_reflection_map = false;
uniform bool camera_normal_coordinates = false;
uniform sampler2D multiply_map : hint_default_white, filter_linear, repeat_enable;
uniform bool use_multiply_map = false;
#ifndef CHARACTER_SINGLE_LAYER_TOON
varying vec2 reflection_uv;
#endif
varying vec3 reflection_rgb;
uniform int gloss_mode = 0;
uniform bool poser_opaque_gloss = false;
uniform vec3 gloss_color;
uniform mat4 gloss_reference;
uniform vec3 gloss_center;
uniform vec3 gloss_up;
uniform float gloss_power;
uniform float gloss_dot_max;
uniform vec4 native_shadow_tint;
uniform float native_shadow_facing;
uniform bool native_shadow_receiver = false;
uniform bool has_card_shadow = false;
uniform bool receive_filtered_shadow = false;
#include "res://game/shaders/characters/character_lighting.gdshaderinc"

const vec3 KEY = vec3(-0.25479123, 0.64278764, 0.72243029);
const vec3 FILL = vec3(0.0, 0.0, 1.0);
const vec3 SIDE = vec3(-0.916803, 0.0, -0.39933959);
// The native shadow map uses a different direction from the toon ramp's key light.
const vec3 SHADOW = vec3(0.0, 0.34202006, 0.93969256);
const int CHARACTER_TOON_BONE_INFLUENCES = 4;
const int CHARACTER_TOON_GLOSS_SPECULAR = 1;
const int CHARACTER_TOON_GLOSS_REFLECTION = 2;
const float CHARACTER_TOON_AMBIENT_BIAS = 127.0;
const float CHARACTER_TOON_COLOR_CHANNEL_MAXIMUM = 255.0;
const float CHARACTER_TOON_CAMERA_LIGHT_THRESHOLD = 0.5;
const float CHARACTER_TOON_REFLECTION_HALF_RANGE = 0.5;
const float CHARACTER_TOON_DEFAULT_SHADOW_FACING = 0.6;
const float CHARACTER_TOON_POSITIVE_SHADOW_SLOPE = 2.0;
const float CHARACTER_TOON_SHADOW_FACING_CUTOFF = 0.5;
const float CHARACTER_TOON_SHADOW_OPACITY = 50.0;
// Share the ramp coordinates across the spare lanes of two full-precision varyings.
varying vec4 diffuse_and_ramp_x;
varying vec4 gloss_and_ramp_y;
varying vec3 base_rgb;
varying vec3 ramp_rgb;
varying vec3 highlight;
#ifndef CHARACTER_SHADOW_FREE_TOON
varying vec4 shadow_position_and_facing;
#ifdef CHARACTER_DIRECT_TOON_LIGHTING
// Direct receivers always use the filtered map. Unfiltered receivers need light attenuation.
varying vec3 shadow_extension_and_suppression;
#else
// Filtered receivers use xy for the extra filter radii. Other receivers use xyz for the normal and w for the neck weight.
varying vec4 shadow_receiver;
varying float shadow_suppression;
#endif

bool character_receives_shadow() {
	return (!TOON_NATIVE_LIGHTING || TOON_SHADOW_PASS) && (!has_card_shadow || receive_filtered_shadow);
}
#endif

bool character_uses_specular() {
	return TOON_GLOSS_MODE == CHARACTER_TOON_GLOSS_SPECULAR && any(notEqual(gloss_color, vec3(0.0)));
}

void vertex() {
	vec3 model_normal = MODEL_NORMAL_MATRIX * NORMAL;
	vec3 n = normalize(model_normal);
#ifndef CHARACTER_SINGLE_LAYER_TOON
	if (use_reflection_map) {
		vec3 view_normal = mat3(VIEW_MATRIX) * n;
		if (camera_normal_coordinates) {
			reflection_uv = view_normal.xy;
		} else {
			vec4 view_position = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
			reflection_uv = reflect(view_position.xyz / length(view_position), view_normal).xy;
		}
	}
#endif
	vec3 shadow_world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
#ifndef CHARACTER_SHADOW_FREE_TOON
#ifdef CHARACTER_DIRECT_TOON_LIGHTING
	vec2 shadow_extension = vec2(0.0);
	if (use_character_contact_shadow && character_receives_shadow())
		shadow_extension = character_shadow_contour_extension(n);
#else
	shadow_receiver = vec4(n, 0.0);
	if (use_character_contact_shadow && character_receives_shadow()) {
		if (receive_filtered_shadow) {
			shadow_receiver.xy = character_shadow_contour_extension(n);
		} else {
			for (int i = 0; i < CHARACTER_TOON_BONE_INFLUENCES; i++) {
				if (BONE_WEIGHTS[i] > 0.0)
					shadow_receiver.w += character_shadow_neck(BONE_INDICES[i]) * BONE_WEIGHTS[i];
			}
		}
	}
#endif
#endif
	vec3 camera_direction = CAMERA_POSITION_WORLD - shadow_world_position;
	vec3 eye = normalize(camera_direction);
	float shadow_facing;
	vec3 key = KEY;
	float eye_facing = dot(n, eye);
	float clamped_eye_facing = max(eye_facing, 0.0);
	float ramp_y = 1.0 - clamped_eye_facing;
	// Native specular samples the decal UV, leaving the projected hair UV and weight slot free for RGB weights.
	vec3 gloss_projection_or_specular = vec3(0.0);
	bool specular_gloss = character_uses_specular();
#ifndef CHARACTER_SHADOW_FREE_TOON
	float suppression = 0.0;
#endif
	if (TOON_NATIVE_LIGHTING) {
		vec4 contribution = vec4(0.0);
		for (int i = 0; i < native_light_count; i++) {
			vec3 direction = native_light_directions[i].w > CHARACTER_TOON_CAMERA_LIGHT_THRESHOLD ? normalize(INV_VIEW_MATRIX[2].xyz) : native_light_directions[i].xyz;
			float direction_facing = dot(n, direction);
			float amount = clamp(direction_facing, 0.0, 1.0);
			contribution += native_light_diffuse[i] * amount;
#ifndef CHARACTER_SHADOW_FREE_TOON
			suppression += native_light_specular[i].w * amount;
#endif
			// L01-L04 use fill lights with zero specular RGB but independent shadow flags.
			if (specular_gloss && any(notEqual(native_light_specular[i].rgb, vec3(0.0)))) {
				vec3 native_half_direction = eye + direction;
				vec3 native_half_normal = normalize(native_half_direction);
				float native_specular_facing = dot(n, native_half_normal);
				float native_specular_amount = clamp(native_specular_facing, 0.0, 1.0);
				gloss_projection_or_specular += native_light_specular[i].rgb * pow(native_specular_amount, gloss_power);
			}
		}
		shadow_facing = dot(n, native_shadow_direction);
		vec3 native_lighting_rgb = ambient * native_light_ambient + emissive
			+ diffuse * contribution.rgb;
		diffuse_and_ramp_x = clamp(vec4(native_lighting_rgb, contribution.w), vec4(0.0), vec4(1.0));
	} else {
		shadow_facing = dot(n, SHADOW);
		vec3 fill = FILL;
		vec3 side = SIDE;
		vec3 light_diffuse = vec3(0.3, 0.2, 0.2);
		vec3 light_ambient = vec3(0.35);
		if (skin_lighting) {
			// Shared high-quality skin lighting. Only the fill light follows the camera.
			key = vec3(-0.13302229, 0.64278758, 0.75440651);
			fill = INV_VIEW_MATRIX[2].xyz;
			side = vec3(-0.91276383, 0.0, -0.40848753);
			light_diffuse = vec3(0.7, 0.2, 0.4);
			light_ambient = vec3(0.55, 0.55, 0.52);
		}
		float key_facing = dot(n, key);
		float fill_facing = dot(n, fill);
		float side_facing = dot(n, side);
		vec3 light_facing = vec3(key_facing, fill_facing, side_facing);
		vec3 facing = max(light_facing, vec3(0.0));
		vec3 lighting = ambient * (CHARACTER_TOON_AMBIENT_BIAS / CHARACTER_TOON_COLOR_CHANNEL_MAXIMUM + light_ambient) + emissive
			+ diffuse * dot(facing, light_diffuse);
		diffuse_and_ramp_x = vec4(clamp(lighting, vec3(0.0), vec3(1.0)), facing.x);
	}
#ifndef CHARACTER_SHADOW_FREE_TOON
#ifdef CHARACTER_DIRECT_TOON_LIGHTING
	shadow_extension_and_suppression = vec3(shadow_extension, clamp(suppression, 0.0, 1.0));
#else
	shadow_suppression = clamp(suppression, 0.0, 1.0);
#endif
	shadow_position_and_facing = vec4(shadow_world_position, shadow_facing);
#endif
	if (specular_gloss && !TOON_NATIVE_LIGHTING) {
		vec3 half_direction = eye + key;
		vec3 half_normal = normalize(half_direction);
		float specular_facing = dot(n, half_normal);
		float specular_amount = clamp(specular_facing, 0.0, 1.0);
		gloss_projection_or_specular = vec3(UV, pow(specular_amount, gloss_power));
	} else if (TOON_GLOSS_MODE == CHARACTER_TOON_GLOSS_REFLECTION) {
		vec3 radial_position = (gloss_reference * vec4(VERTEX, 1.0)).xyz;
		vec3 radial = normalize(radial_position);
		// Only the affine inverse's translation is needed. The basis can include scale and mirroring.
		vec3 camera_in_model = inverse(mat3(MODELVIEW_MATRIX)) * (-MODELVIEW_MATRIX[3].xyz);
		vec3 local_camera_direction = (gloss_reference * vec4(camera_in_model, 1.0)).xyz;
		vec3 local_eye = normalize(local_camera_direction);
		vec3 reflected_eye = -local_eye;
		gloss_projection_or_specular.xy = vec2(CHARACTER_TOON_REFLECTION_HALF_RANGE) + reflect(reflected_eye, radial).xy * CHARACTER_TOON_REFLECTION_HALF_RANGE;
		vec3 center_direction = VERTEX - gloss_center;
		vec3 center_normal = normalize(center_direction);
		float facing_up = dot(center_normal, gloss_up);
		float downward_facing = min(facing_up, 0.0);
		float gloss_facing = -downward_facing / gloss_dot_max;
		gloss_projection_or_specular.z = 1.0 - clamp(gloss_facing, 0.0, 1.0);
	}
	gloss_and_ramp_y = vec4(gloss_projection_or_specular, ramp_y);
}

vec3 character_toon_color(float attenuation, vec2 screen_pixel) {
#ifdef CHARACTER_SHADOW_FREE_TOON
	return clamp((base_rgb * ramp_rgb + reflection_rgb) * diffuse_and_ramp_x.rgb + highlight, vec3(0.0), vec3(1.0));
#else
#ifdef CHARACTER_DIRECT_TOON_LIGHTING
	float shadow_suppression = shadow_extension_and_suppression.z;
#endif
	float shadow = 0.0;
	if (character_receives_shadow() && (!TOON_NATIVE_LIGHTING || shadow_suppression != 1.0)) {
		float shadow_facing = shadow_position_and_facing.w;
		float slope = shadow_facing > 0.0 ? CHARACTER_TOON_POSITIVE_SHADOW_SLOPE * shadow_facing : shadow_facing;
		float facing_shadow;
		if (TOON_NATIVE_LIGHTING || has_card_shadow) {
			facing_shadow = shadow_facing >= CHARACTER_TOON_SHADOW_FACING_CUTOFF ? 0.0 : native_shadow_facing - slope;
		} else {
			facing_shadow = CHARACTER_TOON_DEFAULT_SHADOW_FACING - slope;
		}
#ifdef CHARACTER_DIRECT_TOON_LIGHTING
		bool filtered_shadow_map = true;
		vec4 shadow_receiver = vec4(shadow_extension_and_suppression.xy, 0.0, 0.0);
#else
		bool filtered_shadow_map = use_character_contact_shadow && receive_filtered_shadow;
#endif
		float maximum_shadow = max(filtered_shadow_map ? 0.0 : 1.0 - attenuation, facing_shadow);
		// Contact samples can only increase the shadow up to full occlusion.
		if (use_character_contact_shadow && maximum_shadow < 1.0) {
			float contact = character_contact_shadow(shadow_position_and_facing.xyz, shadow_receiver, screen_pixel, filtered_shadow_map);
			maximum_shadow = max(maximum_shadow, contact);
		}
		shadow = clamp(maximum_shadow, 0.0, 1.0);
		if (TOON_NATIVE_LIGHTING) {
			shadow *= 1.0 - shadow_suppression;
		}
	}
	vec3 shaded;
	if (TOON_NATIVE_LIGHTING || has_card_shadow) {
		float native_shadow_amount = shadow * native_shadow_tint.a;
		shaded = base_rgb * mix(vec3(1.0), native_shadow_tint.rgb, native_shadow_amount);
	} else {
		float shadow_amount = shadow * (CHARACTER_TOON_SHADOW_OPACITY / CHARACTER_TOON_COLOR_CHANNEL_MAXIMUM);
		shaded = mix(base_rgb, shadow_tint, shadow_amount);
	}
	// AA2's ordinary toon pass adds the reflection after sampling the ramp.
	vec3 layered = TOON_SHADOW_PASS ? (shaded + reflection_rgb) * ramp_rgb : shaded * ramp_rgb + reflection_rgb;
	vec3 lighting_rgb = layered * diffuse_and_ramp_x.rgb + highlight;
	vec3 minimum_rgb = vec3(0.0);
	vec3 maximum_rgb = vec3(1.0);
	vec3 rgb = clamp(lighting_rgb, minimum_rgb, maximum_rgb);
	return rgb;
#endif
}

void fragment() {
#ifdef CHARACTER_TOON_ALPHA
	if (opacity <= 0.0) {
		discard;
	}
#endif
#if (defined(CHARACTER_STENCIL_READ) || defined(CHARACTER_ORDERED_DRAW)) && !defined(CHARACTER_TOON_ALPHA)
	ALPHA = 1.0;
#endif
#ifndef CHARACTER_CULL_FRONT
	if (!two_sided && FRONT_FACING) {
		discard;
	}
#endif
	vec4 base = use_sharp_decal ? texture(sharp_decal, UV) : texture(decal, UV);
#ifdef CHARACTER_TOON_ALPHA
	ALPHA = base.a * opacity;
#endif
	if (base.a < alpha_cutoff) {
		discard;
	}
#ifdef CHARACTER_SINGLE_LAYER_TOON
	reflection_rgb = vec3(0.0);
#else
	reflection_rgb = use_reflection_map ? texture(reflection_map, reflection_uv).rgb : vec3(0.0);
#endif
	base_rgb = base.rgb * base_color;
#ifndef CHARACTER_SINGLE_LAYER_TOON
	if (use_multiply_map && !TOON_SHADOW_PASS) {
		base_rgb *= texture(multiply_map, UV).rgb;
	}
#endif
	ramp_rgb = texture(toon_ramp, vec2(diffuse_and_ramp_x.w, gloss_and_ramp_y.w)).rgb;
	highlight = vec3(0.0);
	bool specular_gloss = character_uses_specular();
	if (TOON_GLOSS_MODE == CHARACTER_TOON_GLOSS_REFLECTION || specular_gloss) {
		bool native_specular = TOON_NATIVE_LIGHTING && specular_gloss;
		vec4 gloss = texture(gloss_map, native_specular ? UV : gloss_and_ramp_y.xy);
#ifdef CHARACTER_STAGE_LIGHTING
		if (poser_opaque_gloss)
			gloss.a = 1.0;
#endif
		vec3 color = specular_gloss ? gloss_color : vec3(gloss.a);
		if (native_specular) {
			highlight = gloss.rgb * color * base.a * gloss_and_ramp_y.xyz;
		} else {
			highlight = gloss.rgb * color * (base.a * gloss_and_ramp_y.z);
		}
	}
#ifdef CHARACTER_STAGE_LIGHTING
	// AA2 exterior faces wind backwards. Restore the authored normal after Godot flips it on back faces.
	if (!FRONT_FACING) {
		NORMAL = -NORMAL;
	}
	vec3 color = character_toon_color(1.0, FRAGCOORD.xy);
	SPECULAR = poser_response.y;
	poser_retention = vec3(poser_response.x);
	if (TOON_GLOSS_MODE == CHARACTER_TOON_GLOSS_REFLECTION) {
		// Preserve the projected map separately, including the dye underneath it.
		color = min(color + (HAIR_GLOSS_GAIN - 1.0) * highlight, vec3(1.0));
		vec3 share = clamp(HAIR_GLOSS_GAIN * highlight / max(color, vec3(0.00001)), vec3(0.0), vec3(1.0));
		poser_retention = mix(poser_retention, vec3(HAIR_GLOSS_RETENTION), share);
	}
	EMISSION = poser_surface(color, POSER_FACING, ALBEDO, IRRADIANCE);
#elif defined(CHARACTER_DIRECT_TOON_LIGHTING)
	ALBEDO = character_toon_color(1.0, FRAGCOORD.xy);
#endif
}

#if !defined(CHARACTER_DIRECT_TOON_LIGHTING) && !defined(CHARACTER_STAGE_LIGHTING)
void light() {
	if (LIGHT_IS_DIRECTIONAL) {
		DIFFUSE_LIGHT += character_toon_color(ATTENUATION, FRAGCOORD.xy);
	}
}
#endif
