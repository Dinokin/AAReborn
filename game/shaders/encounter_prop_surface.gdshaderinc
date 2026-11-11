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
uniform vec4 prop_shadow = vec4(0.11764706, 0.11764706, 0.11764706, 0.19607843);
uniform float prop_shadow_facing;
varying vec3 vertex_lighting;
varying vec3 vertex_specular;
varying float shadow_facing;
varying float shadow_suppression;
varying vec3 decal_rgb;

void vertex() {
	vec3 n = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	vec3 position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 eye = normalize(CAMERA_POSITION_WORLD - position);
	vec3 contribution = vec3(0.0);
	vertex_specular = vec3(0.0);
	shadow_suppression = 0.0;
	for (int i = 0; i < native_light_count; i++) {
		vec3 direction = native_light_flags[i].z > 0.5 ? normalize(INV_VIEW_MATRIX[2].xyz) : native_light_directions[i];
		float amount = clamp(dot(n, direction), 0.0, 1.0);
		contribution += native_light_diffuse[i] * amount;
		shadow_suppression += native_light_flags[i].y * amount;
		vertex_specular += material_specular * native_light_specular[i]
			* pow(clamp(dot(n, normalize(eye + direction)), 0.0, 1.0), material_power);
	}
	// Native fixed-function and Unified normal paths both light the vertices.
	vec3 a = clamp(ambient * (native_global_ambient + native_light_ambient) + emissive, vec3(0.0), vec3(1.0));
	vertex_lighting = clamp(a + diffuse * contribution, vec3(0.0), vec3(1.0));
	shadow_facing = dot(n, native_shadow_direction);
	shadow_suppression = clamp(shadow_suppression, 0.0, 1.0);
}

void fragment() {
	if (!two_sided && FRONT_FACING) { discard; }
	vec4 base = texture(decal, UV);
	if (diffuse_alpha <= 0.0 || base.a < alpha_cutoff) { discard; }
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
			float facing_shadow = shadow_facing >= 0.5 ? 0.0 : prop_shadow_facing
				- (shadow_facing > 0.0 ? 2.0 * shadow_facing : shadow_facing);
			shadow = clamp(max(1.0 - ATTENUATION, facing_shadow), 0.0, 1.0) * (1.0 - shadow_suppression);
		}
		vec3 shaded = decal_rgb * mix(vec3(1.0), prop_shadow.rgb, shadow * prop_shadow.a);
		vec3 rgb = clamp(shaded * vertex_lighting + vertex_specular, vec3(0.0), vec3(1.0));
		DIFFUSE_LIGHT += mix(rgb / 12.92, pow((rgb + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), rgb));
	}
}
