shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, fog_disabled, shadows_disabled;

// The source face atlas supplies both the blush and cheek-line masks.
// The native cheek materials are white with saturated ambient illumination.
uniform sampler2D decal : hint_default_white, filter_linear, repeat_enable;
uniform sampler2D skin_buffer : hint_screen_texture, filter_nearest, repeat_disable;
uniform vec3 diffuse = vec3(1.0);
uniform float opacity : hint_range(0.0, 1.0) = 0.0;
uniform bool two_sided = false;
uniform float alpha_cutoff = 0.0;
uniform bool coplanar_blush = false;

#include "res://game/shaders/display_overlay.gdshaderinc"

const float BLUSH_DEPTH_CLIP_SCALE = 0.999998;

void vertex() {
	Z_CLIP_SCALE = coplanar_blush ? BLUSH_DEPTH_CLIP_SCALE : 1.0;
}

void fragment() {
	vec4 pixel = texture(decal, UV);
	float alpha = pixel.a * opacity;
	if ((!two_sided && FRONT_FACING) || alpha <= 0.0 || alpha < alpha_cutoff) {
		discard;
	}
	vec3 tinted_rgb = pixel.rgb * diffuse;
	vec3 minimum_rgb = vec3(0.0);
	vec3 maximum_rgb = vec3(1.0);
	vec3 rgb = clamp(tinted_rgb, minimum_rgb, maximum_rgb);
	vec3 sampled_skin = textureLod(skin_buffer, SCREEN_UV, 0.0).rgb;
	vec4 composite = premultiply_display_overlay(sampled_skin, rgb, alpha, OUTPUT_IS_SRGB);
	ALBEDO = composite.rgb;
	ALPHA = composite.a;
}
