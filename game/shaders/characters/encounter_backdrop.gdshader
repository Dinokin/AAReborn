shader_type spatial;
render_mode unshaded, cull_disabled, fog_disabled;

uniform sampler2D backdrop : filter_nearest, repeat_disable;

void vertex() {
	// Reverse Z places the room behind all opaque props, regardless of draw order.
	POSITION = vec4(VERTEX.xy, 0.0, 1.0);
}

void fragment() {
	ALBEDO = texture(backdrop, SCREEN_UV).rgb;
}
