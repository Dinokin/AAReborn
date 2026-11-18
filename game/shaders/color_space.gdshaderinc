const float SRGB_LINEAR_SCALE = 12.92;
const float SRGB_POWER_SCALE = 1.055;
const float SRGB_GAMMA = 2.4;
const float SRGB_POWER_OFFSET = 0.055;
const float SRGB_LINEAR_BREAKPOINT = 0.0031308;
const float SRGB_DISPLAY_BREAKPOINT = 0.04045;

vec3 linear_to_srgb(vec3 color) {
	vec3 low = SRGB_LINEAR_SCALE * color;
	float inverse_gamma = 1.0 / SRGB_GAMMA;
	vec3 exponent = vec3(inverse_gamma);
	vec3 powered = pow(color, exponent);
	vec3 high = SRGB_POWER_SCALE * powered - SRGB_POWER_OFFSET;
	vec3 threshold = vec3(SRGB_LINEAR_BREAKPOINT);
	vec3 selection = step(threshold, color);
	return mix(low, high, selection);
}

vec3 srgb_to_linear(vec3 color) {
	vec3 low = color / SRGB_LINEAR_SCALE;
	vec3 corrected = (color + SRGB_POWER_OFFSET) / SRGB_POWER_SCALE;
	vec3 exponent = vec3(SRGB_GAMMA);
	vec3 high = pow(corrected, exponent);
	vec3 threshold = vec3(SRGB_DISPLAY_BREAKPOINT);
	vec3 selection = step(threshold, color);
	return mix(low, high, selection);
}
