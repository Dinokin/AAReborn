shader_type spatial;
render_mode unshaded, depth_test_disabled, depth_draw_never, cull_disabled, fog_disabled, blend_premul_alpha;

#include "res://game/shaders/color_space.gdshaderinc"

uniform sampler2D opaque_color : hint_screen_texture, filter_nearest, repeat_disable;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

void fragment() {
	// Encode the room and any opaque props before the ordered character draws blend.
	ALBEDO = linear_to_srgb(texture(opaque_color, SCREEN_UV).rgb);
	ALPHA = 1.0;
}
