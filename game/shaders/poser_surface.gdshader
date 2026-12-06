shader_type spatial;
render_mode cull_back, specular_schlick_ggx;

uniform int kind;
uniform vec4 tint : source_color;
uniform float coverage;
uniform float reflection_strength;
uniform float ripple_strength;
uniform float ripple_scale;
uniform float ripple_phase;
uniform bool has_deposit;
uniform sampler2D deposited : filter_linear, repeat_disable;
uniform bool use_scene;
uniform sampler2D reflected_scene : filter_linear, repeat_disable;
uniform vec3 mirror_axes;
varying vec2 surface_distance;

float grain(vec2 p) {
	vec3 p3 = fract(p.xyx * vec3(.1031, .1030, .0973));
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

float noise_at(vec2 p) {
	vec2 cell = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(grain(cell), grain(cell + vec2(1,0)), f.x),
		mix(grain(cell + vec2(0,1)), grain(cell + vec2(1)), f.x), f.y);
}

void vertex() {
	surface_distance = VERTEX.xz * vec2(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[2].xyz));
}

void fragment() {
	vec2 patch = UV - .5;
	float amount = coverage;
	if (has_deposit) {
		amount = min(1.0, amount + texture(deposited, UV).r);
	}
	float low = noise_at(UV * 6.3) * .67 + noise_at(UV * 17.1) * .33;
	float detail = noise_at(surface_distance * 5.);
	float feather = max(.012, fwidth(low));
	float wet = smoothstep(low - feather, low + feather, amount * 1.18 - .09);
	float edge = kind == 0 ? 1. : 1. - smoothstep(.77, .99, length(patch * 2.) + .22 * (low - .5));
	float mask = wet * edge * step(.001, amount);
	if (mask < .008) {
		discard;
	}
	if (kind <= 1) {
		vec2 wave = surface_distance * ripple_scale;
		vec2 slope = vec2(sin(dot(wave, vec2(1.43, .64)) + ripple_phase * 1.9) +
			.38 * sin(dot(wave, vec2(2.89, -.95)) - ripple_phase * 2.7),
			.71 * cos(dot(wave, vec2(.46, 1.76)) - ripple_phase * 1.3));
		slope *= ripple_strength;
		NORMAL = normalize(NORMAL + .14 * (TANGENT * slope.x + BINORMAL * slope.y));
		float fresnel = pow(1. - clamp(dot(NORMAL, VIEW), 0., 1.), 3.);
		float reflectivity = reflection_strength * mix(.43, .95, fresnel);
		ALBEDO = tint.rgb * (1. - reflectivity);
		SPECULAR = use_scene ? 0. : reflection_strength;
		METALLIC = use_scene ? 0. : reflection_strength * .7;
		ROUGHNESS = .055;
		if (use_scene) {
			vec2 mirror_uv = vec2(.5 + dot(mirror_axes.xy, patch), .5 - mirror_axes.z * patch.y);
			EMISSION = texture(reflected_scene, mirror_uv + slope * .016).rgb * reflectivity;
		}
		ALPHA = mask * (kind == 0 ? .9 : .76);
	} else if (kind == 2) {
		ALBEDO = tint.rgb * mix(.84, 1.07, detail);
		ROUGHNESS = .91;
		SPECULAR = .2;
		ALPHA = mask;
	} else {
		float frost = smoothstep(.42, .8, .66 * low + .34 * detail);
		ALBEDO = mix(tint.rgb * .73, vec3(.88, .94, .98), frost * .64);
		ROUGHNESS = mix(.09, .52, frost);
		METALLIC = .12;
		SPECULAR = .92;
		ALPHA = mask * mix(.57, .94, frost);
	}
}
