#ifdef CHARACTER_STAGE_LIGHTING
#include "res://game/shaders/poser_character_lighting.gdshaderinc"
render_mode cull_disabled;
#else
render_mode unshaded, fog_disabled, cull_disabled;
#endif

uniform vec4 tint = vec4(1.0);
uniform bool use_hair_dye = false;
uniform sampler2D hair_dye : hint_default_white, filter_linear, repeat_disable;
uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform sampler2D sharp_decal : hint_default_white, filter_linear, repeat_enable;
uniform bool use_sharp_decal;
uniform bool two_sided;
uniform float alpha_cutoff;
uniform bool alpha_blend;

#include "res://game/shaders/character_skin_decals.gdshaderinc"

void fragment() {
	vec4 pixel = use_sharp_decal ? texture(sharp_decal, UV) : texture(decal, UV);
#ifdef CHARACTER_SKIN_DECALS
	pixel.rgb = apply_skin_decals(pixel.rgb, UV);
#endif
	float alpha = pixel.a * tint.a;
	// A zero-opacity blend can still write depth and stencil.
	if ((alpha_blend && tint.a == 0.0) || (!two_sided && FRONT_FACING) || alpha < alpha_cutoff) {
		discard;
	}
	vec3 color = pixel.rgb * tint.rgb;
	if (use_hair_dye) {
		color *= texture(hair_dye, UV2).rgb;
	}
#ifdef CHARACTER_STAGE_LIGHTING
	if (!FRONT_FACING) {
		NORMAL = -NORMAL;
	}
	poser_surface(color, ALBEDO, METALLIC, EMISSION);
#else
	ALBEDO = color;
#endif
	ALPHA = alpha_blend ? alpha : 1.0;
}
