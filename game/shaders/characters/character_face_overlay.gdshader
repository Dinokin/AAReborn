shader_type spatial;
#ifdef CHARACTER_STAGE_LIGHTING
const vec2 poser_response = vec2(0.45, 0.0);
#include "res://game/shaders/characters/poser_character_lighting.gdshaderinc"
render_mode blend_mix, depth_draw_never, cull_disabled;
#else
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, fog_disabled, shadows_disabled;
#endif

// The source face atlas supplies both the blush and cheek-line masks.
// The native cheek materials are white with saturated ambient illumination.
uniform sampler2D decal : hint_default_white, filter_linear, repeat_enable;
uniform vec3 diffuse = vec3(1.0);
uniform float opacity : hint_range(0.0, 1.0) = 0.0;
uniform bool two_sided = false;
uniform float alpha_cutoff = 0.0;
uniform bool coplanar_blush = false;

const float BLUSH_DEPTH_CLIP_SCALE = 0.999998;

void vertex() {
	Z_CLIP_SCALE = coplanar_blush ? BLUSH_DEPTH_CLIP_SCALE : 1.0;
}

void fragment() {
	vec4 pixel = texture(decal, UV);
	float alpha = pixel.a * opacity;
	if ((!two_sided && FRONT_FACING) || alpha <= 0.0 || alpha < alpha_cutoff) {
		discard;
	}
	vec3 tinted_rgb = pixel.rgb * diffuse;
	vec3 minimum_rgb = vec3(0.0);
	vec3 maximum_rgb = vec3(1.0);
#ifdef CHARACTER_STAGE_LIGHTING
	if (!FRONT_FACING) {
		NORMAL = -NORMAL;
	}
	SPECULAR = poser_response.y;
	EMISSION = poser_surface(clamp(tinted_rgb, minimum_rgb, maximum_rgb), POSER_FACING, ALBEDO, IRRADIANCE);
#else
	ALBEDO = clamp(tinted_rgb, minimum_rgb, maximum_rgb);
#endif
	ALPHA = alpha;
}
