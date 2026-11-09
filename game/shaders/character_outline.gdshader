shader_type spatial;
render_mode unshaded, fog_disabled, cull_back;

uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform vec4 edge_color : source_color;
uniform vec2 edge_limits;
uniform float edge_rate;
uniform float alpha_cutoff;

void vertex() {
	vec4 p = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	vec4 n = MODELVIEW_MATRIX * vec4(NORMAL, 0.0);
	float width = clamp(abs(p.z) * edge_rate, edge_limits.x, edge_limits.y);
	POSITION = IN_SHADOW_PASS ? vec4(0.0, 0.0, 0.0, 1.0)
		: PROJECTION_MATRIX * (p + width * n);
}

void fragment() {
	if (texture(decal, UV).a < alpha_cutoff) {
		discard;
	}
	ALBEDO = edge_color.rgb;
}
