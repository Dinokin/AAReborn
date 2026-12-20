uniform bool use_character_contact_shadow = false;
// AA2's R32F shadow pass filters depth before comparison. The packed RG depth decodes linearly.
uniform sampler2D character_shadow_map : filter_linear, repeat_disable;
uniform sampler3D character_shadow_jitter : filter_nearest, repeat_enable;
uniform sampler2D character_shadow_joints : filter_nearest, repeat_disable;
uniform vec3 character_shadow_direction;
uniform vec3 character_shadow_up;
uniform vec3 character_shadow_right = vec3(1.0, 0.0, 0.0);
uniform float filtered_shadow_radius;

const float CONTACT_SHADOW_DEPTH_PACK_SCALE = 255.0;
const float CONTACT_SHADOW_CLEAR_DEPTH = 0.995;
const float CONTACT_SHADOW_HEAD_REGION_THRESHOLD = 0.6;
const float CONTACT_SHADOW_HEAD_FADE_START = 0.022;
const float CONTACT_SHADOW_HEAD_FADE_END = 0.035;
const float CONTACT_SHADOW_TORSO_REGION_THRESHOLD = 0.25;
const float CONTACT_SHADOW_TORSO_COVERAGE_FADE = 0.002;
const float CONTACT_SHADOW_TORSO_FADE_START = 0.035;
const float CONTACT_SHADOW_TORSO_FADE_END = 0.045;
const float CONTACT_SHADOW_TEXEL_CENTER = 0.5;
const float CONTACT_SHADOW_NECK_WEIGHT_START = 0.08;
const float CONTACT_SHADOW_NECK_WEIGHT_END = 0.3;
const float CONTACT_SHADOW_PROJECTION_SIZE = 40.0;
const float CONTACT_SHADOW_PROJECTION_MIDPOINT = 0.5;
const float CONTACT_SHADOW_MINIMUM_DEPTH = 0.003;
const float CONTACT_SHADOW_NORMAL_EPSILON = 0.0001;
const float CONTACT_SHADOW_MAXIMUM_SLOPE = 2.0;
const int CONTACT_SHADOW_KERNEL_ITERATIONS = 32;
const float CONTACT_SHADOW_JITTER_PIXEL_PERIOD = 32.0;
const float CONTACT_SHADOW_JITTER_LAYER_PERIOD = 32.0;
const float CONTACT_SHADOW_JITTER_LAYER_OFFSET = 0.096;
const float CONTACT_SHADOW_JITTER_DIAMETER = 2.0;
const float CONTACT_SHADOW_SAMPLE_RADIUS = 0.0015;
const float CONTACT_SHADOW_CONTOUR_RADIUS_TEXELS = 5.0;
const float CONTACT_SHADOW_MAX_EXTRA_RADII = 2.0;
const float CONTACT_SHADOW_CONTOUR_FACING_LIMIT = 0.5;
const int CONTACT_SHADOW_EARLY_PAIRS = 4;
const float CONTACT_SHADOW_EARLY_TAPS = 8.0;
const float CONTACT_SHADOW_TOTAL_TAPS = 64.0;

float character_shadow_neck(uint index) {
	int joint_index = int(index);
	ivec2 joint_texel = ivec2(joint_index, 0);
	return texelFetch(character_shadow_joints, joint_texel, 0).r;
}

float character_shadow_compare(vec3 packed_depth, float depth, float neck_receiver) {
	float blocker = packed_depth.r + packed_depth.g / CONTACT_SHADOW_DEPTH_PACK_SCALE;
	float gap = depth - blocker;
	if (blocker >= CONTACT_SHADOW_CLEAR_DEPTH || gap <= 0.0) {
		return 0.0;
	}
	// The head can fill the missing jaw shadow only on the neck.
	if (packed_depth.b > CONTACT_SHADOW_HEAD_REGION_THRESHOLD) {
		return (1.0 - smoothstep(CONTACT_SHADOW_HEAD_FADE_START, CONTACT_SHADOW_HEAD_FADE_END, gap)) * neck_receiver;
	}
	// The torso skin can block the light anywhere across the continuous chest and rib surface.
	// Ease in the closest depth comparisons so the transition does not form visible steps.
	return packed_depth.b > CONTACT_SHADOW_TORSO_REGION_THRESHOLD ? smoothstep(0.0, CONTACT_SHADOW_TORSO_COVERAGE_FADE, gap) * (1.0 - smoothstep(CONTACT_SHADOW_TORSO_FADE_START, CONTACT_SHADOW_TORSO_FADE_END, gap)) : 0.0;
}

vec4 character_shadow_offsets(vec2 jitter_uv, int layer) {
	float jitter_layer = (float(layer) + CONTACT_SHADOW_JITTER_LAYER_OFFSET) / CONTACT_SHADOW_JITTER_LAYER_PERIOD;
	return textureLod(character_shadow_jitter, vec3(jitter_uv, jitter_layer), 0.0) * CONTACT_SHADOW_JITTER_DIAMETER - 1.0;
}

