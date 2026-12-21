#pragma once

#include "core/math/transform_3d.h"

namespace aa
{
    struct HeadPiece
    {
        uint64_t instance;
        int32_t bone;
        Transform3D rest;
    };

    struct HeadBinding
    {
        uint64_t body;
        Transform3D inverse_neck;
        int32_t neck;
    };

    void move_head(const HeadBinding& binding, const HeadPiece* pieces, int count, int reset);
    void place_head(const Transform3D& delta, const HeadPiece* pieces, int count, int reset);
    const void* encounter_api();
}
