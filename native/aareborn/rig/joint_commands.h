#pragma once
#include <cstdint>

namespace aa
{
    enum class command : int32_t
    {
        create = 0,
        clear = 2,
        parent = 3,
        world_pose = 4,
        pose = 5,
        global = 6,
        rest = 7,
        rest_offset = 8,
        hair_root = 9,
        set_global = 10,
        set_rest = 11,
        position = 12,
        rotation = 13,
        scale = 14,
        set_position = 15,
        set_rotation = 16,
        reset = 17,
        publish = 19,
        bind = 20,
        pick = 29,
        add = 30,
        link = 31,
        fit = 36,
        append = 37,
        matches = 38,
        model_pose = 39,
        poses = 40,
        globals = 41,
        solve_limb = 44,
        bind_expressions = 45,
        thumbnail = 52,
        chain = 55,
        joint_state = 57,
        offsets = 59,
        rotate_joint = 60,
        capture_limb = 61,
        resolve_limb = 63,
        reset_adjustment = 64,
        slider_slots = 65,
        read_globals = 66,
        camera_focus = 69,
        mount = 70,
        matches_layout = 73,
        parent_indices = 74,
        capture_offsets = 80
    };

    struct joint_request
    {
        uint64_t id;
        command action;
        int32_t joint;
        int64_t argument;
        void* fields;
    };

    int64_t joint_command(const joint_request& request);
}
