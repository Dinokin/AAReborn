shader_type spatial;
render_mode unshaded, cull_front;

#include "res://game/shaders/color_space.gdshaderinc"

instance uniform bool room_display_rgb = false;
uniform sampler2D room_texture : source_color, hint_default_white, filter_linear_mipmap, repeat_enable;
uniform vec4 room_color : source_color = vec4(1.0);
uniform float alpha_cutoff = 0.0;

void fragment() {
	vec4 texel = texture(room_texture, UV);
	if (texel.a * room_color.a < alpha_cutoff)
		discard;
	vec3 linear_rgb = texel.rgb * room_color.rgb;
	ALBEDO = room_display_rgb ? linear_to_srgb(linear_rgb) : linear_rgb;
}
