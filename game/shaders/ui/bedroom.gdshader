shader_type canvas_item;
render_mode unshaded;

void fragment() {
    float top = 0.4 * (1.0 - smoothstep(0.0, 0.23, UV.y));
    float bottom = 0.65 * smoothstep(0.72, 1.0, UV.y);
    COLOR = vec4(0.012, 0.086, 0.23, top + bottom);
}
