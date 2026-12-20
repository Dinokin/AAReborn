shader_type canvas_item;
render_mode unshaded;

void fragment() {
    // Match the softness of the original 768px editor art at any bedroom resolution.
    float lod = max(0., log2(1. / (144. * TEXTURE_PIXEL_SIZE.y)));
    vec2 radius = TEXTURE_PIXEL_SIZE * exp2(lod) * .55;
    vec2 diagonal = vec2(radius.x, -radius.y);
    COLOR = .25 * (textureLod(TEXTURE, UV + radius, lod) + textureLod(TEXTURE, UV - radius, lod)
                 + textureLod(TEXTURE, UV + diagonal, lod) + textureLod(TEXTURE, UV - diagonal, lod));
}
