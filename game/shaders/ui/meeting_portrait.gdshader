shader_type canvas_item;
render_mode unshaded;

void fragment() {
    vec2 offset = UV - 0.5;
    vec2 crop = TEXTURE_PIXEL_SIZE / max(TEXTURE_PIXEL_SIZE.x, TEXTURE_PIXEL_SIZE.y);
    vec4 photo = texture(TEXTURE, 0.5 + offset * crop);
    float radius = length(offset);
    float edge = max(fwidth(radius), 0.001);
    vec3 face = mix(vec3(0.06, 0.17, 0.31), photo.rgb, photo.a);
    vec3 ring = mix(face, vec3(1.0), smoothstep(0.45 - edge, 0.45, radius));
    COLOR = vec4(ring, 1.0 - smoothstep(0.5 - edge, 0.5, radius));
}
