shader_type canvas_item;
render_mode unshaded, blend_mix;

#include "res://game/shaders/ui/sgsr1.gdshaderinc"

uniform bool use_gsr;
varying vec4 modulation;

void vertex() {
	modulation = COLOR;
}

void fragment() {
	vec4 model = use_gsr ? gsr_upscale(TEXTURE, UV) : texture(TEXTURE, UV);
	if (model.a == 0.0) {
		discard;
	}
	if (model.a < 1.0) {
		model.rgb = clamp(model.rgb / model.a, vec3(0.0), vec3(1.0));
	}
	COLOR = model * modulation;
}
