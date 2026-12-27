#pragma once
#include "rig/rig.h"

namespace aa
{
    struct camera_performer
    {
        uint64_t rig, node, pivot;
        Vector3 offset, reference;
        int focus_group, has_reference;
        int bones[7];
        int clearance;
    };

    static_assert(sizeof(camera_performer) == 88);

    struct camera_focus
    {
        Transform3D world;
        Basis basis;
        Vector3 offset, current, rest, reference, pivot;

        void accumulate(AACharacterRig& rig, int neck, int spine)
        {
            const int first = neck >= 0 ? neck : spine;
            const int second = spine >= 0 ? spine : first;
            const auto center = (rig.get_bone_global_pose(first).origin + rig.get_bone_global_pose(second).origin) * .5f;
            const auto origin = (rig.world<true>(first).origin + rig.world<true>(second).origin) * .5f;
            current += world.xform(center) + basis.xform(offset);
            rest += world.xform(origin);
            rest += reference - pivot;
        }
    };
}
