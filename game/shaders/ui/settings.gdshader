shader_type canvas_item;
render_mode unshaded;

uniform vec4 sidebar : source_color;
uniform vec2 board_origin;
uniform vec2 canvas;
uniform vec4 board : source_color = vec4(0.09,0.24,0.22,1.0);

void fragment() {
    vec2 p = UV * canvas;
    vec3 navy = mix(sidebar.rgb,sidebar.rgb * 1.6,1.-smoothstep(90.,485.,p.y));
    vec2 star = abs(mod(p + vec2(94.,34.),vec2(140.,52.))-vec2(70.,26.));
    float shine = 1.-smoothstep(1.8,2.6,sqrt(star.x)+sqrt(star.y));
    vec2 dust = mod(p+vec2(2.,23.),vec2(86.,64.))-vec2(43.,32.);
    navy += vec3(.15,.64,.95) * (shine + 1.-smoothstep(.55,1.4,length(dust))) * .34;
    vec2 d = min(p-board_origin,canvas-p);
    float edge = min(d.x,d.y);
    if (edge >= 0.) {
        navy = edge < 2. ? vec3(.74,.67,.53) : vec3(.48,.47,.4);
        if (edge >= 5.) {
            float light = 1.-length((p-vec2(530.,124.))/vec2(920.,740.));
            navy = mix(board.rgb,vec3(1.),max(light,0.)*.085) * (.83 + .17*smoothstep(4.,54.,edge));
        }
    }
    COLOR = vec4(navy,1.);
}