float character_shadow_filtered_tap(vec2 uv, float depth_limit, bool interior) {
	vec2 packed_depth = textureLod(character_shadow_map, uv, 0.0).rg;
	float blocker = packed_depth.r + packed_depth.g / CONTACT_SHADOW_DEPTH_PACK_SCALE;
	if (interior)
		return float(blocker < depth_limit);

	return float(blocker < depth_limit && all(greaterThanEqual(uv, vec2(0.0))) && all(lessThan(uv, vec2(1.0))));
}

vec2 character_shadow_contour_extension(vec3 normal) {
	// DEVIATION: original AA2 used a round filter; now extend it along the grid axis closest to the surface's equal-depth contour. Reason: smooth stair steps where the light grazes the surface.
	vec2 tangent = vec2(dot(normal, character_shadow_up), dot(normal, character_shadow_right));
	float alignment = tangent.x * tangent.x - tangent.y * tangent.y;
	float facing = dot(normal, character_shadow_direction);
	float grazing = 1.0 - smoothstep(0.0, CONTACT_SHADOW_CONTOUR_FACING_LIMIT, facing);
	float contour_radius = CONTACT_SHADOW_CONTOUR_RADIUS_TEXELS / float(textureSize(character_shadow_map, 0).x);
	float radius = abs(filtered_shadow_radius);
	float extension = clamp(contour_radius - radius, 0.0, CONTACT_SHADOW_MAX_EXTRA_RADII * radius);
	return max(vec2(alignment, -alignment), vec2(0.0)) * (sign(filtered_shadow_radius) * extension * grazing);
}

float character_shadow_filtered_pair(vec3 center, vec2 radii, vec2 jitter_uv, int layer, bool interior) {
	vec4 offset = character_shadow_offsets(jitter_uv, layer) * radii.xyxy;
	return character_shadow_filtered_tap(center.xy + offset.xy, center.z, interior) + character_shadow_filtered_tap(center.xy + offset.zw, center.z, interior);
}

float character_shadow_kernel(vec3 center, vec2 radii, vec2 jitter_uv, bool interior) {
	float occlusion = 0.0;
	// Group independent reads so the GPU can fetch eight samples before testing coverage.
	for (int i = 0; i < CONTACT_SHADOW_KERNEL_ITERATIONS; i += CONTACT_SHADOW_EARLY_PAIRS) {
		occlusion += character_shadow_filtered_pair(center, radii, jitter_uv, i, interior)
			+ character_shadow_filtered_pair(center, radii, jitter_uv, i + 1, interior)
			+ character_shadow_filtered_pair(center, radii, jitter_uv, i + 2, interior)
			+ character_shadow_filtered_pair(center, radii, jitter_uv, i + 3, interior);
		if (i == 0 && (occlusion == 0.0 || occlusion == CONTACT_SHADOW_EARLY_TAPS))
			return occlusion / CONTACT_SHADOW_EARLY_TAPS;
	}
	return occlusion / CONTACT_SHADOW_TOTAL_TAPS;
}

float character_shadow_filtered(vec3 center, vec2 jitter_uv, vec2 contour_extension) {
	if (filtered_shadow_radius == 0.0)
		return character_shadow_filtered_tap(center.xy, center.z, false);

	// The normalized jitter volume limits both offsets to [-1, 1].
	vec2 radii = vec2(filtered_shadow_radius) + contour_extension;
	vec2 extent = abs(radii);
	if (all(greaterThanEqual(center.xy - extent, vec2(0.0))) && all(lessThan(center.xy + extent, vec2(1.0))))
		return character_shadow_kernel(center, radii, jitter_uv, true);

	return character_shadow_kernel(center, radii, jitter_uv, false);
}

struct CharacterShadowReceiver {
	vec2 map_extent;
	ivec2 maximum_texel;
	vec2 center_texel;
	float depth;
	vec2 slope;
	float neck_receiver;
};

