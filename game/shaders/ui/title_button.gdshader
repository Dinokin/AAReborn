shader_type canvas_item;
render_mode unshaded;

#include "button_color.gdshaderinc"

uniform vec4 accent : source_color = vec4(0.031, 0.455, 0.925, 1.0);
uniform vec4 highlight : source_color = vec4(0.0);
uniform float half_span = 166.0;
uniform bool show_sparkles = true;

float sparkle(vec2 point, float radius) {
    vec2 p = sqrt(abs(point / radius));
    return 1.0 - smoothstep(0.92, 1.06, p.x + p.y);
}

void fragment() {
    vec2 p = (UV - 0.5) * vec2(half_span * 2.0 + 78.0, 93.0);
    vec2 tip = vec2(max(abs(p.x) - half_span, 0.0), p.y);
    float distance_to_edge = 39.0 - length(tip);
    float aa = max(fwidth(distance_to_edge), 0.35);
    float height = clamp(p.y / 78.0 + 0.5, 0.0, 1.0);
    float light = 0.11 - 0.19 * smoothstep(0.0, 1.0, height);
    vec3 tint = mix(accent.rgb, vec3(step(0.0, light)), abs(light));
    vec3 border = mix(accent.rgb, vec3(1.0), 0.7);
    border = mix(border, highlight.rgb, highlight.a);
    float rim = mix(1.65, 3.0, highlight.a);
    tint = mix(border, tint, smoothstep(rim - aa, rim + aa, distance_to_edge));
    if (show_sparkles && half_span > 0.0) {
        vec2 star = p - vec2(half_span, 0.);
        float stars = sparkle(star - vec2(9.0, -1.0), 11.0) + sparkle(star - vec2(-4.0, -12.0), 5.0) + sparkle(star - vec2(-1.0, 12.0), 5.0);
        tint = mix(tint, vec3(1.0), stars);
    }
    float coverage = smoothstep(-aa, aa, distance_to_edge);
    float shadow = 0.48 * smoothstep(-6.0, 0.0, distance_to_edge) * smoothstep(-25.0, 20.0, p.y);
    COLOR = vec4(mix(vec3(0.03, 0.06, 0.2), tint, coverage), max(shadow, coverage)) * COLOR;
    COLOR.rgb = button_color(COLOR.rgb);
}
