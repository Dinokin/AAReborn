#include "res://game/shaders/character_lighting.gdshaderinc"
uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform vec3 diffuse;
uniform float diffuse_alpha = 1.0;
uniform vec3 ambient;
uniform vec3 emissive;
uniform vec3 material_specular;
uniform float material_power = 1.0;
uniform bool two_sided = false;
uniform float alpha_cutoff = 0.0;
uniform bool receive_native_shadow = false;
uniform vec4 prop_shadow = vec4(
	0.11764706,
	0.11764706,
	0.11764706,
	0.19607843);
uniform float prop_shadow_facing;
const float ENCOUNTER_PROP_CAMERA_LIGHT_THRESHOLD = 0.5;
const float ENCOUNTER_PROP_SHADOW_FACING_CUTOFF = 0.5;
const float ENCOUNTER_PROP_POSITIVE_SHADOW_SLOPE = 2.0;
const float ENCOUNTER_PROP_SRGB_LINEAR_SCALE = 12.92;
const float ENCOUNTER_PROP_SRGB_POWER_OFFSET = 0.055;
const float ENCOUNTER_PROP_SRGB_POWER_SCALE = 1.055;
const float ENCOUNTER_PROP_SRGB_GAMMA = 2.4;
const float ENCOUNTER_PROP_SRGB_DISPLAY_BREAKPOINT = 0.04045;

varying vec3 vertex_lighting;
varying vec3 vertex_specular;
varying float shadow_facing;
varying float shadow_suppression;
varying vec3 decal_rgb;

void vertex() {
	vec3 model_normal = MODEL_NORMAL_MATRIX * NORMAL;
	vec3 n = normalize(model_normal);
	vec3 position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 camera_direction = CAMERA_POSITION_WORLD - position;
	vec3 eye = normalize(camera_direction);
	vec3 contribution = vec3(0.0);
	vertex_specular = vec3(0.0);
	shadow_suppression = 0.0;
	for (int i = 0; i < native_light_count; i++) {
		vec3 direction = native_light_flags[i].z > ENCOUNTER_PROP_CAMERA_LIGHT_THRESHOLD ? normalize(INV_VIEW_MATRIX[2].xyz) : native_light_directions[i];
		float direction_facing = dot(n, direction);
		float amount = clamp(direction_facing, 0.0, 1.0);
		contribution += native_light_diffuse[i] * amount;
		shadow_suppression += native_light_flags[i].y * amount;
		vec3 half_direction = eye + direction;
		vec3 half_normal = normalize(half_direction);
		float specular_facing = dot(n, half_normal);
		float specular_amount = clamp(specular_facing, 0.0, 1.0);
		vertex_specular += material_specular * native_light_specular[i]
			* pow(specular_amount, material_power);
	}
	// Native fixed-function and Unified normal paths both light the vertices.
	vec3 ambient_rgb = ambient * (native_global_ambient + native_light_ambient) + emissive;
	vec3 minimum_rgb = vec3(0.0);
	vec3 maximum_rgb = vec3(1.0);
	vec3 a = clamp(ambient_rgb, minimum_rgb, maximum_rgb);
	vec3 lighting_rgb = a + diffuse * contribution;
	vertex_lighting = clamp(lighting_rgb, minimum_rgb, maximum_rgb);
	shadow_facing = dot(n, native_shadow_direction);
	shadow_suppression = clamp(shadow_suppression, 0.0, 1.0);
}

void fragment() {
	if (!two_sided && FRONT_FACING) {
		discard;
	}
	vec4 base = texture(decal, UV);
	if (diffuse_alpha <= 0.0 || base.a < alpha_cutoff) {
		discard;
	}
	decal_rgb = base.rgb;
	ALBEDO = vec3(1.0);
#ifdef PROP_ALPHA_BLEND
	ALPHA = base.a * diffuse_alpha;
#endif
}

void light() {
	if (LIGHT_IS_DIRECTIONAL) {
		float shadow = 0.0;
		if (receive_native_shadow) {
			// Unified normal PS3 0xdea204: same facing term as toon,
			// but its texture shadow tint is multiplicative.
			float facing_shadow = shadow_facing >= ENCOUNTER_PROP_SHADOW_FACING_CUTOFF ? 0.0 : prop_shadow_facing
				- (shadow_facing > 0.0 ? ENCOUNTER_PROP_POSITIVE_SHADOW_SLOPE * shadow_facing : shadow_facing);
			float attenuation_shadow = 1.0 - ATTENUATION;
			float maximum_shadow = max(attenuation_shadow, facing_shadow);
			shadow = clamp(maximum_shadow, 0.0, 1.0) * (1.0 - shadow_suppression);
		}
		vec3 maximum_rgb = vec3(1.0);
		float shadow_amount = shadow * prop_shadow.a;
		vec3 shaded = decal_rgb * mix(maximum_rgb, prop_shadow.rgb, shadow_amount);
		vec3 lighting_rgb = shaded * vertex_lighting + vertex_specular;
		vec3 minimum_rgb = vec3(0.0);
		vec3 rgb = clamp(lighting_rgb, minimum_rgb, maximum_rgb);
		vec3 low = rgb / ENCOUNTER_PROP_SRGB_LINEAR_SCALE;
		vec3 corrected = (rgb + ENCOUNTER_PROP_SRGB_POWER_OFFSET) / ENCOUNTER_PROP_SRGB_POWER_SCALE;
		vec3 exponent = vec3(ENCOUNTER_PROP_SRGB_GAMMA);
		vec3 high = pow(corrected, exponent);
		vec3 threshold = vec3(ENCOUNTER_PROP_SRGB_DISPLAY_BREAKPOINT);
		vec3 selection = step(threshold, rgb);
		DIFFUSE_LIGHT += mix(low, high, selection);
	}
}
