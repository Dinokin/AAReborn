shader_type canvas_item;
render_mode blend_mul;

#include "button_color.gdshaderinc"

void fragment() {
	COLOR.rgb = vec3(1.0) - COLOR.rgb;
	COLOR.rgb = button_color(COLOR.rgb);
}
