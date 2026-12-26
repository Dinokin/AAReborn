uniform vec2 poser_response = vec2(0.2, 0.0);
#ifdef CHARACTER_STAGE_LIGHTING
#include "res://game/shaders/characters/poser_character_lighting.gdshaderinc"
render_mode cull_disabled;
#else
render_mode unshaded, fog_disabled, cull_disabled;
#endif

uniform vec4 tint = vec4(1.0);
uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform sampler2D sharp_decal : hint_default_white, filter_linear, repeat_enable;
uniform bool use_sharp_decal;
uniform bool two_sided;
uniform float alpha_cutoff;
uniform bool alpha_blend;

void fragment() {
	vec4 pixel = use_sharp_decal ? texture(sharp_decal, UV) : texture(decal, UV);
	float alpha = pixel.a * tint.a;
	// A zero-opacity blend can still write depth and stencil.
	if ((alpha_blend && tint.a == 0.0) || (!two_sided && FRONT_FACING) || alpha < alpha_cutoff) {
		discard;
	}
	vec3 color = pixel.rgb * tint.rgb;
#ifdef CHARACTER_STAGE_LIGHTING
	if (!FRONT_FACING) {
		NORMAL = -NORMAL;
	}
	SPECULAR = poser_response.y;
	EMISSION = poser_surface(color, POSER_FACING, ALBEDO, IRRADIANCE);
#else
	ALBEDO = color;
#endif
	ALPHA = alpha_blend ? alpha : 1.0;
}
