shader_type spatial;
render_mode unshaded, depth_test_disabled, depth_draw_never, cull_disabled, fog_disabled;

#include "res://game/shaders/color_space.gdshaderinc"

uniform bool preserve_transparency;
uniform sampler2D opaque_color : hint_screen_texture, filter_nearest, repeat_disable;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

void fragment() {
	// Encode the room and any opaque props before the ordered character draws blend.
	vec4 opaque = texture(opaque_color, SCREEN_UV);
	if (preserve_transparency && opaque.a == 0.0)
		discard;
	ALBEDO = linear_to_srgb(opaque.rgb);
	ALPHA = 1.0;
}
