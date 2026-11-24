shader_type spatial;
render_mode unshaded, fog_disabled, cull_disabled, depth_draw_never;

#include "res://game/shaders/color_space.gdshaderinc"

const int CULL_BACK = 0;
const int CULL_FRONT = 1;

uniform sampler2D scene_color : hint_screen_texture, filter_nearest, repeat_disable;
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
	// DEVIATION: original composites a separate body render target; now body fragments read the same scene color. Reason: Godot can blend the silhouette once without a separate camera.
	vec3 scene_rgb = linear_to_srgb(texture(scene_color, SCREEN_UV).rgb);
	ALBEDO = mix(scene_rgb, simple_color.rgb, simple_color.a);
	ALPHA = 1.0;
}
