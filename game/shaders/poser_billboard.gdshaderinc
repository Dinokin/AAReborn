// Pull the camera plane into local space so the sprite inherits the same scale and shear as its path.
vec3 poser_billboard_offset(mat3 to_view, vec3 local_axis, vec2 corner) {
	mat3 to_local_normal = transpose(to_view);
	vec3 normal = normalize(to_local_normal[2]);
	vec3 right = cross(local_axis, normal);
	if (dot(right, right) < 0.000001) {
		right = cross(to_local_normal[1], normal);
	}
	right = normalize(right);
	vec3 up = cross(normal, right);
	return to_view * (right * corner.x + up * corner.y);
}
