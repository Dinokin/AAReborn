#pragma once
#include <cstdint>

namespace aa
{
    struct detail_binding;
    struct detail_frame;

    int bind_campus_detail(uint64_t rig_id, const detail_binding& input, int count, uint64_t source_id);
    int campus_detail_batch(detail_frame* frames, int count);
    const void* campus_api();
}
