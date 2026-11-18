shader_type spatial;
// Native tears have submesh flag0x06: SRCALPHA / ONE, with depth writes off.
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, fog_disabled, shadows_disabled;

uniform sampler2D decal : hint_default_white, filter_linear, repeat_enable;
uniform sampler2D skin_buffer : hint_screen_texture, filter_nearest, repeat_disable;
uniform vec3 diffuse = vec3(1.0);
uniform float opacity : hint_range(0.0, 1.0) = 1.0;
uniform bool two_sided = false;
uniform float alpha_cutoff = 0.0;

#include "res://game/shaders/color_space.gdshaderinc"

void fragment() {
	vec4 pixel = texture(decal, UV);
	float alpha = pixel.a * opacity;
	if ((!two_sided && FRONT_FACING) || alpha <= 0.0 || alpha < alpha_cutoff) {
		discard;
	}
	vec3 tinted_rgb = pixel.rgb * diffuse;
	vec3 minimum_rgb = vec3(0.0);
	vec3 maximum_rgb = vec3(1.0);
	vec3 rgb = clamp(tinted_rgb, minimum_rgb, maximum_rgb);
	vec3 sampled_skin = textureLod(skin_buffer, SCREEN_UV, 0.0).rgb;
	vec3 skin = max(sampled_skin, minimum_rgb);
	vec3 display_skin = OUTPUT_IS_SRGB ? skin : linear_to_srgb(skin);
	vec3 additive_source = display_skin + rgb * alpha;
	vec3 result = min(additive_source, maximum_rgb);
	result = OUTPUT_IS_SRGB ? result : srgb_to_linear(result);
	vec3 source = result - skin;
	ALBEDO = max(source, minimum_rgb);
	ALPHA = 1.0;
}
