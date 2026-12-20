shader_type canvas_item;
render_mode unshaded;

uniform float height;
uniform bool extend_top;
uniform bool extend_bottom;
const float fade = 185.0;

void vertex() {
    float delta = UV.y < 0.5 ? (extend_top ? -fade : 0.0) : (extend_bottom ? fade : 0.0);
    VERTEX.y += delta;
    UV.y += delta / height;
}

void fragment() {
    float edge = clamp(UV.y, 0.0, 1.0);
    float distance_px = abs(UV.y - edge) * height;
    COLOR = texture(TEXTURE, vec2(UV.x, edge));
    COLOR.a *= 1.0 - smoothstep(0.0, fade, distance_px);
}
