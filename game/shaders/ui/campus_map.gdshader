shader_type canvas_item;
render_mode unshaded;

uniform vec4 header : source_color;
uniform vec4 accent : source_color;
varying vec2 pixel;

void vertex() {
    pixel = VERTEX;
}

void fragment() {
    float glow = 1.0 - smoothstep(0.0, 0.72, length(UV - vec2(0.46, 0.5)));
    vec2 dot_center = mod(pixel, 18.0) - 9.0;
    float dust = 1.0 - smoothstep(0.35, 1.05, length(dot_center));
    vec3 sky = mix(header.rgb, accent.rgb, 0.11 + glow * 0.28);
    COLOR = vec4(sky + vec3(0.06, 0.05, 0.0) * glow + dust * 0.12, 1.0);
}
