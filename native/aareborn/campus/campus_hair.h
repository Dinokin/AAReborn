#pragma once
#include <cstdint>

namespace aa::campus_hair
{
    struct hair;

    int32_t initialize(const hair& input);
    bool step_batch(const void* bindings, int count, uint32_t milliseconds);
}
