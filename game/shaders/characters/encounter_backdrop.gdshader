shader_type spatial;
render_mode unshaded, cull_disabled, fog_disabled;

uniform sampler2D backdrop : filter_nearest, repeat_disable;
uniform sampler2D room_image : hint_default_transparent, filter_linear, repeat_disable;
uniform bool live_room = false;
uniform vec2 room_scale;
uniform vec2 room_band;
uniform vec4 dim;

varying flat vec3 bar_color;

void vertex() {
	// Reverse Z places the room behind all opaque props, regardless of draw order.
	POSITION = vec4(VERTEX.xy, 0.0, 1.0);
	// Both bars are opaque under the same canvas tint. Read the resolved color once per vertex.
	bar_color = textureLod(backdrop, vec2(0.5, room_band.x * 0.5), 0.0).rgb;
}

void fragment() {
	// Keep the original samples along the snapped and fractional edges of the canvas bars.
	float row = 1.0 / VIEWPORT_SIZE.y;
	bool inside_bar = SCREEN_UV.y < room_band.x - row || (SCREEN_UV.y > room_band.y + row && SCREEN_UV.y < room_band.y + room_band.x - row);
	vec3 scene = bar_color;
	if (!inside_bar) {
		scene = texture(backdrop, SCREEN_UV).rgb;
	}
	if (live_room && SCREEN_UV.y >= room_band.x && (SCREEN_UV.y < room_band.y || SCREEN_UV.y >= room_band.y + room_band.x)) {
		vec4 room = texture(room_image, (SCREEN_UV - 0.5) / room_scale + 0.5);
		// The cached artwork already has the bars and tint. Tint the premultiplied room to match.
		scene = mix(room.rgb, dim.rgb * room.a, dim.a) + (1.0 - room.a) * scene;
		// The canvas clamps additive highlights before applying the tint.
		scene = min(scene, mix(vec3(1.0), dim.rgb, dim.a));
	}
	ALBEDO = scene;
}
