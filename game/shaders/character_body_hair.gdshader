shader_type spatial;
render_mode blend_premul_alpha, unshaded, fog_disabled, cull_disabled, depth_draw_always;

uniform sampler2D skin_buffer : hint_screen_texture, filter_nearest, repeat_disable;
uniform sampler2D hair_mask : hint_default_transparent, filter_linear_mipmap, repeat_enable;
uniform sampler2D sharp_hair_mask : hint_default_transparent, filter_linear, repeat_enable;
uniform bool use_sharp_hair_mask = false;
uniform vec4 card_tint = vec4(1.0);
uniform bool two_sided = false;

vec3 to_display_rgb(vec3 color) {
	return mix(12.92 * color, 1.055 * pow(color, vec3(1.0 / 2.4)) - 0.055,
		step(vec3(0.0031308), color));
}

vec3 to_linear_rgb(vec3 color) {
	return mix(color / 12.92, pow((color + 0.055) / 1.055, vec3(2.4)),
		step(vec3(0.04045), color));
}

void fragment() {
	vec4 mask = use_sharp_hair_mask ? texture(sharp_hair_mask, UV) : texture(hair_mask, UV);
	vec4 hair = clamp(mask * card_tint, vec4(0.0), vec4(1.0));
	if ((!two_sided && FRONT_FACING) || hair.a <= 0.0) {
		discard;
	}

	// The original alpha-blends the tinted mask over the lit skin in display RGB.
	vec3 skin = max(textureLod(skin_buffer, SCREEN_UV, 0.0).rgb, vec3(0.0));
	vec3 display_skin = OUTPUT_IS_SRGB ? skin : to_display_rgb(skin);
	vec3 result = mix(display_skin, hair.rgb, hair.a);
	result = OUTPUT_IS_SRGB ? result : to_linear_rgb(result);

	// Leave room for the other hair surface to blend over this one. Choose an
	// alpha that keeps the premultiplied source nonnegative in linear space.
	vec3 reduction = (skin - result) / max(skin, vec3(0.0001));
	float alpha = max(hair.a, max(reduction.r, max(reduction.g, reduction.b)));
	ALBEDO = max(result - skin * (1.0 - alpha), vec3(0.0));
	ALPHA = alpha;
}
