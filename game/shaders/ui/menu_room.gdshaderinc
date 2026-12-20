vec3 menu_room(sampler2D room, vec2 uv, vec2 canvas) {
    vec2 ratio = canvas / vec2(textureSize(room, 0));
    vec2 span = ratio / max(ratio.x, ratio.y);
    vec2 center = (uv - .5) * span + .5;
    vec2 offset = 1.6 * span / canvas;
    vec3 color = vec3(0.);
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            color += texture(room, center + vec2(float(x), float(y)) * offset).rgb;
        }
    }
    return color / 9.;
}
