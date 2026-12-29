const int CHARACTER_NATIVE_MAXIMUM_LIGHTS = 3;

uniform bool native_lighting = false;
uniform int native_light_count = 0;
// std140 already gives each vec3 array element a fourth lane.
uniform vec4 native_light_directions[CHARACTER_NATIVE_MAXIMUM_LIGHTS]; // w selects the camera direction.
uniform vec4 native_light_diffuse[CHARACTER_NATIVE_MAXIMUM_LIGHTS]; // w contributes to the toon ramp.
uniform vec4 native_light_specular[CHARACTER_NATIVE_MAXIMUM_LIGHTS]; // w suppresses shadows.
uniform vec3 native_light_ambient;
uniform vec3 native_shadow_direction;
uniform bool native_shadow_enabled = true;
