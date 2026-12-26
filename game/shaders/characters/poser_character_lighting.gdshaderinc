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

void poser_surface(vec3 display_rgb, out vec3 albedo, out float metallic, out vec3 emission) {
	albedo = srgb_to_linear(display_rgb);
	metallic = 0.0;
	vec3 ambient = poser_actor_ambient.w < 0.0 ? poser_ambient_light : poser_actor_ambient.rgb * poser_actor_ambient.w;
	emission = albedo * POSER_FILL * ambient;
	albedo *= POSER_TINT;
}

void light() {
	float facing = 0.5 + 0.5 * dot(NORMAL, LIGHT);
	vec3 factor = vec3(facing / PI);
	if (LIGHT_IS_AREA)
		factor = vec3(LIGHT_AREA_DIFFUSE_MULTIPLIER);

	vec3 incident = LIGHT_COLOR * (ATTENUATION * factor);
	float peak = max(incident.r, max(incident.g, incident.b));
	incident /= 1.0 + HIGHLIGHT_COMPRESSION * max(0.0, peak - HIGHLIGHT_THRESHOLD);
	if (LIGHT_IS_DIRECTIONAL) {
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
		if (poser_actor_rim.w > 0.0) {
			float edge = 1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0);
			SPECULAR_LIGHT += poser_actor_rim.rgb * (poser_actor_rim.w * edge * edge * edge * ATTENUATION * facing);
		}
	}
	DIFFUSE_LIGHT += incident;
}
