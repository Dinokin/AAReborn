#pragma once

#include <cstdint>

namespace aa
{
    struct OpusSource
    {
        const uint8_t* bytes;
        int32_t length;
        int32_t soundtrack;
    };

    struct OpusLength
    {
        int32_t frames;
        int32_t channels;
    };

    OpusLength read_opus(const OpusSource& source, int16_t* pcm, int32_t capacity, uint64_t stream_id);
}
