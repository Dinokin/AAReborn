shader_type sky;

uniform bool night = false;

float hash_cell(vec2 cell) {
    vec3 p = fract(vec3(cell.xyx) * vec3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yzx + 33.33);
    return fract((p.x + p.y) * p.z);
}

float cloud_noise(vec2 point) {
    vec2 cell = floor(point);
    vec2 f = fract(point);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash_cell(cell), hash_cell(cell + vec2(1.0, 0.0)), f.x),
               mix(hash_cell(cell + vec2(0.0, 1.0)), hash_cell(cell + 1.0), f.x), f.y);
}

void sky() {
    vec3 ray = EYEDIR;
    float altitude = max(ray.y, 0.0);
    vec3 horizon = night ? vec3(0.077, 0.096, 0.172) : vec3(0.72, 0.81, 0.91);
    vec3 zenith = night ? vec3(0.003, 0.006, 0.024) : vec3(0.073, 0.28, 0.62);
    vec3 background = mix(horizon, zenith, pow(altitude, 0.46));
    if (ray.y > 0.0) {
        vec3 disc_direction = normalize(night ? vec3(-0.39, 0.26, -1.0) : vec3(0.44, 0.22, -1.0));
        float disc_distance = length(ray - disc_direction);
        float radius = night ? 0.012 : 0.009;
        vec3 disc_color = night ? vec3(0.65, 0.77, 0.98) : vec3(1.9, 1.42, 0.84);
        background += disc_color * (0.28 * exp(-disc_distance * 11.0) + 1.0 - smoothstep(radius - 0.001, radius + 0.001, disc_distance));
        if (night) {
            vec2 stars = ray.xz / (1.0 + altitude) * 220.0;
            vec2 cell = floor(stars);
            float magnitude = hash_cell(cell);
            vec2 offset = vec2(hash_cell(cell + 73.0), hash_cell(cell + 29.0)) * 0.64 + 0.18;
            float spot = 1.0 - smoothstep(0.03, 0.20, distance(fract(stars), offset));
            background += vec3(0.69, 0.79, 0.98) * spot * smoothstep(0.95, 1.0, magnitude) * smoothstep(0.015, 0.25, altitude);
        }
        vec2 plane = ray.xz / (0.11 + altitude) * vec2(2.7, 3.2);
        mat2 curl = mat2(vec2(1.77, 0.93), vec2(-0.93, 1.77));
        float body = cloud_noise(plane);
        vec2 detail = curl * plane + 17.0;
        float billows = body * 0.44 + cloud_noise(detail) * 0.28;
        detail = curl * detail;
        billows += cloud_noise(detail) * 0.15;
        detail = curl * detail;
        billows += cloud_noise(detail) * 0.085 + cloud_noise(curl * detail) * 0.045;
        float cloud = smoothstep(0.52, 0.67, billows) * smoothstep(0.0, 0.13, altitude);
        float sunlight = clamp(0.78 + 2.8 * (body - cloud_noise(plane + disc_direction.xz * 0.24)) - (billows - 0.56), 0.0, 1.0);
        vec3 cloud_color = night ? mix(vec3(0.018, 0.023, 0.048), vec3(0.052, 0.060, 0.097), sunlight) : mix(vec3(0.41, 0.51, 0.64), vec3(1.0, 0.97, 0.9), sunlight);
        background = mix(background, cloud_color, cloud * 0.84);
    } else {
        vec3 nadir = night ? vec3(0.006, 0.009, 0.018) : vec3(0.19, 0.23, 0.25);
        background = mix(horizon, nadir, smoothstep(0.0, 0.42, -ray.y));
    }
    COLOR = background;
}
