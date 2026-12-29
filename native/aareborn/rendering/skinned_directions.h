R"GLSL(
// Preserve the intermediate quantization used by the standard skinning pass.
vec3 decodeDirection(uint encoded, bool tangent) {
    vec2 oct = vec2(encoded & 65535u, encoded >> 16u) / 65535.0 * 2.0 - 1.0;
    if (tangent)
        oct.y = abs(oct.y) * 2.0 - 1.0;
    vec3 v = vec3(oct, 1.0 - abs(oct.x) - abs(oct.y));
    v.xy -= max(0.0, -v.z) * sign(v.xy);
    return normalize(v);
}

uint encodeSkinned(vec3 direction, float handedness) {
    vec3 magnitude = abs(direction);
    vec3 unit = direction / (magnitude.x + magnitude.y + magnitude.z);
    vec2 projected = unit.xy;
    if (unit.z < 0.0)
        projected = (1.0 - abs(unit.yx)) * mix(vec2(-1), vec2(1), greaterThanEqual(unit.xy, vec2(0)));
    vec2 encoded = 0.5 + 0.5 * projected;
    if (handedness != 0.0) {
        encoded.y = 0.5 + 0.5 * encoded.y;
        if (handedness < 0.0)
            encoded.y = 1.0 - encoded.y;
        if (encoded.x == 0.0 && encoded.y == 1.0)
            encoded.x = 1.0;
    }
    uvec2 packed = uvec2(clamp(encoded, vec2(0), vec2(1)) * 65535.0);
    return packed.x | (packed.y << 16);
}

)GLSL"
