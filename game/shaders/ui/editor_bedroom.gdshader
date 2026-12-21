shader_type canvas_item;
render_mode unshaded;

void fragment() {
    // Bilinear filtering combines adjacent taps of the 5x5 Gaussian kernel [1, 4, 6, 4, 1].
    vec2 offset = 1.2 * max(TEXTURE_PIXEL_SIZE, fwidth(UV));
    vec2 diagonal = vec2(offset.x, -offset.y);
    vec4 axial = texture(TEXTURE, UV + vec2(offset.x, 0.0)) + texture(TEXTURE, UV - vec2(offset.x, 0.0))
               + texture(TEXTURE, UV + vec2(0.0, offset.y)) + texture(TEXTURE, UV - vec2(0.0, offset.y));
    vec4 corners = texture(TEXTURE, UV + offset) + texture(TEXTURE, UV - offset)
                 + texture(TEXTURE, UV + diagonal) + texture(TEXTURE, UV - diagonal);
    COLOR = (36.0 * texture(TEXTURE, UV) + 30.0 * axial + 25.0 * corners) / 256.0;
}
