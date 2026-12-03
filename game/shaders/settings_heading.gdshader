shader_type canvas_item;

const vec3 TOP_TINT = vec3(194.0, 230.0, 255.0) / 255.0;
const vec3 BOTTOM_TINT = vec3(241.0, 249.0, 255.0) / 255.0;
const float CAPITAL_TOP = 10.0;
const float CAPITAL_HEIGHT = 20.0;

varying float label_y;

void vertex() {
	label_y = VERTEX.y;
}

void fragment() {
	float gradient = clamp((label_y - CAPITAL_TOP) / CAPITAL_HEIGHT, 0.0, 1.0);
	COLOR.rgb *= mix(TOP_TINT, BOTTOM_TINT, gradient);
}
