#include "xa_keys.h"
#include <cstring>

void aa::decode_keys(const uint8_t* bytes, keyframe* keys, const key_block* blocks, int count)
{
    // XA tracks can start unaligned and have two unused floats after the quaternion.
    constexpr auto stride = 52;
    constexpr auto position_offset = 28;
    for (auto i = 0; i < count; ++i)
    {
        const auto& block = blocks[i];
        const auto* source = bytes + block.source_bytes;
        for (auto j = 0; j < block.count; ++j, source += stride)
        {
            auto& key = keys[block.destination + j];
            std::memcpy(&key.frame, source, sizeof(key.frame));
            std::memcpy(&key.rotation, source + sizeof(key.frame), sizeof(Quaternion));
            std::memcpy(&key.position, source + position_offset, sizeof(Vector3));
            std::memcpy(&key.scale, source + position_offset + sizeof(Vector3), sizeof(Vector3));
            key.rotation *= 1.f / key.rotation.length();
        }
    }
}
