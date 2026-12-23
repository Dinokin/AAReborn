#pragma once
#include "hierarchy.h"
#include <memory>

#include "core/object/ref_counted.h"
#include "core/math/transform_3d.h"
#include "core/templates/rid.h"

class MeshInstance3D;
class Skin;

enum class aa_expression_op : int32_t
{
    scale_x = 0,
    scale_xz = 1,
    offset_x = 2
};

struct aa_expression_joint
{
    int32_t index;
    aa_expression_op operation;
};

struct aa_ray
{
    Vector3 start, end, point;
};

struct aa_local_pose
{
    Quaternion rotation;
    Vector3 scale {1, 1, 1};
    Transform3D local;
    bool dirty = false;
    bool saved = false;

    void assign(const Transform3D& pose)
    {
        rotation = pose.basis.get_rotation_quaternion();
        scale = pose.basis.get_scale();
        local.origin = pose.origin;
        dirty = true;
    }

    const Transform3D& matrix()
    {
        if (dirty)
        {
            local.basis.set_quaternion_scale(rotation, scale);
            dirty = false;
        }

        return local;
    }
};

namespace aa
{
    struct campus_binding;
    struct campus_detail;
    struct campus_garment;
    struct sequence_poses;
}

class AACharacterRig : public RefCounted, public aa::bone_hierarchy<aa_local_pose, Transform3D>
{
        GDCLASS(AACharacterRig, RefCounted);

        struct skin_binding
        {
            ObjectID skin;
            RID palette;
            std::vector<Transform3D> transforms;
            uint64_t published = 0;
            uint64_t submitted_frame = UINT64_MAX;
            std::vector<ObjectID> dynamic_meshes;
        };

        std::vector<skin_binding> bindings_;
        void skin_changed(int64_t skin);
        void geometry_changed(int64_t mesh);
        bool upload(skin_binding& binding);

    protected:
        static void _bind_methods() {}

    public:
        struct rig_mount
        {
            uint64_t instance;
            int index, simulation_only;
        };

        const Transform3D& get_bone_global_rest(int index)
        {
            return world<true>(index);
        }

        std::shared_ptr<aa::campus_binding> campus;
        std::shared_ptr<aa::campus_detail> detail;
        std::shared_ptr<aa::campus_garment> pending_garment;

        void set_motion(int index, const Vector3& position, const Quaternion& rotation)
        {
            const auto& current = poses[index];
            if (current.local.origin == position && current.rotation == rotation)
                return;

            auto& pose = modify(index);
            pose.local.origin = position;
            pose.rotation = rotation;
            pose.dirty = true;
        }

        std::shared_ptr<aa::sequence_poses> sequence;
        std::vector<aa_expression_joint> expression;
        std::vector<rig_mount> mounts;
        uint64_t head_frame = UINT64_MAX;
        Transform3D head_offset;
        void place_mounts(bool display = false);
        void publish();

        const std::vector<Transform3D>& palette(Skin& skin, std::vector<Transform3D>& fallback);
        bool pick(MeshInstance3D& mesh, aa_ray& ray);
        bool attach(uint64_t instance);
        ~AACharacterRig() override;
};

namespace aa
{
    struct joint_expression
    {
        float scale_x, offset_x, scale_xz;
        int32_t offset_only;
    };

    void apply_expression(AACharacterRig& rig, const joint_expression& input);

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

    enum class command : int32_t
    {
        create = 0,
        clear = 2,
        parent = 3,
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
        set_poses = 42,
        set_motions = 43,
        solve_limb = 44,
        bind_expressions = 45,
        campus = 47,
        thumbnail = 52,
        bind_campus = 53,
        parents = 54,
        chain = 55,
        joint_state = 57,
        restore_poses = 58,
        offsets = 59,
        rotate_joint = 60,
        capture_limb = 61,
        capture_joints = 62,
        resolve_limb = 63,
        reset_adjustment = 64,
        slider_slots = 65,
        read_globals = 66,
        camera_focus = 69,
        mount = 70,
        encounter_focus = 71,
        campus_frames = 72,
        matches_layout = 73,
        parent_indices = 74,
        head_roots = 75,
        bind_campus_detail = 76,
        campus_detail_batch = 77,
        campus_clocks = 78,
        campus_poses = 79
    };

    struct joint_request
    {
        uint64_t id;
        command action;
        int32_t joint;
        int64_t argument;
        void* fields;
    };

    int bind_campus_detail(AACharacterRig& rig, const joint_request& request);
    bool campus_detail_batch(void* frames, int count);
    int64_t joint_command(const joint_request& request);
}
