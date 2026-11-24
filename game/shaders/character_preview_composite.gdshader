shader_type canvas_item;
render_mode unshaded, blend_mix;

#include "res://game/shaders/color_space.gdshaderinc"

uniform bool linear_canvas = false;

varying vec4 modulation;

void vertex() {
	modulation = COLOR;
}

void fragment() {
	vec4 model = texture(TEXTURE, UV);
	if (model.a > 0.0 && model.a < 1.0) {
		model.rgb = clamp(model.rgb / model.a, vec3(0.0), vec3(1.0));
	}
	if (linear_canvas) {
		model.rgb = srgb_to_linear(clamp(model.rgb, vec3(0.0), vec3(1.0)));
	}
	COLOR = model * modulation;
}
