render_mode unshaded, fog_disabled, cull_back;
#if defined(CHARACTER_STENCIL_READ) || defined(CHARACTER_ORDERED_DRAW)
render_mode depth_draw_always;
#endif

uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform vec4 edge_color;
uniform vec2 edge_limits;
uniform float edge_rate;
uniform float alpha_cutoff;
uniform bool outline_enabled = true;

const float OUTLINE_WIDTH_SCALE = 1.6;
const float CHARACTER_OUTLINE_NATIVE_RATE_SCALE = 2.0;

void vertex() {
	vec4 p = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	vec4 n = MODELVIEW_MATRIX * vec4(NORMAL, 0.0);
	float depth = abs(p.z);
#ifdef CHARACTER_NATIVE_TORSO_OUTLINE
	// Native VS3 EdgeZ_B applies both limits, even when the authored rate is zero.
	// Undo the model reader's 0.5 rate multiplier for this pass.
	float native_rate = edge_rate * CHARACTER_OUTLINE_NATIVE_RATE_SCALE;
	float requested_width = depth * native_rate;
	float limited_width = max(requested_width, edge_limits.x);
	float width = min(limited_width, edge_limits.y);
#else
	float requested_width = depth * edge_rate;
	float width = clamp(requested_width, edge_limits.x, edge_limits.y);
#endif
	POSITION = (IN_SHADOW_PASS || !outline_enabled) ? vec4(
		0.0,
		0.0,
		0.0,
		1.0)
		: PROJECTION_MATRIX * (p + width * OUTLINE_WIDTH_SCALE * n);
}

void fragment() {
#if defined(CHARACTER_STENCIL_READ) || defined(CHARACTER_ORDERED_DRAW)
	ALPHA = 1.0;
#endif
	if (alpha_cutoff > 0.0 && texture(decal, UV).a < alpha_cutoff)
		discard;
	ALBEDO = edge_color.rgb;
}
