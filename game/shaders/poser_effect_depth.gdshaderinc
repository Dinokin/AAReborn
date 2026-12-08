uniform sampler2D scene_depth : hint_depth_texture, repeat_disable, filter_nearest;

float contact_fade(vec2 screen_uv, mat4 inverse_projection, float fragment_z, float softness) {
	float depth = textureLod(scene_depth, screen_uv, 0.0).r;
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	depth = depth * 2.0 - 1.0;
#endif
	vec4 scene = inverse_projection * vec4(screen_uv * 2.0 - 1.0, depth, 1.0);
	float gap = fragment_z - scene.z / scene.w;
	return smoothstep(0.0, softness, gap);
}
