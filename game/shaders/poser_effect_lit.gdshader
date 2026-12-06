shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, diffuse_lambert_wrap;

#include "res://game/shaders/poser_effect_motion.gdshaderinc"
#include "res://game/shaders/poser_effect_noise.gdshaderinc"
#include "res://game/shaders/poser_effect_depth.gdshaderinc"

void fragment() {
	vec2 point = UV * 2.0 - 1.0;
	float opacity;
	float shade = 1.0;
	float specular = 0.08;
	if (kind == RAIN) {
		float filament = max(0.0, 1.0 - abs(point.x));
		float taper = smoothstep(0.0, 0.85, 1.0 - abs(point.y));
		opacity = filament * taper * mix(0.45, 0.82, variation.z);
		specular = 0.9;
	} else if (kind == SNOW) {
		float radius = length(point);
		float angle = atan(point.y, point.x);
		float petals = 0.72 + 0.18 * cos(6.0 * angle);
		opacity = 1.0 - smoothstep(petals - 0.30, petals, radius);
		shade = 0.9 + 0.1 * (1.0 - radius);
	} else {
		float radius_squared = dot(point, point);
		if (radius_squared >= 1.0) {
			discard;
		}
		vec2 flow = vec2(variation.x, variation.y) * 41.0;
		flow += vec2(motion_time * 0.10, motion_time * 0.065);
		vec2 domain = point * (kind == MIST ? vec2(2.4, 0.65) : vec2(1.8)) + flow;
		float billows = smooth_noise(domain);
		float detail = smooth_noise(domain * 2.17 + billows * 1.55);
		float filigree = smooth_noise(domain * 4.36 + detail);
		float vapor = billows * 0.56 + detail * 0.30 + filigree * 0.14;
		float silhouette = 1.0 - radius_squared + (vapor - 0.57) * 1.5;
		float edge = (1.0 - smoothstep(0.62, 1.0, radius_squared)) * smoothstep(0.06, 0.94, silhouette);
		if (kind == SMOKE) {
			opacity = edge * (0.20 + 0.38 * vapor) * (1.0 - 0.4 * age);
			shade = 0.54 + 0.69 * vapor + 0.14 * (1.0 - UV.y);
		} else if (kind == MIST) {
			opacity = edge * smoothstep(0.18, 0.86, vapor) * 0.26;
		} else {
			opacity = edge * (0.085 + 0.21 * vapor);
			shade = 0.83 + 0.26 * vapor;
		}
		opacity *= contact_fade(SCREEN_UV, INV_PROJECTION_MATRIX, VERTEX.z, depth_scale * max(0.03, min(particle_size, height) * 0.37));
	}
	ALPHA = opacity * visibility * tint.a;
	ALBEDO = tint.rgb * shade;
	SPECULAR = specular;
	ROUGHNESS = kind == RAIN ? 0.22 : 0.93;
}
