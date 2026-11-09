shader_type canvas_item;
render_mode blend_mul;

void fragment() {
	COLOR.rgb = vec3(1.0) - COLOR.rgb;
}
