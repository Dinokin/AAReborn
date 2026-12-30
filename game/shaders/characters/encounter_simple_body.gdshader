shader_type spatial;
render_mode unshaded, fog_disabled, cull_disabled, depth_draw_never;

const int CULL_BACK = 0;
const int CULL_FRONT = 1;

// XX stencil references occupy 1 through 32. Blend overlapping body surfaces only once.
stencil_mode read, write, compare_not_equal, 255;
uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform sampler2D sharp_decal : hint_default_white, filter_linear, repeat_enable;
uniform vec4 simple_color;
uniform int cull_mode = 2; // BaseMaterial3D.CullMode.Disabled
uniform bool use_sharp_decal = false;
uniform float alpha_cutoff = 0.0;
uniform float material_alpha = 1.0;

void fragment() {
	if ((cull_mode == CULL_BACK && !FRONT_FACING) || (cull_mode == CULL_FRONT && FRONT_FACING)) {
		discard;
	}
	float alpha = (use_sharp_decal ? texture(sharp_decal, UV).a : texture(decal, UV).a) * material_alpha;
	if (alpha <= 0.0 || alpha < alpha_cutoff) {
		discard;
	}
	// DEVIATION: original composites a separate body target. Blend after ordered character draws so they cannot overwrite nearer body fragments.
	ALBEDO = simple_color.rgb;
	ALPHA = simple_color.a;
}
