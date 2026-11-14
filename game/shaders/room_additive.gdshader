shader_type spatial;
render_mode unshaded, cull_front;

uniform sampler2D room_texture : filter_linear_mipmap, repeat_enable;
uniform sampler2D light_overlay : filter_nearest, repeat_disable;

const float ROOM_ADDITIVE_SRGB_LINEAR_SCALE = 12.92;
const float ROOM_ADDITIVE_SRGB_POWER_OFFSET = 0.055;
const float ROOM_ADDITIVE_SRGB_POWER_SCALE = 1.055;
const float ROOM_ADDITIVE_SRGB_GAMMA = 2.4;
const float ROOM_ADDITIVE_SRGB_DISPLAY_BREAKPOINT = 0.04045;

vec3 srgb_to_linear(vec3 color) {
	vec3 low = color / ROOM_ADDITIVE_SRGB_LINEAR_SCALE;
	vec3 corrected = (color + ROOM_ADDITIVE_SRGB_POWER_OFFSET) / ROOM_ADDITIVE_SRGB_POWER_SCALE;
	vec3 exponent = vec3(ROOM_ADDITIVE_SRGB_GAMMA);
	vec3 high = pow(corrected, exponent);
	vec3 threshold = vec3(ROOM_ADDITIVE_SRGB_DISPLAY_BREAKPOINT);
	vec3 selection = step(threshold, color);
	return mix(low, high, selection);
}

void fragment() {
	// The original adds both textures in the display color space.
	vec3 room_rgb = texture(room_texture, UV).rgb;
	vec3 overlay_rgb = texture(light_overlay, SCREEN_UV).rgb;
	vec3 additive_source = room_rgb + overlay_rgb;
	vec3 maximum_rgb = vec3(1.0);
	vec3 lit = min(additive_source, maximum_rgb);
	ALBEDO = OUTPUT_IS_SRGB ? lit : srgb_to_linear(lit);
}
