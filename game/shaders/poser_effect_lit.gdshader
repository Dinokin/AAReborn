shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, diffuse_lambert_wrap;

#include "res://game/shaders/poser_effect_motion.gdshaderinc"
#include "res://game/shaders/poser_effect_noise.gdshaderinc"
#include "res://game/shaders/poser_effect_depth.gdshaderinc"
#include "res://game/shaders/poser_effect_sheet.gdshaderinc"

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
		vec4 flake = effect_frame(UV, floor(variation.w * 16.0));
		float distant = smoothstep(0.045, 0.17, max(fwidth(UV.x), fwidth(UV.y)));
		opacity = mix(flake.a, 1.0 - smoothstep(0.36, 0.79, length(point)), distant);
		shade = mix(0.71 + 0.35 * flake.g, 1.0, distant);
	} else {
		vec2 uv = vec2(variation.z < 0.5 ? 1.0 - UV.x : UV.x, UV.y);
		if (kind == SMOKE) {
			vec4 smoke = animated_effect_frame(uv, min(15.0, age * (13.0 + 2.0 * variation.y) + variation.x));
			opacity = smoke.a * (0.54 - 0.23 * age);
			shade = 0.55 + 0.66 * smoke.g;
		} else {
			vec2 flow = variation.xy * 41.0 + motion_time * vec2(0.10, 0.065);
			if (kind == MIST) {
				uv.y = mix(0.5, uv.y, 0.57);
			}
			float curl = smooth_noise(uv * vec2(3.7, 2.4) + flow) - 0.5;
			uv += uv * (1.0 - uv) * curl * vec2(0.62, 0.84);
			vec4 vapor = effect_frame(uv, floor(variation.w * 16.0));
			float edge = 1.0 - smoothstep(0.5, 1.0, dot(point, point));
			opacity = vapor.a * edge * (0.2 + 0.8 * vapor.g) * (kind == MIST ? 0.23 : 0.31);
			shade = 0.82 + 0.24 * vapor.g;
		}
		opacity *= contact_fade(SCREEN_UV, INV_PROJECTION_MATRIX, VERTEX.z, depth_scale * max(0.03, min(particle_size, height) * 0.37));
	}
	ALPHA = opacity * visibility * tint.a;
	ALBEDO = tint.rgb * shade;
	SPECULAR = specular;
	ROUGHNESS = kind == RAIN ? 0.22 : 0.93;
}
