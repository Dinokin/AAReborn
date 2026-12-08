shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, unshaded;

#include "res://game/shaders/poser_effect_motion.gdshaderinc"
#include "res://game/shaders/poser_effect_sheet.gdshaderinc"
#include "res://game/shaders/poser_effect_depth.gdshaderinc"

uniform float glow_brightness = 1.0;

void fragment() {
	vec2 point = UV * 2.0 - 1.0;
	float radius = length(point);
	float opacity;
	vec3 radiance;
	if (kind == FIRE && variation.z <= 0.84) {
		vec2 uv = vec2(variation.y < 0.5 ? 1.0 - UV.x : UV.x, UV.y);
		vec4 flame = animated_effect_frame(uv, fract(variation.z + age * 1.35) * 16.0);
		float core = flame.g * (1.0 - age * 0.32);
		radiance = mix(tint.rgb * vec3(1.0, 0.24, 0.09), tint.rgb * 1.9, core);
		radiance = mix(radiance, vec3(2.0, 1.63, 0.85), smoothstep(0.64, 0.97, core) * 0.92);
		opacity = flame.a * contact_fade(SCREEN_UV, INV_PROJECTION_MATRIX, VERTEX.z, depth_scale * max(0.02, particle_size * 0.24));
		opacity *= smoothstep(0.02, 0.29, 1.0 - UV.y);
	} else {
		float core = exp(-radius * radius * 65.0);
		float halo = exp(-radius * radius * 6.0) * (1.0 - smoothstep(0.71, 1.0, radius));
		float rays = 0.0;
		if (kind == SPARKLES) {
			vec2 distance_to_axis = abs(point);
			rays = exp(-min(distance_to_axis.x, distance_to_axis.y) * 36.0)
				* pow(max(0.0, 1.0 - radius), 1.8) * 0.86;
		}
		opacity = clamp(core + rays + halo * 0.32, 0.0, 1.0);
		radiance = mix(tint.rgb * 1.48, mix(tint.rgb, vec3(1.0), 0.67) * 2.2, core);
	}
	ALBEDO = radiance * max(1.0, glow_brightness);
	ALPHA = opacity * visibility * tint.a * min(1.0, glow_brightness);
}
