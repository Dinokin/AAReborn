shader_type canvas_item;
render_mode unshaded;

uniform vec4 header : source_color;
uniform vec4 accent : source_color;

uniform vec2 gate_size = vec2(0.);

varying float header_x;

void vertex() {
    header_x = VERTEX.x;
}

void fragment() {
    vec3 shade = header.rgb;
    if (gate_size.y == 0.) {
        vec2 p = vec2(header_x, UV.y * 96.);
        shade += accent.rgb * .55 * (1.-smoothstep(.05,1.,length((p-vec2(225.,108.))/vec2(430.,95.))));
        vec2 star = abs(mod(p + vec2(94.,34.),vec2(140.,52.))-vec2(70.,26.));
        vec2 dust = mod(p+vec2(2.,23.),vec2(86.,64.))-vec2(43.,32.);
        shade += vec3(.15,.64,.95) * (.68*(1.-smoothstep(1.8,2.6,sqrt(star.x)+sqrt(star.y))) + .45*(1.-smoothstep(.55,1.4,length(dust))));
        if (p.y > 94.) {
            shade = mix(accent.rgb,vec3(1.),.55);
        }
    } else {
        // The gate illustration occupies only the middle strip of the original bitmap.
        vec2 frame = vec2(1280.,720.);
        float scale = max(gate_size.x / frame.x, gate_size.y / 526.);
        vec2 gate_uv = (UV - .5) * gate_size / (scale * frame) + .5;
        shade = mix(texture(TEXTURE,gate_uv).rgb,header.rgb,.23);
    }
    COLOR = vec4(shade,1.);
}
