shader_type spatial;

render_mode ambient_light_disabled, specular_disabled, fog_disabled, cull_disabled;

#include "res://game/shaders/character_contact_shadow.gdshaderinc"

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
uniform int gloss_mode = 0;
uniform vec3 gloss_color;
uniform mat4 gloss_reference;
uniform vec3 gloss_center;
uniform vec3 gloss_up;
uniform float gloss_power;
uniform float gloss_dot_max;
uniform float gloss_opacity;
uniform vec4 native_shadow_tint;
uniform float native_shadow_facing;
#include "res://game/shaders/character_lighting.gdshaderinc"

const vec3 KEY = vec3(-0.25479123, 0.64278764, 0.72243029);
const vec3 FILL = vec3(0.0, 0.0, 1.0);
const vec3 SIDE = vec3(-0.916803, 0.0, -0.39933959);
// The native shadow map uses a different direction from the toon ramp's key light.
const vec3 SHADOW = vec3(0.0, 0.34202006, 0.93969256);
varying vec2 toon_uv;
varying vec3 vertex_diffuse;
varying float shadow_facing;
varying vec2 gloss_uv;
varying float gloss_weight;
varying vec3 base_rgb;
varying vec3 ramp_rgb;
varying vec3 highlight;
varying vec3 shadow_world_position;
varying vec3 shadow_surface_normal;
varying float shadow_neck_weight;
varying float shadow_suppression;
varying vec3 native_gloss_weight;

void vertex() {
	vec3 n = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	shadow_surface_normal = n;
	shadow_world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	shadow_neck_weight = 0.0;
	if (use_character_contact_shadow) {
		for (int i = 0; i < 4; i++) {
			if (BONE_WEIGHTS[i] > 0.0) {
				shadow_neck_weight += character_shadow_neck(BONE_INDICES[i]) * BONE_WEIGHTS[i];
			}
		}
	}
	vec3 eye = normalize(CAMERA_POSITION_WORLD - shadow_world_position);
	shadow_facing = dot(n, SHADOW);
	vec3 key = KEY;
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
	vec3 facing = max(vec3(dot(n, key), dot(n, fill), dot(n, side)), vec3(0.0));
	toon_uv = vec2(facing.x, 1.0 - max(dot(n, eye), 0.0));
	vertex_diffuse = clamp(ambient * (127.0 / 255.0 + light_ambient) + emissive
		+ diffuse * dot(facing, light_diffuse), vec3(0.0), vec3(1.0));
	shadow_suppression = 0.0;
	if (native_lighting) {
		vec3 contribution = vec3(0.0);
		float ramp_x = 0.0;
		for (int i = 0; i < native_light_count; i++) {
			vec3 direction = native_light_flags[i].z > 0.5 ? normalize(INV_VIEW_MATRIX[2].xyz) : native_light_directions[i];
			float amount = clamp(dot(n, direction), 0.0, 1.0);
			contribution += native_light_diffuse[i] * amount;
			ramp_x += native_light_flags[i].x * amount;
			shadow_suppression += native_light_flags[i].y * amount;
			if (i == 0) { key = direction; }
		}
		toon_uv.x = clamp(ramp_x, 0.0, 1.0);
		shadow_suppression = clamp(shadow_suppression, 0.0, 1.0);
		shadow_facing = dot(n, native_shadow_direction);
		vertex_diffuse = clamp(ambient * (native_global_ambient + native_light_ambient) + emissive
			+ diffuse * contribution, vec3(0.0), vec3(1.0));
	}
	gloss_uv = UV;
	gloss_weight = 0.0;
	native_gloss_weight = vec3(0.0);
	if (gloss_mode == 1) {
		gloss_weight = pow(clamp(dot(n, normalize(eye + key)), 0.0, 1.0), gloss_power);
		if (native_lighting) {
			gloss_weight = 0.0;
			for (int i = 0; i < native_light_count; i++) {
				vec3 direction = native_light_flags[i].z > 0.5 ? normalize(INV_VIEW_MATRIX[2].xyz) : native_light_directions[i];
				native_gloss_weight += native_light_specular[i] * pow(clamp(dot(n, normalize(eye + direction)), 0.0, 1.0), gloss_power);
			}
		}
	} else if (gloss_mode == 2) {
		vec3 radial = normalize((gloss_reference * vec4(VERTEX, 1.0)).xyz);
		vec4 camera_in_model = inverse(MODELVIEW_MATRIX)[3];
		vec3 local_eye = normalize((gloss_reference * camera_in_model).xyz);
		gloss_uv = vec2(0.5) + reflect(-local_eye, radial).xy * 0.5;
		float facing_up = dot(normalize(VERTEX - gloss_center), gloss_up);
		gloss_weight = 1.0 - clamp(-min(facing_up, 0.0) / gloss_dot_max, 0.0, 1.0);
	}
}

void fragment() {
	if (!two_sided && FRONT_FACING) {
		discard;
	}
	vec4 base = use_sharp_decal ? texture(sharp_decal, UV) : texture(decal, UV);
	if (base.a < alpha_cutoff) {
		discard;
	}
	base_rgb = base.rgb * base_color;
	ramp_rgb = texture(toon_ramp, toon_uv).rgb;
	highlight = vec3(0.0);
	if (gloss_mode != 0) {
		vec4 gloss = texture(gloss_map, gloss_uv);
		vec3 color = gloss_mode == 1 ? gloss_color * gloss_opacity : vec3(gloss.a);
		highlight = gloss.rgb * color * (base.a * gloss_weight);
		if (native_lighting && gloss_mode == 1) {
			highlight = gloss.rgb * color * base.a * native_gloss_weight;
		}
	}
	ALBEDO = vec3(1.0);
}

void light() {
	if (LIGHT_IS_DIRECTIONAL) {
		float facing_shadow = shadow_facing > 0.0 ? 0.6 - 2.0 * shadow_facing : 0.6 - shadow_facing;
		if (native_lighting) {
			facing_shadow = shadow_facing >= 0.5 ? 0.0 : native_shadow_facing
				- (shadow_facing > 0.0 ? 2.0 * shadow_facing : shadow_facing);
		}
		float occlusion = 1.0 - ATTENUATION;
		if (use_character_contact_shadow) {
			float contact = character_contact_shadow(shadow_world_position, shadow_surface_normal, FRAGCOORD.xy, shadow_neck_weight);
			occlusion = max(occlusion, contact);
		}
		float shadow = clamp(max(occlusion, facing_shadow), 0.0, 1.0);
		if (native_lighting) {
			shadow *= 1.0 - shadow_suppression;
			if (!native_shadow_enabled) { shadow = 0.0; }
		}
		vec3 shaded = native_lighting ? mix(base_rgb, native_shadow_tint.rgb, shadow * native_shadow_tint.a)
			: mix(base_rgb, shadow_tint, shadow * (50.0 / 255.0));
		vec3 rgb = clamp(shaded * ramp_rgb * vertex_diffuse + highlight, vec3(0.0), vec3(1.0));
		// The lit pass is accumulated in linear space, including in Compatibility mode.
		DIFFUSE_LIGHT += mix(rgb / 12.92, pow((rgb + 0.055) / 1.055, vec3(2.4)),
			step(vec3(0.04045), rgb));
	}
}
