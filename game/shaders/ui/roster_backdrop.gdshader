shader_type canvas_item;
render_mode unshaded;

uniform vec2 canvas;
uniform vec2 board_size;
uniform vec2 strip;

void fragment() {
    vec2 p = (UV - .5) * canvas + vec2(0., strip.x);
    // Only the middle strip is free of the original header and footer.
    float fade_x = canvas.x > board_size.x ? smoothstep(board_size.x * .5 - 42.,board_size.x * .5,abs(p.x)) : 0.;
    float fade_y = step(strip.y,abs(p.y));
    vec3 navy = mix(vec3(.045,.13,.29),vec3(.12,.34,.56),1.-UV.y);
    vec3 art = texture(TEXTURE, clamp(p / board_size + .5, vec2(0.), vec2(1.))).rgb;
    COLOR = vec4(mix(art, navy, max(fade_x,fade_y)),1.);
}
