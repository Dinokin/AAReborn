shader_type canvas_item;
render_mode unshaded;

uniform vec2 panel_size;
uniform vec4 header : source_color;
uniform vec4 accent : source_color;

float sparkle(vec2 offset, float radius) {
    vec2 ray = sqrt(abs(offset) / radius);
    return 1.0 - smoothstep(.90, 1.08, ray.x + ray.y);
}

void fragment() {
    vec2 p = (UV - .5) * panel_size;
    vec2 edge = abs(p) - panel_size * .5;
    vec2 corner = edge + 31.;
    float inset = 22. - length(max(corner, vec2(0.))) - min(max(corner.x, corner.y), 0.);
    float aa = max(.25, fwidth(inset) * .55);
    vec3 blue = mix(header.rgb, accent.rgb, .16 + .42 * (1. - smoothstep(.04,.7,UV.y)));
    blue += accent.rgb * .18 * (1. - smoothstep(0.,1.,length(p / (panel_size * vec2(.52,.45)))));
    vec2 ornament = vec2(-edge.x, UV.y * panel_size.y);
    float star = sparkle(ornament - vec2(33.,32.), 12.);
    float glint = sparkle(ornament - vec2(47.,24.), 5.) + sparkle(ornament - vec2(26.,49.), 5.);
    blue = mix(blue,vec3(.58,.89,1.),glint);
    blue = mix(blue,vec3(1.,.85,.32),star);
    vec3 rim = mix(vec3(.8,.96,1.),accent.rgb,smoothstep(2.-aa,2.+aa,inset));
    vec3 panel = mix(rim,blue,smoothstep(5.-aa,5.+aa,inset));
    float cover = smoothstep(-aa,aa,inset);
    float shadow = .65 * smoothstep(-9.,0.,inset);
    COLOR = vec4(mix(vec3(.01,.05,.16),panel,cover),max(shadow,cover)) * COLOR;
}
