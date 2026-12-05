render_mode unshaded, depth_draw_never, cull_disabled, fog_disabled, shadows_disabled;

uniform sampler2D reflection_mask : hint_default_white, filter_linear, repeat_enable;
uniform sampler2D reflection_map : hint_default_black, filter_linear, repeat_enable;
uniform vec3 diffuse = vec3(1.0);
uniform float opacity = 1.0;
uniform bool two_sided = false;
uniform float alpha_cutoff = 0.0;
uniform bool camera_normal_coordinates = false;

varying vec2 reflection_uv;

void vertex() {
	vec3 view_normal = mat3(VIEW_MATRIX) * normalize(MODEL_NORMAL_MATRIX * NORMAL);
	if (camera_normal_coordinates) {
		reflection_uv = view_normal.xy;
	} else {
		vec4 view_position = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
		// The native vertex shader normalizes the full float4 before reflection.
		vec3 view_direction = view_position.xyz / length(view_position);
		reflection_uv = reflect(view_direction, view_normal).xy;
	}
}

#include "res://game/shaders/character_skin_decals.gdshaderinc"

void fragment() {
	vec4 mask = texture(reflection_mask, UV);
#ifdef CHARACTER_SKIN_DECALS
	mask.rgb = apply_skin_decals(mask.rgb, UV);
#endif
	if ((!two_sided && FRONT_FACING) || opacity <= 0.0 || mask.a < alpha_cutoff) {
		discard;
	}
#ifndef CHARACTER_REFLECTION_MULTIPLY
	float alpha = mask.a * opacity;
	if (alpha <= 0.0) {
		discard;
	}
#endif
	vec3 shine = texture(reflection_map, reflection_uv).rgb;
	vec3 reflected = clamp((shine - mask.rgb) * diffuse, vec3(0.0), vec3(1.0));
#ifdef CHARACTER_REFLECTION_MULTIPLY
	ALBEDO = vec3(1.0) - reflected;
	ALPHA = 1.0;
#else
	ALBEDO = reflected;
	ALPHA = alpha;
#endif
}
