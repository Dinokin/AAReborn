#pragma once

constexpr auto skinning_shader = R"GLSL(
#version 450
layout(local_size_x = 64) in;

layout(set = 0, binding = 0, std430) readonly buffer Vertices { uint source[]; };
layout(set = 0, binding = 1, std430) readonly buffer Skin { uvec4 influences[]; };
layout(set = 0, binding = 2, std430) readonly buffer Palette { mat3x4 poses[]; };
layout(set = 0, binding = 3, std430) writeonly buffer OutputVertices { uint result[]; };
layout(push_constant, std430) uniform Parameters {
    uint count;
    uint directions;
    uint rigid_joint;
    uint padding;
} params;

)GLSL"
    #include "skinned_directions.h"
    R"GLSL(
mat3x4 vertexPose(uint i) {
    if (params.rigid_joint != 0xffffffffu)
        return poses[params.rigid_joint];

    uvec4 skin = influences[i];
    vec2 weights = unpackUnorm2x16(skin.z);
    mat3x4 pose = poses[skin.x & 65535u] * weights.x;
    if (weights.y != 0.0)
        pose += poses[skin.x >> 16u] * weights.y;
    if (skin.w != 0u) {
        vec2 tail = unpackUnorm2x16(skin.w);
        pose += poses[skin.y & 65535u] * tail.x;
        if (tail.y != 0.0)
            pose += poses[skin.y >> 16u] * tail.y;
    }

    return pose;
}

void main() {
    uint i = gl_GlobalInvocationID.x;
    if (i >= params.count)
        return;

    mat3x4 pose = vertexPose(i);
    // Blend three aligned vec4s in Transform3D memory order, then place the origin in the w lanes.
    mat3x4 transform = mat3x4(vec4(pose[0].xyz, pose[2].y),
                             vec4(pose[0].w, pose[1].xy, pose[2].z),
                             vec4(pose[1].zw, pose[2].xw));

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
