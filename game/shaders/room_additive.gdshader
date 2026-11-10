shader_type spatial;
render_mode unshaded, cull_front;

uniform sampler2D room_texture : filter_linear_mipmap, repeat_enable;
uniform sampler2D light_overlay : filter_nearest, repeat_disable;

vec3 srgb_to_linear(vec3 color) {
	vec3 low = color / 12.92;
	vec3 high = pow((color + 0.055) / 1.055, vec3(2.4));
	return mix(low, high, step(vec3(0.04045), color));
}

void fragment() {
	// The original adds both textures in the display color space.
	vec3 lit = min(texture(room_texture, UV).rgb + texture(light_overlay, SCREEN_UV).rgb, vec3(1.0));
	ALBEDO = OUTPUT_IS_SRGB ? lit : srgb_to_linear(lit);
}
