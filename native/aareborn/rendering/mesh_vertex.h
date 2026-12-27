#pragma once

#include "core/math/vector2.h"
#include "core/math/vector3.h"
#include <cstdint>

namespace aa::rendering
{
    struct MorphVertex
    {
        Vector3 position, normal;
    };

    struct Vertex
    {
        Vector3 position, normal;
        Vector2 uv;
        Vector3 weights;
        uint32_t bones;
    };

    static_assert(sizeof(Vertex) == 48);
    static_assert(sizeof(MorphVertex) == 24);
}
