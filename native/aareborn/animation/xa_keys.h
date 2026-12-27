#pragma once
#include <cstdint>
#include "core/math/transform_3d.h"

namespace aa
{
    struct keyframe
    {
        int32_t frame;
        Quaternion rotation;
        Vector3 position, scale;
    };

    struct key_block
    {
        int32_t source_bytes, destination, count;
    };

    void decode_keys(const uint8_t* bytes, keyframe* keys, const key_block* blocks, int count);
}
