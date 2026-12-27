#pragma once
#include "core/math/transform_3d.h"

namespace aa::pose
{
    struct Frame
    {
        Transform3D local;
        Transform3D global;
        int32_t parent;
        int32_t changed;
        Transform3D rest;
        int32_t slot;
    };

    struct LocalSlot
    {
        Transform3D pose;
        int32_t active;
    };

    static_assert(sizeof(Frame) == 156 && sizeof(LocalSlot) == 52);

    struct Mapping
    {
        Frame* frames;
        LocalSlot* locals;
        int32_t count, first, waist;
        Vector3 scale;
    };

    static_assert(sizeof(Mapping) == 40);
}
