#pragma once
#include "hierarchy.h"
#include <memory>

struct garment_state;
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

namespace aa { struct campus_binding; }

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
        };

        std::vector<skin_binding> bindings_;
        void skin_changed(int64_t skin);
        bool upload(skin_binding& binding);

    protected:
        static void _bind_methods() {}

    public:
        struct rig_mount
        {
            uint64_t instance;
            int index;
        };

        std::shared_ptr<garment_state> garment;
        int capture_garment(void* output, int capacity);
        int fit_garment(void* input);
        bool step_garment(void* frame);
        bool flush_garment();
        std::shared_ptr<aa::campus_binding> campus;
        std::vector<aa_expression_joint> expression;
        std::vector<rig_mount> mounts;
        void publish();
        void geometry_changed(ObjectID skin);
        void palette(Skin& skin, Transform3D* output);
        bool pick(MeshInstance3D& mesh, aa_ray& ray);
        bool attach(uint64_t instance);
        ~AACharacterRig() override;
};

namespace aa
{
    enum class command : int32_t
    {
        create = 0,
        clear = 2,
        parent = 3,
        pose = 5,
        global = 6,
        rest = 7,
        global_rest = 8,
        set_pose = 9,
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
        begin = 32,
        restore = 33,
        geometry_changed = 34,
        children = 35,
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
        expression = 46,
        campus = 47,
        fit_garment = 48,
        step_garment = 49,
        clear_garment = 50,
        capture_garment = 51,
        thumbnail = 52,
        bind_campus = 53,
        parents = 54,
        chain = 55,
        blend_poses = 56,
        joint_state = 57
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
