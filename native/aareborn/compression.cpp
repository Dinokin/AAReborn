#include "compression.h"
#include <cstdint>
#include <memory>
#include <zstd.h>

namespace
{
    size_t encode_zstd(uint8_t* destination, size_t capacity, const uint8_t* source, size_t length)
    {
        return ZSTD_compress(destination, capacity, source, length, ZSTD_CLEVEL_DEFAULT);
    }

    int64_t decode_zstd(uint8_t* destination, int32_t capacity, const uint8_t* source, int32_t length)
    {
        thread_local std::unique_ptr<ZSTD_DCtx, decltype(&ZSTD_freeDCtx)> decoder(ZSTD_createDCtx(), ZSTD_freeDCtx);
        if (!decoder)
            return -1;

        return static_cast<int64_t>(ZSTD_decompressDCtx(decoder.get(), destination, capacity, source, length));
    }

    struct CompressionApi
    {
        decltype(&decode_zstd) decode = decode_zstd;
        decltype(&ZSTD_createCCtx) create_encoder = ZSTD_createCCtx;
        decltype(&ZSTD_compressCCtx) compress = ZSTD_compressCCtx;
        decltype(&ZSTD_freeCCtx) free_encoder = ZSTD_freeCCtx;
        decltype(&ZSTD_compressBound) bound = ZSTD_compressBound;
        decltype(&encode_zstd) encode = encode_zstd;
    };
}

const void* aa::compression_api()
{
    static constexpr CompressionApi api;
    return &api;
}
