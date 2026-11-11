render_mode unshaded, fog_disabled, cull_back;

uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform vec4 edge_color : source_color;
uniform vec2 edge_limits;
uniform float edge_rate;
uniform float alpha_cutoff;

const float OUTLINE_WIDTH_SCALE = 1.6;

void vertex() {
	vec4 p = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	vec4 n = MODELVIEW_MATRIX * vec4(NORMAL, 0.0);
#ifdef CHARACTER_NATIVE_TORSO_OUTLINE
	// Native VS3 EdgeZ_B applies both limits, even when the authored rate is zero.
	// Undo the model reader's 0.5 rate multiplier for this pass.
	float width = min(max(abs(p.z) * (edge_rate * 2.0), edge_limits.x), edge_limits.y);
#else
	float width = clamp(abs(p.z) * edge_rate, edge_limits.x, edge_limits.y);
#endif
	POSITION = IN_SHADOW_PASS ? vec4(0.0, 0.0, 0.0, 1.0)
		: PROJECTION_MATRIX * (p + width * OUTLINE_WIDTH_SCALE * n);
}

void fragment() {
	if (texture(decal, UV).a < alpha_cutoff) {
		discard;
	}
	ALBEDO = edge_color.rgb;
}
