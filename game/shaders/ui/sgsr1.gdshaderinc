// Adapted from Snapdragon Game Super Resolution 1, sgsr1_shader_mobile.frag (RGBA).
// Copyright (c) 2025, Qualcomm Innovation Center, Inc. All rights reserved.
// SPDX-License-Identifier: BSD-3-Clause. See licenses/Snapdragon-GSR-LICENSE.txt.

vec2 gsr_weight(vec2 offset, float contrast, float normalization) {
    float x = dot(offset, offset) * 0.55 + clamp(abs(contrast) * normalization, 0.0, 1.0);
    float a = x - 4.0;
    float weight = (x * a - a) * (a * a);
    return vec2(weight, weight * contrast);
}

vec4 gsr_upscale(sampler2D source, vec2 uv) {
    vec4 color = textureLod(source, uv, 0.0);
    // Sharpening premultiplied RGB without changing coverage creates fringes at silhouettes.
    if (color.a < 1.0) {
        return color;
    }

    vec2 size = vec2(textureSize(source, 0));
    vec2 position = uv * size + vec2(-0.5, 0.5);
    vec2 pixel = floor(position);
    vec2 step_uv = 1.0 / size;
    vec4 left = textureGather(source, pixel * step_uv, 1);
    float edge = abs(left.z - left.y) + abs(color.g - left.y) + abs(color.g - left.z);
    if (edge <= 8.0 / 255.0) {
        return color;
    }

    vec4 right = textureGather(source, (pixel + vec2(2.0, 0.0)) * step_uv, 1);
    vec4 vertical = vec4(textureGather(source, (pixel + vec2(1.0, -1.0)) * step_uv, 1).wz,
                         textureGather(source, (pixel + vec2(1.0, 1.0)) * step_uv, 1).yx);
    float mean = (left.y + left.z + right.x + right.w) * 0.25;
    left -= mean;
    right -= mean;
    vertical -= mean;
    float normalization = 2.181818 / dot(abs(left) + abs(right) + abs(vertical), vec4(1.0));

    vec2 p = position - pixel;
    vec2 weighted = gsr_weight(p + vec2(0.0, 1.0), vertical.x, normalization);
    weighted += gsr_weight(p + vec2(-1.0, 1.0), vertical.y, normalization);
    weighted += gsr_weight(p + vec2(-1.0, -2.0), vertical.z, normalization);
    weighted += gsr_weight(p + vec2(0.0, -2.0), vertical.w, normalization);
    weighted += gsr_weight(p + vec2(1.0, -1.0), left.x, normalization);
    weighted += gsr_weight(p + vec2(0.0, -1.0), left.y, normalization);
    weighted += gsr_weight(p, left.z, normalization);
    weighted += gsr_weight(p + vec2(1.0, 0.0), left.w, normalization);
    weighted += gsr_weight(p + vec2(-1.0, -1.0), right.x, normalization);
    weighted += gsr_weight(p + vec2(-2.0, -1.0), right.y, normalization);
    weighted += gsr_weight(p + vec2(-2.0, 0.0), right.z, normalization);
    weighted += gsr_weight(p + vec2(-1.0, 0.0), right.w, normalization);

    float low = min(min(left.y, left.z), min(right.x, right.w));
    float high = max(max(left.y, left.z), max(right.x, right.w));
    float sharpened = clamp(2.0 * weighted.y / weighted.x, low, high);
    float correction = clamp(sharpened - (color.g - mean), -23.0 / 255.0, 23.0 / 255.0);
    color.rgb = clamp(color.rgb + correction, vec3(0.0), vec3(1.0));
    return color;
}
