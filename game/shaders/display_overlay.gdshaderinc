#include "res://game/shaders/color_space.gdshaderinc"

const float SKIN_DENOMINATOR_MINIMUM = 0.0001;

vec4 premultiply_display_overlay(vec3 sampled_skin, vec3 overlay, float alpha, bool output_is_srgb) {
	// AA2 blends in display RGB. Convert the result back before Godot blends it.
	vec3 minimum_rgb = vec3(0.0);
	vec3 skin = max(sampled_skin, minimum_rgb);
	vec3 display_skin = output_is_srgb ? skin : linear_to_srgb(skin);
	vec3 result = mix(display_skin, overlay, alpha);
	result = output_is_srgb ? result : srgb_to_linear(result);

	// Raise alpha as needed to keep the reconstructed source nonnegative.
	vec3 skin_denominator = max(skin, vec3(SKIN_DENOMINATOR_MINIMUM));
	vec3 reduction = (skin - result) / skin_denominator;
	float maximum_reduction = max(reduction.r, max(reduction.g, reduction.b));
	float source_alpha = max(alpha, maximum_reduction);
	vec3 premultiplied_source = result - skin * (1.0 - source_alpha);
	return vec4(max(premultiplied_source, minimum_rgb), source_alpha);
}
