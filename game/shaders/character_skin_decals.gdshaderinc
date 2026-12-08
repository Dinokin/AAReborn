#ifdef CHARACTER_SKIN_DECALS
uniform sampler2D skin_decal_ink : filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D skin_decal_placements : filter_nearest, repeat_disable;
uniform float skin_decal_aspect = 1.0;
uniform bool use_skin_decal_liquid = false;
uniform sampler2D skin_decal_liquid : filter_linear_mipmap, repeat_enable;

vec3 apply_skin_decals(vec3 skin, vec2 uv) {
	int count = int(texelFetch(skin_decal_placements, ivec2(0), 0).x);
	vec2 atlas_size = vec2(textureSize(skin_decal_ink, 0));
	vec2 skin_scale = vec2(1.0, skin_decal_aspect);
	vec2 dx = dFdx(uv) * skin_scale;
	vec2 dy = dFdy(uv) * skin_scale;
	vec2 wrapped = fract(uv);
	for (int i = 0; i < count; i++) {
		ivec2 entry = ivec2(1 + (i % 256) * 4, i / 256);
		vec4 pose = texelFetch(skin_decal_placements, entry, 0);
		float aspect = texelFetch(skin_decal_placements, entry + ivec2(3, 0), 0).x;
		mat2 to_ink = mat2(vec2(pose.z, -pose.w * aspect), vec2(pose.w, pose.z * aspect));
		vec2 local = to_ink * ((wrapped - pose.xy) * skin_scale) + vec2(0.5);
		if (any(lessThan(local, vec2(0.0))) || any(greaterThanEqual(local, vec2(1.0)))) {
			continue;
		}
		vec4 rect = texelFetch(skin_decal_placements, entry + ivec2(1, 0), 0);
		vec4 decal_tint = texelFetch(skin_decal_placements, entry + ivec2(2, 0), 0);
		vec2 span = rect.zw / atlas_size;
		vec2 pixels = clamp(local * rect.zw, vec2(0.5), rect.zw - vec2(0.5));
		vec4 ink = textureGrad(skin_decal_ink, (rect.xy + pixels) / atlas_size, (to_ink * dx) * span, (to_ink * dy) * span);
		vec3 premultiplied = decal_tint.a > 0.0 ? decal_tint.rgb * ink.a : ink.rgb;
		skin = skin * (1.0 - ink.a * abs(decal_tint.a)) + premultiplied * abs(decal_tint.a);
	}
	if (use_skin_decal_liquid) {
		vec4 liquid = texture(skin_decal_liquid, uv);
		skin = skin * (1.0 - liquid.a) + liquid.rgb;
	}
	return skin;
}
#endif
