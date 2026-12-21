shader_type canvas_item;
render_mode unshaded;

uniform int lit;

const vec2 extent = vec2(64.0, 224.0);
const float spacing = 17.0;
const float last = 8.0;

void fragment() {
    vec2 p = (UV - 0.5) * extent;
    p.x = abs(p.x);
    float row = clamp(round(last * 0.5 - p.y / spacing), 0.0, last);
    float offset = p.y + (row - last * 0.5) * spacing;
    bool arrow = abs(p.y) > 82.0;
    bool active_row = row < float(lit);
    bool leading = row == float(lit - 1);
    float half_width = 9.5 + 0.85 * row;
    if (leading) {
        half_width *= 1.14;
    }
    if (arrow) {
        half_width = 9.0;
        offset = 96.0 - abs(p.y);
    }

    float across = p.x / half_width;
    float ridge = (across - 0.5) * 7.0;
    float thickness = arrow ? 1.35 : 3.5 - 1.6 * across;
    float edge = max(abs(offset - ridge) - thickness, p.x - half_width);
    float aa = max(0.5, fwidth(UV.y) * extent.y * 0.65);
    float coverage = 1.0 - smoothstep(-aa, aa, edge);
    float halo = exp2(-0.35 * max(edge, 0.0)) * (1.0 - smoothstep(5.0, spacing * 0.5, abs(offset)));
    vec3 tint = mix(vec3(0.16, 0.81, 1.0), vec3(0.57, 0.43, 1.0), min(row / 4.0, 1.0));
    tint = mix(tint, vec3(1.0, 0.25, 0.59), max(row / 4.0 - 1.0, 0.0));
    vec3 shine = mix(tint, vec3(1.0), 0.72 * max(0.0, 1.0 - across));
    float glow = halo * (leading ? 0.78 : 0.5);
    vec4 mark = vec4(mix(tint, shine, coverage), mix(glow, 1.0, coverage));
    if (arrow || !active_row) {
        mark = vec4(mix(vec3(0.06, 0.08, 0.18), vec3(0.92, 0.96, 1.0), coverage),
                    mix(halo * 0.36, arrow ? 0.9 : 0.38, coverage));
    }
    COLOR *= mark;
}
