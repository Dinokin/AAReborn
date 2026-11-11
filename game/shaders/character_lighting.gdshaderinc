uniform bool native_lighting = false;
uniform int native_light_count = 0;
uniform vec3 native_light_directions[3];
uniform vec3 native_light_diffuse[3];
uniform vec3 native_light_specular[3];
// x: toon-ramp contribution, y: shadow suppression, z: camera light.
uniform vec3 native_light_flags[3];
uniform vec3 native_light_ambient;
uniform vec3 native_global_ambient;
uniform vec3 native_shadow_direction;
uniform bool native_shadow_enabled = true;
