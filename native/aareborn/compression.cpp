#include "compression.h"
#include "core/io/compression.h"
#include <zstd.h>

namespace
{
    int64_t decode_zstd(uint8_t* destination, int32_t capacity, const uint8_t* source, int32_t length)
    {
        return Compression::decompress(destination, capacity, source, length, Compression::MODE_ZSTD);
    }

    struct CompressionApi
    {
        decltype(&decode_zstd) decode = decode_zstd;
        decltype(&ZSTD_createCCtx) create_encoder = ZSTD_createCCtx;
        decltype(&ZSTD_compressCCtx) compress = ZSTD_compressCCtx;
        decltype(&ZSTD_freeCCtx) free_encoder = ZSTD_freeCCtx;
    };
}

const void* aa::compression_api()
{
    static constexpr CompressionApi api;
    return &api;
}
