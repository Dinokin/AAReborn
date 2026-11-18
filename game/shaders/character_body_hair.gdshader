shader_type spatial;
render_mode blend_premul_alpha, unshaded, fog_disabled, cull_disabled, depth_draw_always;

uniform sampler2D skin_buffer : hint_screen_texture, filter_nearest, repeat_disable;
uniform sampler2D hair_mask : hint_default_transparent, filter_linear_mipmap, repeat_enable;
uniform sampler2D sharp_hair_mask : hint_default_transparent, filter_linear, repeat_enable;
uniform bool use_sharp_hair_mask = false;
uniform vec4 card_tint = vec4(1.0);
uniform bool two_sided = false;

#include "res://game/shaders/display_overlay.gdshaderinc"

void fragment() {
	vec4 mask = use_sharp_hair_mask ? texture(sharp_hair_mask, UV) : texture(hair_mask, UV);
	vec4 tinted_mask = mask * card_tint;
	vec4 minimum_color = vec4(0.0);
	vec4 maximum_color = vec4(1.0);
	vec4 hair = clamp(tinted_mask, minimum_color, maximum_color);
	if ((!two_sided && FRONT_FACING) || hair.a <= 0.0) {
		discard;
	}
	vec3 sampled_skin = textureLod(skin_buffer, SCREEN_UV, 0.0).rgb;
	vec4 composite = premultiply_display_overlay(sampled_skin, hair.rgb, hair.a, OUTPUT_IS_SRGB);
	ALBEDO = composite.rgb;
	ALPHA = composite.a;
}
