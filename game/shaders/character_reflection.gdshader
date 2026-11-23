shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, fog_disabled, shadows_disabled;

uniform sampler2D reflection_mask : hint_default_white, filter_linear, repeat_enable;
uniform sampler2D reflection_map : hint_default_black, filter_linear, repeat_enable;
uniform sampler2D scene_buffer : hint_screen_texture, filter_nearest, repeat_disable;
uniform vec3 diffuse = vec3(1.0);
uniform float opacity = 1.0;
uniform bool two_sided = false;
uniform float alpha_cutoff = 0.0;
uniform bool screen_blend = false;

#include "res://game/shaders/color_space.gdshaderinc"

varying vec2 reflection_uv;

void vertex() {
	vec4 view_position = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	vec3 view_normal = mat3(VIEW_MATRIX) * normalize(MODEL_NORMAL_MATRIX * NORMAL);
	// The native vertex shader normalizes the full float4 before reflection.
	vec3 view_direction = view_position.xyz / length(view_position);
	reflection_uv = reflect(view_direction, view_normal).xy;
}

void fragment() {
	vec4 mask = texture(reflection_mask, UV);
	float alpha = mask.a * opacity;
	if ((!two_sided && FRONT_FACING) || opacity <= 0.0 || (!screen_blend && alpha <= 0.0) || mask.a < alpha_cutoff) {
		discard;
	}
	vec3 shine = texture(reflection_map, reflection_uv).rgb;
	vec3 reflected = clamp((shine - mask.rgb) * diffuse, vec3(0.0), vec3(1.0));
	vec3 underlay = max(textureLod(scene_buffer, SCREEN_UV, 0.0).rgb, vec3(0.0));
	vec3 display_underlay = OUTPUT_IS_SRGB ? underlay : linear_to_srgb(underlay);
	// Native screen mode uses ONE / INVSRCCOLOR, independent of source alpha.
	vec3 result = screen_blend ? display_underlay + reflected * (vec3(1.0) - display_underlay)
		: min(display_underlay + reflected * alpha, vec3(1.0));
	result = OUTPUT_IS_SRGB ? result : srgb_to_linear(result);
	ALBEDO = max(result - underlay, vec3(0.0));
	ALPHA = 1.0;
}
