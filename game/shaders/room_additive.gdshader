shader_type spatial;
render_mode unshaded, cull_front;

instance uniform bool room_display_rgb = false;
uniform vec2 cover_aspects;
uniform vec2 overlay_center;
uniform vec2 overlay_scale = vec2(1.0);
uniform sampler2D room_texture : filter_linear_mipmap, repeat_enable;
uniform sampler2D light_overlay : filter_nearest, repeat_disable;

#include "res://game/shaders/color_space.gdshaderinc"

void fragment() {
	// The original adds both textures in the display color space.
	vec3 room_rgb = texture(room_texture, UV).rgb;
	vec2 overlay_size = vec2(textureSize(light_overlay, 0));
	vec2 frame = vec2(1280.0, 720.0);
	float scale = min(VIEWPORT_SIZE.x / frame.x, VIEWPORT_SIZE.y / frame.y);
	vec2 center = VIEWPORT_SIZE * 0.5;
	if (cover_aspects.x > 0.0) {
		float width = min(VIEWPORT_SIZE.x, VIEWPORT_SIZE.y * cover_aspects.y);
		scale = max(VIEWPORT_SIZE.y, width / cover_aspects.x) / frame.y;
		center.y = frame.y * scale * 0.5;
	}
	vec2 overlay_pixels = overlay_size * overlay_scale * (scale * frame.y / overlay_size.y);
	vec2 projection_scale = overlay_scale / min(overlay_scale.x, overlay_scale.y);
	vec2 display_uv = (SCREEN_UV - 0.5) * projection_scale + 0.5;
	vec2 overlay_uv = (display_uv * VIEWPORT_SIZE - center - overlay_center * scale) / overlay_pixels + 0.5;
	vec3 overlay_rgb = texture(light_overlay, overlay_uv).rgb;
	vec3 additive_source = room_rgb + overlay_rgb;
	vec3 maximum_rgb = vec3(1.0);
	vec3 lit = min(additive_source, maximum_rgb);
	ALBEDO = room_display_rgb ? lit : srgb_to_linear(lit);
}
