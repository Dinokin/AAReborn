const int CHARACTER_NATIVE_MAXIMUM_LIGHTS = 3;

uniform bool native_lighting = false;
uniform int native_light_count = 0;
uniform vec3 native_light_directions[CHARACTER_NATIVE_MAXIMUM_LIGHTS];
uniform vec3 native_light_diffuse[CHARACTER_NATIVE_MAXIMUM_LIGHTS];
uniform vec3 native_light_specular[CHARACTER_NATIVE_MAXIMUM_LIGHTS];
// x: toon-ramp contribution, y: shadow suppression, z: camera light.
uniform vec3 native_light_flags[CHARACTER_NATIVE_MAXIMUM_LIGHTS];
uniform vec3 native_light_ambient;
uniform vec3 native_global_ambient;
uniform vec3 native_shadow_direction;
uniform bool native_shadow_enabled = true;
