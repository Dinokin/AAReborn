shader_type sky;

uniform bool night;
uniform vec3 disc_direction;
uniform vec3 disc_right;
uniform float disc_radius;
uniform float cover;
uniform float twinkle;
global uniform float poser_star_phase;
uniform sampler2D moon_surface : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D cloud_density : filter_linear_mipmap, repeat_enable;

float hash_cell(vec2 cell) {
    vec3 p = fract(vec3(cell.xyx) * vec3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yzx + 33.33);
    return fract((p.x + p.y) * p.z);
}

vec3 starlight(vec3 ray, float phase) {
    vec2 chart = ray.xz / (1.0 + ray.y) * 178.0;
    vec2 cell = floor(chart);
    float magnitude = hash_cell(cell);
    vec2 center = vec2(hash_cell(cell + 73.0), hash_cell(cell + 29.0)) * 0.52 + 0.24;
    float radius = mix(0.035, 0.135, pow(hash_cell(cell + 103.0), 2.4));
    float footprint = min(0.26, max(fwidth(chart.x), fwidth(chart.y)));
    float edge = max(footprint, 0.018);
    float point = 1.0 - smoothstep(max(0.0, radius - edge), radius + edge, length(fract(chart) - center));
    float tint = hash_cell(cell + 17.0);
    vec3 color = tint < 0.32 ? vec3(0.55, 0.74, 1.0) : tint < 0.70 ? vec3(0.94, 0.96, 1.0) : tint < 0.94 ? vec3(1.0, 0.83, 0.56) : vec3(1.0, 0.61, 0.39);
    float flicker = 1.0;
    if (!AT_CUBEMAP_PASS && twinkle > 0.0) {
        flicker += twinkle * 0.42 * sin(phase * (0.9 + tint * 2.7) + 6.283 * hash_cell(cell + 7.0));
    }
    return color * flicker * point * smoothstep(0.925, 1.0, magnitude) * smoothstep(0.0, 0.21, ray.y);
}

void sky() {
    vec3 ray = EYEDIR;
    float altitude = max(ray.y, 0.0);
    float near_sun = max(0.0, dot(ray, disc_direction));
    vec3 horizon = night ? vec3(0.055, 0.072, 0.122) : mix(vec3(0.65, 0.78, 0.90), vec3(1.0, 0.83, 0.62), pow(near_sun, 9.0));
    vec3 zenith = night ? vec3(0.002, 0.004, 0.017) : vec3(0.046, 0.206, 0.52);
    vec3 atmosphere = mix(horizon, zenith, pow(altitude, 0.43));
    vec3 background = atmosphere;
    if (ray.y >= 0.0) {
        if (night) {
            background += starlight(ray, poser_star_phase);
        }
        float separation = length(ray - disc_direction);
        float aa = max(fwidth(separation), 0.00012);
        float disc = 1.0 - smoothstep(disc_radius - aa, disc_radius + aa, separation);
        vec3 disc_color = vec3(4.4, 3.55, 2.28);
        if (night) {
            vec3 disc_up = cross(disc_right, disc_direction);
            float projected_radius = disc_radius * sqrt(1.0 - 0.25 * disc_radius * disc_radius);
            vec2 face = vec2(dot(ray, disc_right), -dot(ray, disc_up)) / projected_radius;
            vec2 uv = face * 0.5 + 0.5;
            vec2 footprint = fwidth(uv) * vec2(textureSize(moon_surface, 0));
            disc = 1.0 - smoothstep(disc_radius - aa - disc_radius * 0.022, disc_radius + aa, separation);
            if (disc > 0.0) {
                // Filter fine craters so the broad lunar plains stay readable at Poser shot distances.
                float lod = log2(max(7.0, max(footprint.x, footprint.y)));
                float terrain = dot(textureLod(moon_surface, uv, lod).rgb, vec3(0.2126, 0.7152, 0.0722));
                float highlands = smoothstep(0.19, 0.55, terrain);
                float limb = smoothstep(0.0, 0.65, 1.0 - dot(face, face));
                vec3 moon = mix(vec3(0.42, 0.52, 0.67), vec3(0.77, 0.84, 0.92), highlands) * mix(0.90, 1.0, limb);
                float transmission = mix(0.54, 0.88, smoothstep(0.0, 0.48, altitude));
                disc_color = mix(atmosphere, moon, transmission);
            }
            float halo = exp(-max(0.0, separation - disc_radius) / (0.013 + disc_radius * 0.46));
            background += vec3(0.045, 0.065, 0.11) * halo;
        } else {
            background += vec3(0.85, 0.52, 0.22) * (0.22 * exp(-separation * 6.0) + 0.7 * exp(-separation * 34.0));
        }
        background = mix(background, disc_color, disc);
        if (cover > 0.0) {
            vec2 uv = ray.xz * 0.115 / (0.13 + altitude);
            float density = texture(cloud_density, uv).r;
            float threshold = 1.02 - cover * 1.28;
            float opacity = smoothstep(threshold - 0.055, threshold + 0.19, density);
            float toward_light = texture(cloud_density, uv + disc_direction.xz * 0.014).r;
            float lit = clamp(0.60 + 3.4 * (density - toward_light) - 0.80 * (density - threshold), 0.0, 1.0);
            float rim = (1.0 - opacity) * pow(near_sun, 5.0);
            vec3 bank = night ? mix(vec3(0.013, 0.019, 0.034), vec3(0.074, 0.093, 0.14), lit) : mix(vec3(0.25, 0.34, 0.47), vec3(1.04, 1.015, 0.97), lit);
            bank += rim * (night ? vec3(0.13, 0.18, 0.26) : vec3(0.54, 0.44, 0.27));
            bank = mix(horizon, bank, smoothstep(0.0, 0.18, altitude));
            background = mix(background, bank, opacity * mix(smoothstep(0.0, 0.055, altitude), 1.0, cover));
        }
    } else {
        vec3 nadir = night ? vec3(0.006, 0.009, 0.018) : vec3(0.19, 0.23, 0.25);
        background = mix(horizon, nadir, smoothstep(0.0, 0.42, -ray.y));
    }
    COLOR = background;
}
