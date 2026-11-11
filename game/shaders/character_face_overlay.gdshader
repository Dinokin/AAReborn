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

vec3 to_display_rgb(vec3 color) {
	return mix(12.92 * color, 1.055 * pow(color, vec3(1.0 / 2.4)) - 0.055,
		step(vec3(0.0031308), color));
}

vec3 to_linear_rgb(vec3 color) {
	return mix(color / 12.92, pow((color + 0.055) / 1.055, vec3(2.4)),
		step(vec3(0.04045), color));
}

void fragment() {
	vec4 pixel = texture(decal, UV);
	float alpha = pixel.a * opacity;
	if ((!two_sided && FRONT_FACING) || alpha <= 0.0 || alpha < alpha_cutoff) {
		discard;
	}
	vec3 rgb = clamp(pixel.rgb * diffuse, vec3(0.0), vec3(1.0));
	// AA2 blends in display RGB. Convert the composed result rather than
	// blending the source in Forward+'s linear framebuffer (same as body hair).
	vec3 skin = max(textureLod(skin_buffer, SCREEN_UV, 0.0).rgb, vec3(0.0));
	vec3 display_skin = OUTPUT_IS_SRGB ? skin : to_display_rgb(skin);
	vec3 result = mix(display_skin, rgb, alpha);
	result = OUTPUT_IS_SRGB ? result : to_linear_rgb(result);
	vec3 reduction = (skin - result) / max(skin, vec3(0.0001));
	alpha = max(alpha, max(reduction.r, max(reduction.g, reduction.b)));
	ALBEDO = max(result - skin * (1.0 - alpha), vec3(0.0));
	ALPHA = alpha;
}
