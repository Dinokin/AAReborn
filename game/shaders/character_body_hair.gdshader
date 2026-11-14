shader_type spatial;
render_mode blend_premul_alpha, unshaded, fog_disabled, cull_disabled, depth_draw_always;

uniform sampler2D skin_buffer : hint_screen_texture, filter_nearest, repeat_disable;
uniform sampler2D hair_mask : hint_default_transparent, filter_linear_mipmap, repeat_enable;
uniform sampler2D sharp_hair_mask : hint_default_transparent, filter_linear, repeat_enable;
uniform bool use_sharp_hair_mask = false;
uniform vec4 card_tint = vec4(1.0);
uniform bool two_sided = false;

const float BODY_HAIR_SRGB_LINEAR_SCALE = 12.92;
const float BODY_HAIR_SRGB_POWER_SCALE = 1.055;
const float BODY_HAIR_SRGB_GAMMA = 2.4;
const float BODY_HAIR_SRGB_POWER_OFFSET = 0.055;
const float BODY_HAIR_SRGB_LINEAR_BREAKPOINT = 0.0031308;
const float BODY_HAIR_SRGB_DISPLAY_BREAKPOINT = 0.04045;
const float BODY_HAIR_SKIN_EPSILON = 0.0001;

vec3 to_display_rgb(vec3 color) {
	vec3 low = BODY_HAIR_SRGB_LINEAR_SCALE * color;
	float inverse_gamma = 1.0 / BODY_HAIR_SRGB_GAMMA;
	vec3 exponent = vec3(inverse_gamma);
	vec3 powered = pow(color, exponent);
	vec3 high = BODY_HAIR_SRGB_POWER_SCALE * powered - BODY_HAIR_SRGB_POWER_OFFSET;
	vec3 threshold = vec3(BODY_HAIR_SRGB_LINEAR_BREAKPOINT);
	vec3 selection = step(threshold, color);
	return mix(low, high, selection);
}

vec3 to_linear_rgb(vec3 color) {
	vec3 low = color / BODY_HAIR_SRGB_LINEAR_SCALE;
	vec3 corrected = (color + BODY_HAIR_SRGB_POWER_OFFSET) / BODY_HAIR_SRGB_POWER_SCALE;
	vec3 exponent = vec3(BODY_HAIR_SRGB_GAMMA);
	vec3 high = pow(corrected, exponent);
	vec3 threshold = vec3(BODY_HAIR_SRGB_DISPLAY_BREAKPOINT);
	vec3 selection = step(threshold, color);
	return mix(low, high, selection);
}

void fragment() {
	vec4 mask = use_sharp_hair_mask ? texture(sharp_hair_mask, UV) : texture(hair_mask, UV);
	vec4 tinted_mask = mask * card_tint;
	vec4 minimum_color = vec4(0.0);
	vec4 maximum_color = vec4(1.0);
	vec4 hair = clamp(tinted_mask, minimum_color, maximum_color);
	if ((!two_sided && FRONT_FACING) || hair.a <= 0.0) {
		discard;
	}
	// The original alpha-blends the tinted mask over the lit skin in display RGB.
	vec3 sampled_skin = textureLod(skin_buffer, SCREEN_UV, 0.0).rgb;
	vec3 minimum_rgb = vec3(0.0);
	vec3 skin = max(sampled_skin, minimum_rgb);
	vec3 display_skin = OUTPUT_IS_SRGB ? skin : to_display_rgb(skin);
	vec3 result = mix(display_skin, hair.rgb, hair.a);
	result = OUTPUT_IS_SRGB ? result : to_linear_rgb(result);

	// Leave room for the other hair surface to blend over this one. Choose an
	// alpha that keeps the premultiplied source nonnegative in linear space.
	vec3 minimum_skin = vec3(BODY_HAIR_SKIN_EPSILON);
	vec3 skin_denominator = max(skin, minimum_skin);
	vec3 reduction = (skin - result) / skin_denominator;
	float green_blue_reduction = max(reduction.g, reduction.b);
	float maximum_reduction = max(reduction.r, green_blue_reduction);
	float alpha = max(hair.a, maximum_reduction);
	vec3 premultiplied_source = result - skin * (1.0 - alpha);
	ALBEDO = max(premultiplied_source, minimum_rgb);
	ALPHA = alpha;
}
