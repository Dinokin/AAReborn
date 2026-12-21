shader_type canvas_item;
render_mode unshaded;

#include "button_color.gdshaderinc"

uniform vec2 extent;
uniform float radius;
uniform float tilt;

void fragment() {
    vec2 p = abs((UV - 0.5) * extent) - extent * 0.5 + radius;
    float inset = radius - length(max(p, vec2(0.0))) - min(max(p.x, p.y), 0.0);
    float height = UV.y + tilt * (UV.x - 0.5);
    float light = 0.11 - 0.19 * smoothstep(0.0, 1.0, height);
    COLOR *= vec4(vec3(step(0.0, light)), abs(light) * smoothstep(0.5, 1.5, inset));
    COLOR.rgb = button_color(COLOR.rgb);
}
