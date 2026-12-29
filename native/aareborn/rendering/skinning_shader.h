#pragma once

constexpr auto skinning_shader = R"GLSL(
#version 450
layout(local_size_x = 64) in;

layout(set = 0, binding = 0, std430) readonly buffer Vertices { uint source[]; };
layout(set = 0, binding = 1, std430) readonly buffer Skin { uvec4 influences[]; };
layout(set = 0, binding = 2, std430) readonly buffer Palette { float poses[]; };
layout(set = 0, binding = 3, std430) writeonly buffer OutputVertices { uint result[]; };
layout(push_constant, std430) uniform Parameters {
    uint count;
    uint directions;
    uint padding[2];
} params;

mat3x4 joint(uint index) {
    uint i = index * 12u;
    return mat3x4(vec4(poses[i], poses[i + 1u], poses[i + 2u], poses[i + 9u]),
                  vec4(poses[i + 3u], poses[i + 4u], poses[i + 5u], poses[i + 10u]),
                  vec4(poses[i + 6u], poses[i + 7u], poses[i + 8u], poses[i + 11u]));
}

)GLSL"
    #include "skinned_directions.h"
    R"GLSL(
void main() {
    uint i = gl_GlobalInvocationID.x;
    if (i >= params.count)
        return;

    uvec4 skin = influences[i];
    vec4 weights = vec4(unpackUnorm2x16(skin.z), unpackUnorm2x16(skin.w));
    mat3x4 transform = joint(skin.x & 65535u) * weights.x;
    transform += joint(skin.x >> 16u) * weights.y;
    transform += joint(skin.y & 65535u) * weights.z;
    transform += joint(skin.y >> 16u) * weights.w;

    uint first = i * 3u;
    vec3 point = uintBitsToFloat(uvec3(source[first], source[first + 1u], source[first + 2u]));
    uvec3 position = floatBitsToUint(vec4(point, 1.0) * transform);
    result[first] = position.x;
    result[first + 1u] = position.y;
    result[first + 2u] = position.z;

    uint offset = params.count * 3u + params.directions * i;
    vec3 normal = decodeDirection(source[offset], false);
    result[offset] = encodeSkinned(normalize(vec4(normal, 0.0) * transform), 0.0);
    if (params.directions == 2u) {
        uint packed = source[offset + 1u];
        vec3 tangent = decodeDirection(packed, true);
        float handedness = (packed & 0x80000000u) == 0u ? -1.0 : 1.0;
        result[offset + 1u] = encodeSkinned(normalize(vec4(tangent, 0.0) * transform), handedness);
    }
}
)GLSL";
