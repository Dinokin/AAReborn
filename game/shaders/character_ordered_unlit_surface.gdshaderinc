render_mode unshaded, fog_disabled, cull_disabled;

uniform vec4 tint = vec4(1.0);
uniform bool use_hair_dye = false;
uniform sampler2D hair_dye : hint_default_white, filter_linear, repeat_disable;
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
	ALBEDO = pixel.rgb * tint.rgb;
	if (use_hair_dye) {
		ALBEDO *= texture(hair_dye, UV2).rgb;
	}
	ALPHA = alpha_blend ? alpha : 1.0;
}
