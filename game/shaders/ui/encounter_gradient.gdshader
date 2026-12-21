shader_type canvas_item;
render_mode unshaded;

#include "button_color.gdshaderinc"

uniform vec4 blue : source_color;
uniform vec4 pink : source_color;
uniform vec2 extent;
uniform float radius;
uniform bool vertical;

void fragment() {
    vec2 p = abs((UV - 0.5) * extent) - extent * 0.5 + radius;
    float edge = radius - length(max(p, vec2(0.0)));
    float blend = vertical ? 1.0 - UV.y : UV.x;
    COLOR *= vec4(mix(blue.rgb, pink.rgb, smoothstep(0.12, 0.88, blend)), smoothstep(0.0, 1.0, edge));
    COLOR.rgb = button_color(COLOR.rgb);
}
