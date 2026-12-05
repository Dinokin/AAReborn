shader_type spatial;
render_mode unshaded, fog_disabled, cull_disabled;

#include "res://game/shaders/color_space.gdshaderinc"

uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform sampler2D sharp_decal : hint_default_white, filter_linear, repeat_enable;
uniform bool use_sharp_decal = false;
uniform bool two_sided = false;
uniform bool discard_front_faces = true;
uniform bool skip_surface = false;
uniform float alpha_cutoff = 0.0;
uniform int caster_region = 0;

const float SHADOW_DEPTH_CAMERA_OFFSET = 0.1;
const float SHADOW_DEPTH_PROJECTION_SIZE = 40.0;
const float SHADOW_DEPTH_BIAS = 0.002;
const float SHADOW_DEPTH_PACK_SCALE = 255.0;
const float SHADOW_DEPTH_REGION_SCALE = 0.5;

void fragment() {
	if (skip_surface || (!two_sided && FRONT_FACING == discard_front_faces)) {
		discard;
	}
	if (alpha_cutoff > 0.0) {
		float alpha = use_sharp_decal ? texture(sharp_decal, UV).a : texture(decal, UV).a;
		if (alpha < alpha_cutoff) {
			discard;
		}
	}
	// Store the biased depth across two SDR color bytes.
	float normalized_depth = (-VERTEX.z - SHADOW_DEPTH_CAMERA_OFFSET) / SHADOW_DEPTH_PROJECTION_SIZE + SHADOW_DEPTH_BIAS;
	float depth = clamp(normalized_depth, 0.0, 1.0);
	float packed_depth = depth * SHADOW_DEPTH_PACK_SCALE;
	float coarse = floor(packed_depth) / SHADOW_DEPTH_PACK_SCALE;
	// Record which surface actually blocks the light along with its depth.
	float region = float(caster_region) * SHADOW_DEPTH_REGION_SCALE;
	float fine = fract(packed_depth);
	ALBEDO = srgb_to_linear(vec3(coarse, fine, region));
}
