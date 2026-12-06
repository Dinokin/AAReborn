#include "res://game/shaders/color_space.gdshaderinc"
render_mode ambient_light_disabled, specular_disabled, fog_disabled;

global uniform vec3 poser_ambient_light;

const float STAGE_TINT_STRENGTH = 0.75;
const float STAGE_HIGHLIGHT_STRENGTH = 0.25;

vec3 poser_lit_color(vec3 toon, vec3 illumination) {
	vec3 light_rgb = max(illumination, vec3(0.0));
	float peak = max(light_rgb.r, max(light_rgb.g, light_rgb.b));
	float exposure = 1.0 / max(1.0, peak);
	vec3 stage_tint = mix(vec3(peak), light_rgb, STAGE_TINT_STRENGTH) * exposure;
	// Above neutral exposure, brighten only into the headroom left by the authored toon color.
	vec3 stage_highlight = toon * (vec3(1.0) - toon) * (STAGE_HIGHLIGHT_STRENGTH * (1.0 - exposure));
	return (toon + stage_highlight) * stage_tint;
}

void poser_surface(vec3 display_rgb, out vec3 albedo, out float metallic, out vec3 emission) {
	albedo = OUTPUT_IS_SRGB ? display_rgb : srgb_to_linear(display_rgb);
	// Keep the raw diffuse sum available to light() without adding it to the final color.
	metallic = 1.0;
	emission = poser_lit_color(albedo, poser_ambient_light);
}

void light() {
	float facing = 0.5 + 0.5 * dot(NORMAL, LIGHT);
	DIFFUSE_LIGHT += LIGHT_COLOR * (ATTENUATION * facing / PI);
	// Evaluate all signed stage lights together. Emission already supplies the ambient-only result.
	SPECULAR_LIGHT = poser_lit_color(ALBEDO, poser_ambient_light + DIFFUSE_LIGHT) - poser_lit_color(ALBEDO, poser_ambient_light);
}
