float lattice(vec2 grid) {
	vec3 hash = fract(vec3(grid.xyx) * vec3(0.1031, 0.1030, 0.0973));
	hash += dot(hash, hash.yzx + vec3(33.33));
	return fract((hash.x + hash.y) * hash.z);
}

float smooth_noise(vec2 point) {
	vec2 grid = floor(point);
	vec2 blend = fract(point);
	blend = blend * blend * (3.0 - 2.0 * blend);
	return mix(mix(lattice(grid), lattice(grid + vec2(1.0, 0.0)), blend.x),
		mix(lattice(grid + vec2(0.0, 1.0)), lattice(grid + vec2(1.0)), blend.x), blend.y);
}
