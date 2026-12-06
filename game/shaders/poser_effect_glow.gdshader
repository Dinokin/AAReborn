shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, unshaded;

#include "res://game/shaders/poser_effect_motion.gdshaderinc"
#include "res://game/shaders/poser_effect_noise.gdshaderinc"
#include "res://game/shaders/poser_effect_depth.gdshaderinc"

uniform float glow_brightness = 1.0;

void fragment() {
	vec2 point = UV * 2.0 - 1.0;
	float radius = length(point);
	float opacity;
	vec3 radiance;
	if (kind == FIRE && variation.z <= 0.84) {
		// Broader, white-hot roots rise into thin turbulent tongues.
		float up = 1.0 - UV.y;
		vec2 domain = vec2(point.x * 1.7, up * 2.2 - motion_time * 1.7) + variation.xy * 36.0;
		float curl = smooth_noise(domain);
		float wrinkle = smooth_noise(domain * 2.23 + curl);
		float bend = (curl - 0.5) * (0.16 + up * 0.83);
		float width = (1.0 - up * 0.86) * (0.55 + 0.65 * wrinkle);
		float edge = (width - abs(point.x + bend)) / max(width, 0.01);
		opacity = smoothstep(-0.04, 0.49, edge) * smoothstep(0.0, 0.22, up) * smoothstep(0.0, 0.31, 1.0 - up) * 0.87;
		opacity *= (1.0 - smoothstep(0.82, 1.0, abs(point.x))) * contact_fade(SCREEN_UV, INV_PROJECTION_MATRIX, VERTEX.z, depth_scale * max(0.02, particle_size * 0.24));
		float core = clamp(edge * (1.0 - up * 0.80) * (1.0 - age * 0.77), 0.0, 1.0);
		vec3 ember = tint.rgb * vec3(1.0, 0.30, 0.16);
		radiance = mix(ember, tint.rgb * 1.9, smoothstep(0.0, 0.55, core));
		radiance = mix(radiance, vec3(2.0, 1.65, 0.93), smoothstep(0.43, 0.92, core) * 0.85);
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
