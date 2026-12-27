#pragma once

#include "core/math/transform_3d.h"

namespace aa
{
    enum class HeadPieceKind : int32_t
    {
        Rig = 0,
        Rigid = 1,
        Glasses = 2
    };

    struct HeadPiece
    {
        uint64_t instance;
        HeadPieceKind kind;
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

    struct HeadPlacement;
    struct HeadOrigin;
    void submit_head(const HeadPlacement& placement, const Transform3D& pose, const HeadOrigin* origin);
}
