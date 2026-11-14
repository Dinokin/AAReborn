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

const float FACE_OVERLAY_SRGB_LINEAR_SCALE = 12.92;
const float FACE_OVERLAY_SRGB_POWER_SCALE = 1.055;
const float FACE_OVERLAY_SRGB_GAMMA = 2.4;
const float FACE_OVERLAY_SRGB_POWER_OFFSET = 0.055;
const float FACE_OVERLAY_SRGB_LINEAR_BREAKPOINT = 0.0031308;
const float FACE_OVERLAY_SRGB_DISPLAY_BREAKPOINT = 0.04045;
const float FACE_OVERLAY_SKIN_EPSILON = 0.0001;

vec3 to_display_rgb(vec3 color) {
	vec3 low = FACE_OVERLAY_SRGB_LINEAR_SCALE * color;
	float inverse_gamma = 1.0 / FACE_OVERLAY_SRGB_GAMMA;
	vec3 exponent = vec3(inverse_gamma);
	vec3 powered = pow(color, exponent);
	vec3 high = FACE_OVERLAY_SRGB_POWER_SCALE * powered - FACE_OVERLAY_SRGB_POWER_OFFSET;
	vec3 threshold = vec3(FACE_OVERLAY_SRGB_LINEAR_BREAKPOINT);
	vec3 selection = step(threshold, color);
	return mix(low, high, selection);
}

vec3 to_linear_rgb(vec3 color) {
	vec3 low = color / FACE_OVERLAY_SRGB_LINEAR_SCALE;
	vec3 corrected = (color + FACE_OVERLAY_SRGB_POWER_OFFSET) / FACE_OVERLAY_SRGB_POWER_SCALE;
	vec3 exponent = vec3(FACE_OVERLAY_SRGB_GAMMA);
	vec3 high = pow(corrected, exponent);
	vec3 threshold = vec3(FACE_OVERLAY_SRGB_DISPLAY_BREAKPOINT);
	vec3 selection = step(threshold, color);
	return mix(low, high, selection);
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
	// AA2 blends in display RGB. Convert the composed result rather than
	// blending the source in Forward+'s linear framebuffer (same as body hair).
	vec3 sampled_skin = textureLod(skin_buffer, SCREEN_UV, 0.0).rgb;
	vec3 skin = max(sampled_skin, minimum_rgb);
	vec3 display_skin = OUTPUT_IS_SRGB ? skin : to_display_rgb(skin);
	vec3 result = mix(display_skin, rgb, alpha);
	result = OUTPUT_IS_SRGB ? result : to_linear_rgb(result);
	vec3 minimum_skin = vec3(FACE_OVERLAY_SKIN_EPSILON);
	vec3 skin_denominator = max(skin, minimum_skin);
	vec3 reduction = (skin - result) / skin_denominator;
	float green_blue_reduction = max(reduction.g, reduction.b);
	float maximum_reduction = max(reduction.r, green_blue_reduction);
	alpha = max(alpha, maximum_reduction);
	vec3 premultiplied_source = result - skin * (1.0 - alpha);
	ALBEDO = max(premultiplied_source, minimum_rgb);
	ALPHA = alpha;
}
