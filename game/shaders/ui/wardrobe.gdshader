shader_type canvas_item;

uniform vec2 frame_size = vec2(1280.0, 720.0);

void fragment() {
    vec2 extra = frame_size - vec2(1280.0, 720.0);
    vec2 position = UV * frame_size - extra * 0.5;
    float height = smoothstep(0.0, 0.90, UV.y);
    vec3 sky = mix(vec3(0.22, 0.56, 0.91), vec3(0.74, 0.88, 1.0), height);
    float glow = length((position - vec2(446.0, 391.0)) / vec2(565.0, 725.0));
    vec3 color = mix(vec3(0.99, 0.999, 1.0), sky, smoothstep(0.09, 1.0, glow));

    vec2 ground = (position - vec2(446.0, 663.0 + extra.y * 0.45)) / vec2(219.0, 32.0);
    float radius = length(ground);
    color = mix(color, vec3(0.48, 0.73, 0.99), 0.44 * smoothstep(0.85, 1.0, UV.y));
    float platform = 0.56 * (1.0 - smoothstep(0.98, 1.0, radius));
    float rim = 0.65 * (1.0 - smoothstep(0.01, 0.026, abs(radius - 1.06)));
    color = mix(color, vec3(1.0), platform + rim);
    vec2 shadow = ground * vec2(2.0, 2.45);
    color = mix(color, vec3(0.15, 0.38, 0.66), 0.40 * exp(-dot(shadow, shadow)));

    vec2 dust = abs(mod(position + vec2(28.0, 19.0), vec2(96.0, 83.0)) - vec2(48.0, 41.5));
    vec2 star = abs(mod(position + vec2(28.0, 13.0), vec2(171.0, 127.0)) - vec2(85.5, 63.5));
    float sparkle = 0.48 * (1.0 - smoothstep(1.35, 2.35, sqrt(star.x) + sqrt(star.y)));
    sparkle += 0.36 * (1.0 - smoothstep(0.5, 1.5, length(dust)));
    COLOR = vec4(color + vec3(0.55, 0.76, 0.95) * sparkle * (1.0 - height), 1.0);
}
