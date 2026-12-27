#pragma once

#include "scene/3d/mesh_instance_3d.h"
#include <algorithm>

namespace aa::rendering
{
    inline void set_weight(MeshInstance3D& mesh, int slot, float weight)
    {
        if (mesh.get_blend_shape_value(slot) != weight)
            mesh.set_blend_shape_value(slot, weight);
    }

    inline void set_weights(uint64_t handle, int offset, const float* weights, int count)
    {
        auto* mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(handle));
        if (!mesh)
            return;

        count = std::min(count, mesh->get_blend_shape_count() - offset);
        for (auto i = 0; i < count; ++i)
            set_weight(*mesh, offset + i, weights[i]);
    }
}
