const int RAIN = 0;
const int FIRE = 1;
const int SPARKLES = 2;
const int SNOW = 3;
const int FIREFLIES = 4;
const int FOG_BANK = 5;
const int MIST = 6;
const int SMOKE = 7;

uniform int kind;
uniform int layout_seed;
uniform float elapsed;
uniform float motion_time;
uniform float motion_speed;
uniform float particle_size;
uniform float spread;
uniform float height;
uniform float wind;
uniform float lifetime;
uniform float pulse_rate;
uniform float flicker;
uniform vec4 tint : source_color = vec4(1.0);

varying flat vec4 variation;
varying flat float age;
varying flat float visibility;

// Integer mixing keeps the two representative firefly lights on their visible insects.
uint scramble(uint bits) {
	bits = (bits ^ (bits >> 16u)) * 0x7feb352du;
	bits = (bits ^ (bits >> 15u)) * 0x846ca68bu;
	return bits ^ (bits >> 16u);
}

float unit_random(uint bits) {
	return float(scramble(bits) >> 8u) / 16777216.0;
}

float pulse(float phase) {
	float swell = 0.5 + 0.5 * sin(phase);
	return 0.08 + 0.92 * swell * swell;
}

void vertex() {
	uint sequence = scramble(uint(INSTANCE_ID) ^ uint(layout_seed));
	variation = vec4(unit_random(sequence), unit_random(sequence + 1u),
		unit_random(sequence + 2u), unit_random(sequence + 3u));
	float phase = variation.w * TAU;
	float angle = variation.x * TAU;
	vec2 disk = vec2(cos(angle), sin(angle)) * sqrt(variation.y);
	vec3 center = vec3(0.0);
	vec2 dimensions = vec2(particle_size);
	vec3 axis = vec3(0.0, 1.0, 0.0);
	float roll = 0.0;
	visibility = 1.0;
	age = 0.0;
	if (kind == RAIN || kind == SNOW) {
		float fall = kind == RAIN ? mix(19.0, 28.0, variation.z) : mix(1.4, 2.7, variation.z);
		age = fract(variation.w + motion_time * fall / height);
		float horizontal = fract(variation.x + elapsed * wind / (2.0 * spread));
		center = vec3((horizontal * 2.0 - 1.0) * spread, (1.0 - age) * height, (variation.y * 2.0 - 1.0) * spread);
		visibility = smoothstep(0.0, 0.06, age) * smoothstep(0.0, 0.06, 1.0 - age);
		if (kind == RAIN) {
			axis = vec3(-wind, fall * motion_speed, 0.0);
			dimensions *= vec2(mix(0.65, 1.25, variation.z), mix(8.0, 15.0, variation.z));
		} else {
			center.xz += vec2(sin(motion_time * 0.85 + phase), cos(motion_time * 0.61 + angle)) * 0.6;
			dimensions *= mix(0.6, 1.5, variation.z);
			dimensions.x *= 0.68 + 0.32 * sin(motion_time * 1.8 + phase);
			roll = angle + motion_time * (variation.y - 0.5);
		}
	} else if (kind == FIRE) {
		bool ember = variation.z > 0.84;
		age = fract(variation.w + motion_time * mix(0.72, 1.28, variation.x) / (ember ? 2.0 : 1.3));
		vec2 excursion = disk * spread * (1.0 - age * 0.65);
		excursion += vec2(sin(phase + age * 5.2), cos(angle + age * 4.8)) * age * spread * 0.4;
		center = vec3(excursion.x, height * (ember ? age * 1.35 : 0.12 + 0.72 * age), excursion.y);
		visibility = smoothstep(0.0, 0.13, age) * smoothstep(0.0, 0.32, 1.0 - age);
		visibility *= mix(1.0, 0.83 + 0.17 * sin(elapsed * pulse_rate * TAU + phase), flicker);
		if (ember) {
			dimensions *= vec2(0.055, 0.09) * (1.0 - 0.55 * age);
		} else {
			dimensions *= vec2(mix(0.75, 1.2, variation.y) * (1.0 - 0.55 * age), 1.0);
			dimensions.y = height * mix(0.37, 0.59, variation.z) * (1.0 - age * 0.39);
			roll = (variation.x - 0.5) * 0.42;
		}
	} else if (kind == SPARKLES) {
		float cycle = elapsed / lifetime + variation.w;
		age = fract(cycle);
		uint birth = sequence + uint(floor(cycle)) * 5u;
		float azimuth = TAU * unit_random(birth + 4u);
		vec2 drift = vec2(cos(azimuth), sin(azimuth)) * sqrt(unit_random(birth + 5u)) * spread;
		center = vec3(drift.x, height * unit_random(birth + 6u) + (age - 0.5) * particle_size, drift.y);
		visibility = pow(max(sin(age * PI), 0.0), 2.5);
		dimensions *= mix(0.65, 1.6, variation.z) * (0.6 + 0.4 * visibility);
		roll = (variation.x - 0.5) * 0.65;
	} else if (kind == FIREFLIES) {
		vec2 wander = vec2(sin(motion_time * 0.64 + phase), cos(motion_time * 0.47 + angle)) * spread * 0.16;
		center = vec3(disk.x * spread + wander.x, height * (0.12 + 0.72 * variation.z + 0.1 * sin(motion_time * 0.71 + angle)), disk.y * spread + wander.y);
		visibility = pulse(elapsed * pulse_rate * TAU * (0.8 + variation.y * 0.4) + phase);
		dimensions *= mix(0.85, 1.3, variation.z);
	} else if (kind == SMOKE) {
		float seconds = mix(4.0, 7.0, variation.x);
		age = fract(variation.w + motion_time / seconds);
		vec2 curl = vec2(sin(phase + age * 4.8), cos(angle + age * 3.5)) * age * particle_size * 0.55;
		center = vec3(disk.x * spread + wind * seconds * age + curl.x, height * (0.07 + age), disk.y * spread + curl.y);
		dimensions *= (0.28 + age * 1.4) * mix(0.85, 1.3, variation.z);
		roll = angle + age * (variation.y - 0.5) * 1.8;
		visibility = smoothstep(0.0, 0.12, age) * smoothstep(0.0, 0.45, 1.0 - age);
	} else {
		float horizontal = fract(variation.x + elapsed * wind / (2.0 * spread));
		center = vec3((horizontal * 2.0 - 1.0) * spread, height * mix(0.23, 0.82, variation.z), (variation.y * 2.0 - 1.0) * spread);
		center.y += height * 0.07 * sin(phase + motion_time * 0.3);
		dimensions *= mix(0.82, 1.32, variation.w);
		dimensions.x *= kind == MIST ? 1.8 : 1.25;
		dimensions.y = min(dimensions.y, height * (kind == MIST ? 0.88 : 1.4));
		visibility = smoothstep(0.0, 0.15, horizontal) * smoothstep(0.0, 0.15, 1.0 - horizontal);
	}
	vec4 view_center = MODELVIEW_MATRIX * vec4(center, 1.0);
	vec2 projected_up = (MODELVIEW_MATRIX * vec4(axis, 0.0)).xy;
	vec2 up = dot(projected_up, projected_up) > 0.00001 ? normalize(projected_up) : vec2(0.0, 1.0);
	vec2 right = vec2(up.y, -up.x);
	vec2 extent = VERTEX.xy * dimensions * vec2(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz));
	extent = mat2(vec2(cos(roll), sin(roll)), vec2(-sin(roll), cos(roll))) * extent;
	VERTEX = view_center.xyz + vec3(right * extent.x + up * extent.y, 0.0);
	NORMAL = vec3(0.0, 0.0, 1.0);
}
