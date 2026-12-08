shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, unshaded, blend_premul_alpha;

#include "res://game/shaders/poser_billboard.gdshaderinc"
#include "res://game/shaders/poser_effect_sheet.gdshaderinc"

const int EMBERS = 8;
const int SPARKLER = 9;
const int FOUNTAIN = 10;
const int PEONY = 11;
const int RING = 12;
const int WILLOW = 13;
const float LAUNCH_FRACTION = 0.29;

uniform int kind;
uniform int layout_seed;
uniform int spark_count;
uniform int quads_per_spark;
uniform float motion_time;
uniform float particle_size;
uniform float spread;
uniform float height;
uniform float wind;
uniform float lifetime;
uniform float glow_brightness = 1.0;
uniform int shot_index;
uniform float shot_phase;
uniform vec4 tint : source_color = vec4(1.0);

varying flat float heat;
varying flat float opacity;
varying flat int shape;
varying float trail_fraction;
varying flat float shimmer;
varying flat float cinder_variant;
const int HEAD = 0;
const int TRAIL = 1;
const int FLASH = 2;
const int CINDER = 3;

vec4 sample_spark(uint index, uint generation) {
	uvec4 bits = (uvec4(0u, 1u, 2u, 3u) + index * 4u) ^ uvec4(uint(layout_seed) ^ (generation * 0x9e3779b9u));
	bits = (bits ^ (bits >> uvec4(16u))) * 0x7feb352du;
	bits = (bits ^ (bits >> uvec4(15u))) * 0x846ca68bu;
	return vec4((bits ^ (bits >> uvec4(16u))) >> uvec4(8u)) / 16777216.0;
}

vec3 spark_position(float age, vec3 direction, vec4 sample_values) {
	float arc = age * (1.55 - 0.55 * age);
	if (kind == EMBERS) {
		float swirl = TAU * (sample_values.z + age * mix(0.45, 0.82, sample_values.y));
		vec2 local = direction.xz * spread * sqrt(sample_values.z) * (0.48 + age * 0.5);
		local += vec2(sin(swirl), cos(swirl * 1.19)) * spread * (0.08 + 0.19 * age);
		return vec3(local.x + wind * lifetime * age, height * age * (0.78 + 0.22 * sample_values.w), local.y);
	}
	if (kind == SPARKLER) {
		vec3 position = direction * (spread * mix(0.55, 1.0, sample_values.z) * arc);
		position.y += height - spread * 0.35 * age * age;
		return position;
	}
	if (kind == FOUNTAIN) {
		vec3 position = direction * spread * arc * sqrt(sample_values.y);
		position.y = height * mix(0.34, 1.0, sample_values.z) * (4.0 * age * (1.0 - age));
		return position;
	}
	if (kind == WILLOW) {
		vec3 position = direction * (spread * mix(0.46, 1.14, sample_values.y) * (1.0 - exp(-3.7 * age)));
		position.y = height + spread * (sin(age * PI * 0.92) * mix(0.28, 1.08, sample_values.z) - 1.35 * age * age);
		return position;
	}
	float reach = 1.0 - exp(-3.2 * age);
	vec3 position = direction * spread * reach * (kind == RING ? 1.0 : mix(0.80, 1.08, sample_values.z));
	position.y += height - spread * age * age * (kind == RING ? 0.16 : 0.32);
	return position;
}

