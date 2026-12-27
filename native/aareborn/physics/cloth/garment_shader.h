#pragma once

constexpr auto garment_shader = R"GLSL(
#version 450
layout(local_size_x = 64) in;

struct Vertex {
    uvec3 face;
    float signBit;
    vec4 weights;
    vec4 offset;
    vec4 normal;
};

layout(set = 0, binding = 0, std430) readonly buffer Bindings { Vertex vertices[]; };
layout(set = 0, binding = 1, std430) readonly buffer Particles { float positions[]; };
layout(set = 0, binding = 2, std430) writeonly buffer Surface { uint outputWords[]; };
layout(set = 0, binding = 3, std430) readonly buffer Skin { uint joints[]; };
layout(push_constant, std430) uniform Params {
    uint count;
    uint stride;
    float units;
    uint pairs;
    uint palette;
    uint hip;
    uint reserved1;
    uint reserved2;
} params;

vec3 particle(uint index) {
    uint first = index * 3u;
    return vec3(positions[first], positions[first + 1u], positions[first + 2u]);
}

vec3 unitOr(vec3 direction, vec3 fallback) {
    precise float squared = dot(direction, direction);
    return squared <= 1.17549435e-38 ? fallback : direction / sqrt(squared);
}

mat3 surfaceFrame(vec3 edge, vec3 other) {
    precise vec3 x = unitOr(edge, vec3(1, 0, 0));
    precise vec3 z = cross(x, other);
    if (dot(z, z) <= 1.17549435e-38)
        z = abs(x.x) > abs(x.y) ? vec3(x.z, 0, -x.x) : vec3(0, x.z, -x.y);
    z = normalize(z);
    return mat3(x, cross(z, x), z);
}

uint packDirection(vec3 direction, float handedness) {
    precise vec3 unit = direction / max(dot(abs(direction), vec3(1)), 1e-12);
    precise vec2 encoded = unit.xy;
    if (unit.z < 0.0)
        encoded = (1.0 - abs(unit.yx)) * mix(vec2(1), vec2(-1), lessThan(floatBitsToInt(unit.xy), ivec2(0)));
    encoded = 0.5 + encoded * 0.5;
    if (handedness != 0.0)
        encoded.y = 0.5 + sign(handedness) * 0.5 * max(encoded.y, 1.0 / 32767.0);
    uvec2 packed = uvec2(encoded * 65535.0);
    return packed.x | (packed.y << 16);
}

mat3x4 jointTransform(uint joint) {
    uint start = params.palette + joint * 12u;
    mat3x4 pose;
    for (uint j = 0; j < 3u; ++j) {
        pose[j] = vec4(particle(start / 3u + j), positions[start + 9u + j]);
    }
    return pose;
}

mat3x4 skinMatrix(uint index) {
    uint start = index * params.pairs * 2u;
    mat3x4 transform = mat3x4(0);
    for (uint j = 0; j < params.pairs; ++j) {
        uint pair = joints[start + j];
        vec2 weights = unpackUnorm2x16(joints[start + params.pairs + j]);
        if (weights.x != 0.0)
            transform += weights.x * jointTransform(pair & 0xffffu);
        if (weights.y != 0.0)
            transform += weights.y * jointTransform(pair >> 16u);
    }
    return transform;
}

// Preserve the intermediate quantization used by the standard skinning pass.
vec3 decodeDirection(uint encoded, bool tangent) {
    vec2 oct = 2.0 * unpackUnorm2x16(encoded) - 1.0;
    if (tangent)
        oct.y = abs(oct.y) * 2.0 - 1.0;
    vec3 v = vec3(oct, 1.0 - abs(oct.x) - abs(oct.y));
    v.xy -= max(0.0, -v.z) * sign(v.xy);
    return normalize(v);
}

uint encodeSkinned(vec3 direction, float handedness) {
    vec3 unit = direction / dot(abs(direction), vec3(1));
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

void main() {
    uint index = gl_GlobalInvocationID.x;
    if (index >= params.count)
        return;

    Vertex v = vertices[index];
    precise vec3 point = v.offset.xyz;
    precise vec3 normal = v.normal.xyz;
    precise vec3 tangent = vec3(v.weights.w, v.offset.w, v.normal.w);
    if (v.face.x != 0xffffffffu) {
        vec3 a = particle(v.face.x);
        vec3 b = particle(v.face.y);
        vec3 c = particle(v.face.z);
        precise mat3 rotation = surfaceFrame(b - a, c - a);
        point = (a * v.weights.x + b * v.weights.y + c * v.weights.z + rotation * point) / params.units;
        normal = rotation * normal;
        tangent = rotation * tangent;
    }
    // An unmapped dynamic vertex still has its original influence in weights.x.
    mat3x4 skin = (v.face.x != 0xffffffffu || v.weights.x > 0.0) ? jointTransform(params.hip) : skinMatrix(index);
    point = vec4(point, 1.0) * skin;
    normal = normalize(vec4(decodeDirection(packDirection(normal, 0.0), false), 0.0) * skin);
    tangent = normalize(vec4(decodeDirection(packDirection(tangent, v.signBit), true), 0.0) * skin);
    uint first = index * 3u;
    outputWords[first] = floatBitsToUint(point.x);
    outputWords[first + 1u] = floatBitsToUint(point.y);
    outputWords[first + 2u] = floatBitsToUint(point.z);
    uint directions = params.count * 3u + index * params.stride;
    if (params.stride != 0u)
        outputWords[directions] = encodeSkinned(normal, 0.0);
    if (params.stride == 2u)
        outputWords[directions + 1u] = encodeSkinned(tangent, v.signBit);
}
)GLSL";
