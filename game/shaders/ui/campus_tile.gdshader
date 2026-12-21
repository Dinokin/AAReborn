shader_type canvas_item;
render_mode unshaded;

#include "button_color.gdshaderinc"

uniform vec2 extent;
instance uniform vec4 border : source_color = vec4(1.0);
varying vec2 local;

void vertex() {
    local = VERTEX;
}

void fragment() {
    vec2 edge = abs(local - 0.5 * extent) - 0.5 * extent + 9.0;
    float inset = 9.0 - length(max(edge, vec2(0.0))) - min(max(edge.x, edge.y), 0.0);
    float fade = smoothstep(0.16, 0.95, local.y / extent.y);
    vec3 photo = mix(COLOR.rgb, vec3(0.015, 0.08, 0.21), fade * 0.96);
    COLOR = vec4(mix(border.rgb, photo, smoothstep(1.0, 2.0, inset)), smoothstep(0.0, 1.0, inset));
    COLOR.rgb = button_color(COLOR.rgb);
}