void vertex() {
	int spark = INSTANCE_ID / quads_per_spark;
	int piece = INSTANCE_ID % quads_per_spark;
	bool source = spark == spark_count;
	bool aerial = kind == PEONY || kind == RING || kind == WILLOW;
	vec4 initial = sample_spark(uint(spark), 0u);
	float clock = motion_time / lifetime + initial.w;
	vec4 sample_values = sample_spark(uint(spark), aerial ? uint(shot_index) : uint(floor(clock)));
	cinder_variant = floor(sample_values.z * 16.0);
	float phase = fract(clock);
	float azimuth = TAU * sample_values.x;
	float vertical = 2.0 * sample_values.y - 1.0;
	if (kind == PEONY) {
		vertical = 1.0 - 2.0 * (float(spark) + sample_values.y) / float(spark_count);
		azimuth = TAU * (float(spark) * 0.618034 + initial.z * 0.11 + sample_spark(0u, uint(shot_index)).x);
	}
	vec3 direction = vec3(cos(azimuth), 0.0, sin(azimuth));
	if (kind == SPARKLER || kind == PEONY) {
		float horizontal = sqrt(max(0.0, 1.0 - vertical * vertical));
		direction = vec3(direction.x * horizontal, vertical, direction.z * horizontal);
	} else if (kind == RING) {
		float rotation = sample_spark(0u, uint(shot_index)).w;
		float angle = TAU * ((float(spark) + 0.15 * (initial.x - 0.5)) / float(spark_count) + rotation);
		float tilt = 0.18 + 0.31 * rotation;
		direction = vec3(cos(angle), sin(angle) * cos(tilt), sin(angle) * sin(tilt));
	}
	float diameter = particle_size * mix(0.78, 1.32, sample_values.w);
	if (kind == EMBERS) {
		diameter *= 0.50 + 1.30 * pow(sample_values.y, 3.0);
	}
	float tail = kind == WILLOW ? 0.40 : (kind == SPARKLER ? 0.23 : 0.15);
	float lag = tail * float(max(0, piece - 1)) / float(max(1, quads_per_spark - 1));
	float step_back = tail / float(max(1, quads_per_spark - 1));
	if (aerial) {
		phase = clamp((shot_phase - LAUNCH_FRACTION) / (1.0 - LAUNCH_FRACTION), 0.0, 1.0);
	}
	float newest = max(0.0, phase - lag);
	float oldest = max(0.0, newest - step_back);
	vec3 front = vec3(0.0);
	vec3 back = vec3(0.0);
	shape = piece == 0 ? HEAD : TRAIL;
	trail_fraction = 0.0;
	shimmer = TAU * initial.w + phase * 11.0;
	heat = 1.0 - smoothstep(0.22, 0.97, phase);
	opacity = (1.0 - smoothstep(mix(0.60, 0.83, sample_values.w), 1.0, phase)) * (0.81 + 0.19 * cos(phase * 41.0 + azimuth));
	if (aerial && shot_phase < LAUNCH_FRACTION) {
		// A single bright shell and its wake precede each bloom.
		float launch = shot_phase / LAUNCH_FRACTION;
		float lead = max(0.0, launch - lag);
		float wake = max(0.0, lead - step_back);
		front.y = height * lead * (1.6 - 0.6 * lead);
		back.y = height * wake * (1.6 - 0.6 * wake);
		opacity = spark == 0 ? 0.95 : 0.0;
		heat = 0.8;
	} else if (source) {
		shape = FLASH;
		heat = 1.0;
		front.y = kind == FOUNTAIN ? particle_size : height;
		if (aerial) {
			opacity = max(0.0, 1.0 - phase * 6.7);
			diameter = min(spread, particle_size * 12.0) * (0.9 + phase * 4.0);
		} else {
			opacity = 0.8 + 0.13 * sin(motion_time * 41.0) + 0.07 * sin(motion_time * 67.0);
			diameter *= kind == SPARKLER ? 6.2 : 4.2;
		}
	} else {
		front = spark_position(newest, direction, sample_values);
		if (piece != 0) {
			back = spark_position(oldest, direction, sample_values);
		}
		if (kind == EMBERS) {
			shape = CINDER;
			opacity *= smoothstep(0.0, 0.08, phase);
			heat *= mix(0.35, 1.0, initial.y);
		}
	}
	if (shape == TRAIL) {
		trail_fraction = (float(piece - 1) + 0.5 - VERTEX.y) / float(quads_per_spark - 1);
		diameter *= mix(kind == SPARKLER ? 0.57 : 0.93, 0.10, trail_fraction);
	}
	mat3 to_view = mat3(MODELVIEW_MATRIX);
	vec3 leading = (MODELVIEW_MATRIX * vec4(front, 1.0)).xyz;
	if (shape == TRAIL) {
		vec3 trailing = (MODELVIEW_MATRIX * vec4(back, 1.0)).xyz;
		vec3 width = poser_billboard_offset(to_view, front - back, vec2(VERTEX.x * diameter, 0.0));
		VERTEX = mix(trailing, leading, VERTEX.y + 0.5) + width;
	} else {
		vec2 corner = VERTEX.xy * diameter;
		if (shape == CINDER) {
			corner *= vec2(0.51 + 0.40 * abs(sin(azimuth + phase * 7.0)), 0.92 + 0.91 * sample_values.w) * (1.0 - 0.37 * phase);
			float turn = azimuth + phase * 4.0;
			corner = mat2(vec2(cos(turn), sin(turn)), vec2(-sin(turn), cos(turn))) * corner;
		} else if (shape == HEAD) {
			corner *= kind == SPARKLER ? 1.65 : 2.0;
		}
		VERTEX = leading + poser_billboard_offset(to_view, transpose(to_view)[1], corner);
	}
	if (opacity <= 0.0) {
		VERTEX = leading;
	}
}

void fragment() {
	vec2 point = UV * 2.0 - 1.0;
	float mask;
	float core;
	if (shape == TRAIL) {
		core = exp(-point.x * point.x * 13.0);
		mask = (1.0 - smoothstep(0.25, 1.0, abs(point.x))) * 0.68 + 0.32 * core;
		float tail_fade = 1.0 - trail_fraction;
		mask *= tail_fade * tail_fade;
		if (kind == WILLOW || kind == FOUNTAIN) {
			float glitter = sin(shimmer + trail_fraction * 66.0) * sin(1.7 * shimmer + trail_fraction * 39.0);
			mask *= mix(0.35, 1.0, smoothstep(-0.62, 0.45, glitter + 0.6 * tail_fade));
		}
	} else if (shape == CINDER) {
		vec4 cinder = effect_frame(UV, cinder_variant);
		core = cinder.r * cinder.r;
		mask = cinder.a;
	} else {
		float distance_squared = dot(point, point);
		core = exp(-distance_squared * 14.0);
		mask = core + exp(-distance_squared * 4.0) * 0.29;
		if (shape == FLASH) {
			mask += exp(-min(abs(point.x), abs(point.y)) * 31.0) * pow(max(0.0, 1.0 - sqrt(distance_squared)), 2.0);
		}
		mask *= 1.0 - smoothstep(0.72, 1.0, distance_squared);
	}
	vec3 cooling = kind == EMBERS || kind == WILLOW ? tint.rgb * vec3(0.94, 0.42, 0.14) : tint.rgb * 0.73;
	float warmth = heat * (1.0 - trail_fraction);
	vec3 color = mix(cooling, tint.rgb, warmth);
	color = mix(color, vec3(1.0, 0.97, 0.9), warmth * warmth * core * (shape == FLASH ? 0.95 : (kind == EMBERS ? 0.14 : 0.52)));
	float coverage = min(1.0, mask * opacity) * tint.a * min(1.0, glow_brightness);
	if (shape == CINDER) {
		color *= 0.045 + 1.4 * core;
	}
	ALBEDO = color * (1.1 + 0.9 * core) * max(1.0, glow_brightness) * coverage;
	// Sparks add light; a charred chip also obscures the background behind its silhouette.
	ALPHA = shape == CINDER ? coverage : 0.0;
}
