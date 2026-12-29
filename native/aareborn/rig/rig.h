#pragma once
#include "hierarchy.h"
#include <memory>

#include "core/object/ref_counted.h"
#include "core/math/transform_3d.h"
#include "core/templates/rid.h"

class MeshInstance3D;
class Skin;

namespace aa
{
    enum class expression_op : int32_t
    {
        scale_x = 0,
        scale_xz = 1,
        offset_x = 2
    };

    struct expression_joint
    {
        int32_t index;
        expression_op operation;
    };

    struct local_pose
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

    inline uint64_t joint_mask(int index)
    {
        // Aliases on large skins only cause a conservative redispatch.
        return static_cast<uint64_t>(1) << (index % 64);
    }

    struct gpu_palette;
    struct campus_binding;
    struct campus_detail;
    struct campus_garment;
}

class AACharacterRig : public RefCounted, public aa::bone_hierarchy<aa::local_pose, Transform3D>
{
        GDCLASS(AACharacterRig, RefCounted);
        friend struct aa::gpu_palette;

        struct skin_binding
        {
            ObjectID skin;
            RID palette;
            std::vector<Transform3D> transforms;
            uint64_t published = 0;
            uint64_t generation = 1;
            int changed_begin = 0, changed_end = 0;
            uint64_t changed_joints = 0;
            uint64_t submitted_frame = UINT64_MAX;
            std::vector<ObjectID> dynamic_meshes;
            std::weak_ptr<aa::gpu_palette> gpu;
        };

        std::vector<skin_binding> bindings_;
        const skin_binding* find_binding(const Skin& skin) const;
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

        ObjectID spatial;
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

        std::vector<aa::expression_joint> expression;
        std::vector<rig_mount> mounts;
        uint64_t head_frame = UINT64_MAX;
        // Body rigs hold the authored placement. Attached rigs hold the display correction.
        Transform3D head_transform;
        bool head_is_offset = false;
        void place_mounts(bool display = false);
        void publish();

        const std::vector<Transform3D>& palette(Skin& skin, std::vector<Transform3D>& fallback);
        std::shared_ptr<aa::gpu_palette> acquire_palette(const Ref<Skin>& skin);
        bool attach(uint64_t instance);
        ~AACharacterRig() override;
};
