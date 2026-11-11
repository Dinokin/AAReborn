uniform bool use_character_contact_shadow = false;
uniform sampler2D character_shadow_map : filter_nearest, repeat_disable;
uniform sampler3D character_shadow_jitter : filter_nearest, repeat_enable;
uniform sampler2D character_shadow_joints : filter_nearest, repeat_disable;
uniform vec3 character_shadow_direction;
uniform vec3 character_shadow_up;
uniform vec3 character_shadow_right = vec3(1.0, 0.0, 0.0);

float character_shadow_neck(uint index) {
	return texelFetch(character_shadow_joints, ivec2(int(index), 0), 0).r;
}

float character_shadow_compare(vec3 packed_depth, float depth, float neck_receiver) {
	float blocker = packed_depth.r + packed_depth.g / 1024.0;
	float gap = depth - blocker;
	if (blocker >= 0.995 || gap <= 0.0) {
		return 0.0;
	}
	// The head can fill the missing jaw shadow only on the neck.
	if (packed_depth.b > 0.6) {
		return (1.0 - smoothstep(0.022, 0.035, gap)) * neck_receiver;
	}
	// The torso skin can block the light anywhere across the continuous chest and rib surface.
	// Ease in the closest depth comparisons so the transition does not form visible steps.
	return packed_depth.b > 0.25 ? smoothstep(0.0, 0.002, gap) * (1.0 - smoothstep(0.035, 0.045, gap)) : 0.0;
}

float character_shadow_tap(vec2 uv, vec2 center, float depth, vec2 slope, float neck_receiver) {
	if (any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) {
		return 0.0;
	}
	// Interpolate coverage. Interpolating depth and caster identity blends unrelated surfaces at creases.
	ivec2 map_size = textureSize(character_shadow_map, 0);
	vec2 pixel = uv * vec2(map_size) - 0.5;
	ivec2 base = ivec2(floor(pixel));
	vec2 fraction = fract(pixel);
	ivec2 lo = clamp(base, ivec2(0), map_size - 1);
	ivec2 hi = clamp(base + 1, ivec2(0), map_size - 1);
	// Compare with the receiver's depth at each texel, so its own slope does not cast bands onto it.
	vec2 center_texel = center * vec2(map_size) - 0.5;
	vec2 low_depth = slope * (vec2(lo) - center_texel) / vec2(map_size);
	vec2 high_depth = slope * (vec2(hi) - center_texel) / vec2(map_size);
	float top_left = character_shadow_compare(texelFetch(character_shadow_map, lo, 0).rgb,
		depth + low_depth.x + low_depth.y, neck_receiver);
	float top_right = character_shadow_compare(texelFetch(character_shadow_map, ivec2(hi.x, lo.y), 0).rgb,
		depth + high_depth.x + low_depth.y, neck_receiver);
	float bottom_left = character_shadow_compare(texelFetch(character_shadow_map, ivec2(lo.x, hi.y), 0).rgb,
		depth + low_depth.x + high_depth.y, neck_receiver);
	float bottom_right = character_shadow_compare(texelFetch(character_shadow_map, hi, 0).rgb,
		depth + high_depth.x + high_depth.y, neck_receiver);
	return mix(mix(top_left, top_right, fraction.x), mix(bottom_left, bottom_right, fraction.x), fraction.y);
}

float character_contact_shadow(vec3 world_position, vec3 surface_normal, vec2 pixel, float neck_weight) {
	float neck_receiver = smoothstep(0.08, 0.3, neck_weight);
	vec3 relative = world_position - vec3(0.0, 15.0, 0.0);
	vec2 uv = vec2(dot(relative, character_shadow_right), -dot(relative, character_shadow_up)) / 40.0 + 0.5;
	float depth = 0.5 - dot(relative, character_shadow_direction) / 40.0;
	if (depth < 0.003 || any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) {
		return 0.0;
	}
	float along_light = dot(surface_normal, character_shadow_direction);
	float denominator = (along_light < 0.0 ? -1.0 : 1.0) * max(abs(along_light), 0.0001);
	vec2 slope = vec2(dot(surface_normal, character_shadow_right), -dot(surface_normal, character_shadow_up)) / denominator;
	slope = clamp(slope, vec2(-2.0), vec2(2.0));
	float occlusion = 0.0;
	for (int i = 0; i < 32; i++) {
		vec3 coord = vec3(pixel / 32.0, (float(i) + 0.096) / 32.0);
		vec4 offset = textureLod(character_shadow_jitter, coord, 0.0) * 2.0 - 1.0;
		occlusion += character_shadow_tap(uv + offset.xy * 0.0015, uv, depth, slope, neck_receiver);
		occlusion += character_shadow_tap(uv + offset.zw * 0.0015, uv, depth, slope, neck_receiver);
		if (i == 3 && (occlusion == 0.0 || occlusion == 8.0)) {
			return occlusion / 8.0;
		}
	}
	return occlusion / 64.0;
}
