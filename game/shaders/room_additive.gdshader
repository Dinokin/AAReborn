shader_type spatial;
render_mode unshaded, cull_front;

uniform sampler2D room_texture : filter_linear_mipmap, repeat_enable;
uniform sampler2D light_overlay : filter_nearest, repeat_disable;

#include "res://game/shaders/color_space.gdshaderinc"

void fragment() {
	// The original adds both textures in the display color space.
	vec3 room_rgb = texture(room_texture, UV).rgb;
	vec3 overlay_rgb = texture(light_overlay, SCREEN_UV).rgb;
	vec3 additive_source = room_rgb + overlay_rgb;
	vec3 maximum_rgb = vec3(1.0);
	vec3 lit = min(additive_source, maximum_rgb);
	ALBEDO = OUTPUT_IS_SRGB ? lit : srgb_to_linear(lit);
}
