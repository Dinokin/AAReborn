shader_type spatial;
#ifdef CHARACTER_STAGE_LIGHTING
const vec2 poser_response = vec2(0.35, 0.0);
#include "res://game/shaders/characters/poser_character_lighting.gdshaderinc"
render_mode blend_mix, cull_disabled, depth_draw_always;
#else
render_mode blend_mix, unshaded, fog_disabled, cull_disabled, depth_draw_always;
#endif

uniform sampler2D hair_mask : hint_default_transparent, filter_linear_mipmap, repeat_enable;
uniform sampler2D sharp_hair_mask : hint_default_transparent, filter_linear, repeat_enable;
uniform bool use_sharp_hair_mask = false;
uniform vec4 card_tint = vec4(1.0);
uniform bool two_sided = false;

void fragment() {
	vec4 mask = use_sharp_hair_mask ? texture(sharp_hair_mask, UV) : texture(hair_mask, UV);
	vec4 tinted_mask = mask * card_tint;
	vec4 minimum_color = vec4(0.0);
	vec4 maximum_color = vec4(1.0);
	vec4 hair = clamp(tinted_mask, minimum_color, maximum_color);
	if ((!two_sided && FRONT_FACING) || hair.a <= 0.0) {
		discard;
	}
#ifdef CHARACTER_STAGE_LIGHTING
	if (!FRONT_FACING) {
		NORMAL = -NORMAL;
	}
	SPECULAR = poser_response.y;
	EMISSION = poser_surface(hair.rgb, POSER_FACING, ALBEDO, IRRADIANCE);
#else
	ALBEDO = hair.rgb;
#endif
	ALPHA = hair.a;
}
