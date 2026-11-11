shader_type spatial;
render_mode unshaded, fog_disabled, cull_disabled;

uniform sampler2D decal : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform sampler2D sharp_decal : hint_default_white, filter_linear, repeat_enable;
uniform bool use_sharp_decal = false;
uniform bool two_sided = false;
uniform bool skip_surface = false;
uniform float alpha_cutoff = 0.0;
uniform int caster_region = 0;

void fragment() {
	if (skip_surface || (!two_sided && FRONT_FACING)) {
		discard;
	}
	if (alpha_cutoff > 0.0) {
		float alpha = use_sharp_decal ? texture(sharp_decal, UV).a : texture(decal, UV).a;
		if (alpha < alpha_cutoff) {
			discard;
		}
	}
	// AA2 offsets the normalized depth it writes. Split it across two FP16 channels.
	float depth = clamp((-VERTEX.z - 0.1) / 40.0 + 0.002, 0.0, 1.0);
	float coarse = floor(depth * 1024.0) / 1024.0;
	// Record which surface actually blocks the light along with its depth.
	float region = float(caster_region) * 0.5;
	ALBEDO = vec3(coarse, (depth - coarse) * 1024.0, region);
}
