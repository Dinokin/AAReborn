#include "rig_api.h"
#include "head_placement.h"
#include "joint_commands.h"
#include "rig.h"
#include "../animation/pose_mapping.h"
#include "core/config/engine.h"

namespace
{
    using aa::pose::Frame;
    using aa::pose::LocalSlot;
    using aa::pose::Mapping;
}

#include "photo_pose.inl"
#include "pose_submission.inl"

namespace
{
    void compose_frame(const Transform3D& parent, const Transform3D& local, int relative, Transform3D& output)
    {
        output = aa::compose(relative ? parent.affine_inverse() : parent, local);
    }

    struct RigApi
    {
        decltype(&submit) submit_bones = submit;
        decltype(&aa::submit_head) place_head_pieces = aa::submit_head;
        decltype(&aa::joint_command) joint = aa::joint_command;
        decltype(&submit_indexed) indexed = submit_indexed;
        decltype(&aa::move_head) head = aa::move_head;
        decltype(&adjust_photo) photo = adjust_photo;
        decltype(&compose_frame) compose = compose_frame;
        decltype(&rotate_photo) rotate_joint = rotate_photo;
    };
}

const void* aa::rig_api()
{
    static constexpr RigApi api;
    return &api;
}
