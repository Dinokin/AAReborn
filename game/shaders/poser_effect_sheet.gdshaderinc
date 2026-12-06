uniform sampler2D effect_sheet : filter_linear_mipmap, repeat_disable;

vec4 effect_frame(vec2 uv, float frame) {
	vec2 tile = vec2(mod(frame, 4.0), floor(frame * 0.25));
	return texture(effect_sheet, (uv + tile) * 0.25);
}

vec4 animated_effect_frame(vec2 uv, float frame) {
	float first = floor(frame);
	return mix(effect_frame(uv, first), effect_frame(uv, mod(first + 1.0, 16.0)), fract(frame));
}