float character_shadow_tap(vec2 uv, CharacterShadowReceiver receiver) {
	if (any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) {
		return 0.0;
	}
	// Interpolate coverage. Interpolating depth and caster identity blends unrelated surfaces at creases.
	vec2 pixel = uv * receiver.map_extent - CONTACT_SHADOW_TEXEL_CENTER;
	vec2 pixel_floor = floor(pixel);
	ivec2 base = ivec2(pixel_floor);
	vec2 fraction = fract(pixel);
	ivec2 minimum_texel = ivec2(0);
	ivec2 lo = clamp(base, minimum_texel, receiver.maximum_texel);
	ivec2 next_texel = base + 1;
	ivec2 hi = clamp(next_texel, minimum_texel, receiver.maximum_texel);
	// Compare with the receiver's depth at each texel, so its own slope does not cast bands onto it.
	vec2 low_depth = receiver.slope * (vec2(lo) - receiver.center_texel) / receiver.map_extent;
	vec2 high_depth = receiver.slope * (vec2(hi) - receiver.center_texel) / receiver.map_extent;
	vec3 top_left_depth = texelFetch(character_shadow_map, lo, 0).rgb;
	float top_left_receiver = receiver.depth + low_depth.x + low_depth.y;
	float top_left = character_shadow_compare(top_left_depth, top_left_receiver, receiver.neck_receiver);
	ivec2 top_right_texel = ivec2(hi.x, lo.y);
	vec3 top_right_depth = texelFetch(character_shadow_map, top_right_texel, 0).rgb;
	float top_right_receiver = receiver.depth + high_depth.x + low_depth.y;
	float top_right = character_shadow_compare(top_right_depth, top_right_receiver, receiver.neck_receiver);
	ivec2 bottom_left_texel = ivec2(lo.x, hi.y);
	vec3 bottom_left_depth = texelFetch(character_shadow_map, bottom_left_texel, 0).rgb;
	float bottom_left_receiver = receiver.depth + low_depth.x + high_depth.y;
	float bottom_left = character_shadow_compare(bottom_left_depth, bottom_left_receiver, receiver.neck_receiver);
	vec3 bottom_right_depth = texelFetch(character_shadow_map, hi, 0).rgb;
	float bottom_right_receiver = receiver.depth + high_depth.x + high_depth.y;
	float bottom_right = character_shadow_compare(bottom_right_depth, bottom_right_receiver, receiver.neck_receiver);
	float top = mix(top_left, top_right, fraction.x);
	float bottom = mix(bottom_left, bottom_right, fraction.x);
	return mix(top, bottom, fraction.y);
}

float character_contact_shadow(vec3 world_position, vec4 receiver, vec2 pixel, bool filtered_shadow_map) {
	vec3 relative = world_position - vec3(0.0, 15.0, 0.0);
	float horizontal = dot(relative, character_shadow_right);
	float vertical = -dot(relative, character_shadow_up);
	vec2 uv = vec2(horizontal, vertical) / CONTACT_SHADOW_PROJECTION_SIZE + CONTACT_SHADOW_PROJECTION_MIDPOINT;
	float depth = CONTACT_SHADOW_PROJECTION_MIDPOINT - dot(relative, character_shadow_direction) / CONTACT_SHADOW_PROJECTION_SIZE;
	vec2 minimum_uv = vec2(0.0);
	vec2 maximum_uv = vec2(1.0);
	bvec2 below_minimum = lessThan(uv, minimum_uv);
	bvec2 at_or_above_maximum = greaterThanEqual(uv, maximum_uv);
	if (depth < CONTACT_SHADOW_MINIMUM_DEPTH || any(below_minimum) || any(at_or_above_maximum)) {
		return 0.0;
	}
	vec2 jitter_uv = pixel / CONTACT_SHADOW_JITTER_PIXEL_PERIOD;
	if (filtered_shadow_map)
		return character_shadow_filtered(vec3(uv, min(depth, CONTACT_SHADOW_CLEAR_DEPTH)), jitter_uv, receiver.xy);

	float neck_receiver = smoothstep(CONTACT_SHADOW_NECK_WEIGHT_START, CONTACT_SHADOW_NECK_WEIGHT_END, receiver.w);
	float along_light = dot(receiver.xyz, character_shadow_direction);
	float absolute_along_light = abs(along_light);
	float denominator = (along_light < 0.0 ? -1.0 : 1.0) * max(absolute_along_light, CONTACT_SHADOW_NORMAL_EPSILON);
	float horizontal_slope = dot(receiver.xyz, character_shadow_right);
	float vertical_slope = -dot(receiver.xyz, character_shadow_up);
	vec2 slope = vec2(horizontal_slope, vertical_slope) / denominator;
	vec2 minimum_slope = vec2(-CONTACT_SHADOW_MAXIMUM_SLOPE);
	vec2 maximum_slope = vec2(CONTACT_SHADOW_MAXIMUM_SLOPE);
	slope = clamp(slope, minimum_slope, maximum_slope);
	ivec2 map_size = textureSize(character_shadow_map, 0);
	vec2 map_extent = vec2(map_size);
	vec2 center_texel = uv * map_extent - CONTACT_SHADOW_TEXEL_CENTER;
	CharacterShadowReceiver shadow_receiver = CharacterShadowReceiver(map_extent, map_size - 1, center_texel, depth, slope, neck_receiver);
	float occlusion = 0.0;
	for (int i = 0; i < CONTACT_SHADOW_KERNEL_ITERATIONS; i++) {
		vec4 offset = character_shadow_offsets(jitter_uv, i);
		vec2 first_uv = uv + offset.xy * CONTACT_SHADOW_SAMPLE_RADIUS;
		occlusion += character_shadow_tap(first_uv, shadow_receiver);
		vec2 second_uv = uv + offset.zw * CONTACT_SHADOW_SAMPLE_RADIUS;
		occlusion += character_shadow_tap(second_uv, shadow_receiver);
		if (i + 1 == CONTACT_SHADOW_EARLY_PAIRS && (occlusion == 0.0 || occlusion == CONTACT_SHADOW_EARLY_TAPS)) {
			return occlusion / CONTACT_SHADOW_EARLY_TAPS;
		}
	}
	return occlusion / CONTACT_SHADOW_TOTAL_TAPS;
}
