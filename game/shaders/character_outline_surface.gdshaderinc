#ifdef CHARACTER_STAGE_LIGHTING
const vec2 poser_response = vec2(0.8, 0.0);
#include "res://game/shaders/poser_character_lighting.gdshaderinc"
render_mode cull_back;
#else
render_mode unshaded, fog_disabled, cull_back;
#endif
#if defined(CHARACTER_STENCIL_READ) || defined(CHARACTER_ORDERED_DRAW)
render_mode depth_draw_always;
#endif

uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform vec4 edge_color;
uniform vec2 edge_limits;
uniform float edge_rate;
uniform float alpha_cutoff;
uniform bool outline_enabled = true;
instance uniform float deformed_outline_depth = 0.0;

const float OUTLINE_WIDTH_SCALE = 1.6;
const float CHARACTER_OUTLINE_NATIVE_RATE_SCALE = 2.0;
const float MIN_OUTLINE_WIDTH_PIXELS = 1.0;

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
	float extrusion = width * OUTLINE_WIDTH_SCALE;
	if (extrusion > 0.0) {
		// DEVIATION: original stopped at the model's width limits; now applies a screen-space minimum. Reason: thin outlines break up at a distance.
		float clip_w = PROJECTION_MATRIX[2].w * p.z + PROJECTION_MATRIX[3].w;
		float pixel_width = 2.0 * clip_w / (abs(PROJECTION_MATRIX[1].y) * VIEWPORT_SIZE.y);
#ifdef CHARACTER_STAGE_LIGHTING
		// Express the pixel minimum in model units before the Poser item's scale is applied.
		float normal_scale = length(n.xyz);
		if (normal_scale > 0.0)
			pixel_width /= normal_scale;
#endif
		extrusion = max(extrusion, MIN_OUTLINE_WIDTH_PIXELS * pixel_width);
	}
	vec4 expanded = PROJECTION_MATRIX * (p + extrusion * n);
	if (deformed_outline_depth > 0.0) {
		// Keep the expanded silhouette under adjacent cloth faces as the skirt deforms.
		float depth_bias = (extrusion + deformed_outline_depth) * length(n.xyz);
		vec4 biased_depth = PROJECTION_MATRIX * (p - vec4(0.0, 0.0, depth_bias, 0.0));
		expanded.z = biased_depth.z * expanded.w / biased_depth.w;
	}
	POSITION = (IN_SHADOW_PASS || !outline_enabled) ? vec4(
		0.0,
		0.0,
		0.0,
		1.0)
		: expanded;
}

void fragment() {
#if defined(CHARACTER_STENCIL_READ) || defined(CHARACTER_ORDERED_DRAW)
	ALPHA = 1.0;
#endif
	if (alpha_cutoff > 0.0 && texture(decal, UV).a < alpha_cutoff)
		discard;
#ifdef CHARACTER_STAGE_LIGHTING
	SPECULAR = poser_response.y;
	poser_surface(edge_color.rgb, ALBEDO, METALLIC, EMISSION);
#else
	ALBEDO = edge_color.rgb;
#endif
}
