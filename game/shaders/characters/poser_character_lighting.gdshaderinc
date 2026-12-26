#include "res://game/shaders/color_space.gdshaderinc"
render_mode specular_disabled, fog_disabled;

global uniform vec3 poser_ambient_light;
uniform vec4 poser_actor_ambient = vec4(0.0, 0.0, 0.0, -1.0);
uniform vec4 poser_actor_shadow = vec4(0.0);
uniform vec4 poser_actor_rim = vec4(0.0);
const vec3 POSER_FILL = vec3(0.090, 0.070, 0.055);
const vec3 POSER_TINT = vec3(0.90, 0.86, 0.80);
const float HIGHLIGHT_THRESHOLD = 0.35;
const float HIGHLIGHT_COMPRESSION = 0.82;

#define POSER_FACING vec2(dot(NORMAL, VIEW_MATRIX[1].xyz), dot(NORMAL, VIEW))

vec3 poser_surface(vec3 display_rgb, vec2 facing, out vec3 albedo, out vec4 irradiance) {
	vec3 base = srgb_to_linear(display_rgb);
	albedo = base * POSER_TINT;
	if (poser_actor_ambient.w < 0.0) {
		irradiance = vec4(0.0);
		return base * POSER_FILL * poser_ambient_light;
	}

	// Shade the ambient hemisphere even when the stage has no direct lights.
	float shade = clamp(0.5 - 0.5 * facing.x, 0.0, 1.0);
	// Godot resolves a local named "ambient" to the toon material uniform in this include.
	vec3 actor_fill_light = mix(poser_actor_ambient.rgb, poser_actor_shadow.rgb, shade * poser_actor_shadow.w) * poser_actor_ambient.w;
	irradiance = vec4(actor_fill_light, 1.0);
	float edge = 1.0 - clamp(abs(facing.y), 0.0, 1.0);
	vec3 rim = poser_actor_rim.rgb * (poser_actor_rim.w * edge * edge * edge);
	return base * POSER_FILL * actor_fill_light + rim;
}

void light() {
	float incidence = dot(NORMAL, LIGHT);
	float facing = LIGHT_IS_DIRECTIONAL ? 0.5 + 0.5 * incidence : max(incidence, 0.0);
	vec3 factor = vec3(facing / PI);
	if (LIGHT_IS_AREA)
		factor = vec3(LIGHT_AREA_DIFFUSE_MULTIPLIER);

	vec3 incident = LIGHT_COLOR * (ATTENUATION * factor);
	if (LIGHT_IS_DIRECTIONAL) {
		float peak = max(incident.r, max(incident.g, incident.b));
		incident /= 1.0 + HIGHLIGHT_COMPRESSION * max(0.0, peak - HIGHLIGHT_THRESHOLD);

		// Fade retention under warm directional light and leave local lights untinted.
		float daylight = smoothstep(0.0, 1.2, LIGHT_COLOR.b / PI);
		vec3 fill = vec3(0.67, 0.73, 0.82);
#ifdef POSER_TOON
		incident = mix(incident, fill, poser_retention * daylight);
#else
		incident = mix(incident, fill, poser_response.x * daylight);
#endif
		if (poser_actor_shadow.w > 0.0) {
			float shade = 1.0 - clamp(ATTENUATION * facing, 0.0, 1.0);
			incident = mix(incident, poser_actor_shadow.rgb * LIGHT_COLOR / PI, shade * poser_actor_shadow.w);
		}
	}
	DIFFUSE_LIGHT += incident;
}
