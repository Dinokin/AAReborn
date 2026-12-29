#include "joint_commands.h"
#include "rig.h"
#include "../camera_focus.h"
#include "limb.h"
#include "core/math/face3.h"
#include "scene/3d/mesh_instance_3d.h"
#include "scene/resources/3d/skin.h"
#include "servers/rendering/rendering_server.h"
#include <algorithm>
#include <cfloat>

#include "picking.inl"

namespace aa
{
    #include "limb_binding.inl"

    struct joint_pose
    {
        int index;
        Transform3D local;
    };

    struct joint_rotation
    {
        Transform3D initial;
        Vector3 degrees;
    };

    static_assert(sizeof(joint_rotation) == 60);

    struct chain_request
    {
        int32_t middle, end;
        Transform3D parent, root;
        Vector3 middle_position, end_position;
    };

    struct joint_state
    {
        Transform3D parent;
        Vector3 position;
        Quaternion rotation;
        Vector3 scale;
    };

    static_assert(sizeof(chain_request) == 128 && sizeof(joint_state) == 88);

    static_assert(sizeof(joint_pose) == 52);

    struct fitted_joint
    {
        Transform3D global;
        int index;
        int parent;
    };

    struct pose_target
    {
        Transform3D pose;
        int enabled;
    };

    struct fit_batch
    {
        fitted_joint* frames;
        const joint_pose* sliders;
    };

    static bool fit(AACharacterRig& rig, const fit_batch& batch, int count, int slider_count)
    {
        auto frames = batch.frames;
        Transform3D inverse;
        int previous = -1;
        for (auto i = 0; i < count; ++i)
        {
            auto& frame = frames[i];
            if (frame.index < 0 || frame.index > rig.get_bone_count())
                return false;
            if (frame.index == rig.get_bone_count())
                rig.add();
            if (!rig.link(frame.index, frame.parent))
                return false;

            if (frame.parent != previous)
            {
                previous = frame.parent;
                inverse = previous >= 0 ? rig.world<true>(previous).affine_inverse() : Transform3D();
            }
            auto local = frame.parent >= 0 ? inverse * frame.global : frame.global;
            rig.set_rest(frame.index, local);
            rig.set_bone_pose(frame.index, local);
            frame.global = inverse;
        }

        for (auto i = 0; i < slider_count; ++i)
        {
            const auto& slider = batch.sliders[i];
            auto& inverse = frames[slider.index].global;
            inverse = compose(inverse, slider.local);
        }

        return true;
    }

    static void apply_model_pose(AACharacterRig& rig, const pose_target* frames)
    {
        for (auto bone = 0; bone < rig.get_bone_count(); ++bone)
            rig.set_bone_pose(bone, rig.rest(bone));

        for (auto bone = 0; bone < rig.get_bone_count(); ++bone)
        {
            if (!frames[bone].enabled)
                continue;

            int parent = rig.get_bone_parent(bone);
            auto local = frames[bone].pose;
            if (parent >= 0)
            {
                auto& base = frames[parent].enabled ? frames[parent].pose : rig.get_bone_global_pose(parent);
                local = compose(base.affine_inverse(), local);
            }

            rig.set_bone_pose(bone, local);
        }
    }

    // GodotSharp stores Basis as three rows, just like the engine.
    static_assert(sizeof(Transform3D) == 48 && sizeof(Quaternion) == 16);
    static_assert(sizeof(fitted_joint) == 56 && sizeof(pose_target) == 52);
    static_assert(sizeof(joint_request) == 32 && sizeof(AACharacterRig::rig_mount) == 16);

    int64_t joint_command(const joint_request& request)
    {
        if (request.action == command::create)
        {
            auto owner = ObjectDB::get_instance<Node>(ObjectID(request.id));
            if (!owner)
                return -1;

            Ref<AACharacterRig> instance;
            instance.instantiate();
            instance->spatial = owner->get_instance_id();
            owner->set_meta(SNAME("_aa_rig"), instance);
            return instance->get_instance_id();
        }

        if (request.action == command::slider_slots)
        {
            struct slot
            {
                uint64_t handle;
                int index;
                Transform3D origin;
            };
            struct slots
            {
                const slot* frames;
                slot* binds;
                Transform3D modifier;
            };
            static_assert(sizeof(slot) == 64 && sizeof(slots) == 64);
            auto& batch = *static_cast<const slots*>(request.fields);
            for (int i = request.joint - 1; i >= 0; --i)
            {
                const auto& frame = batch.frames[i];
                auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(frame.handle));
                if (!rig)
                    continue;

                const auto rest = compose(frame.origin, batch.modifier);
                rig->set_rest(frame.index, rest);
                rig->set_bone_pose(frame.index, rest);
            }

            auto active = 0;
            for (int i = static_cast<int>(request.argument) - 1; i >= 0; --i)
            {
                auto& bind = batch.binds[i];
                auto* skin = ObjectDB::get_instance<Skin>(ObjectID(bind.handle));
                if (!skin)
                {
                    bind.handle = 0;
                    continue;
                }

                skin->set_bind_pose(bind.index, compose(bind.origin, batch.modifier));
                ++active;
            }

            return active;
        }

        if (request.action == command::pick)
        {
            pick_candidates(request);
            return 0;
        }

        if (request.action == command::solve_limb)
        {
            static_assert(sizeof(editor_limb) == 504);
            return static_cast<editor_limb*>(request.fields)->solve();
        }

        auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(request.id));
        if (!rig)
            return -1;

        int index = request.joint;
        auto f = static_cast<Transform3D*>(request.fields);
        if (request.action >= command::parent && request.action <= command::set_rotation && (index < 0 || index >= rig->get_bone_count()))
            return -1;

        switch (request.action)
        {
            case command::mount:
            {
                auto* node = ObjectDB::get_instance<Node3D>(ObjectID(static_cast<uint64_t>(request.argument)));
                if (node && static_cast<unsigned>(index) < static_cast<unsigned>(rig->get_bone_count()))
                {
                    const auto& pose = rig->get_bone_global_pose(index);
                    if (node->get_transform() != pose)
                        node->set_transform(pose);
                }

                break;
            }
            case command::slider_slots:
                return -1;
            case command::read_globals:
            {
                auto* joints = static_cast<joint_pose*>(request.fields);
                for (auto i = 0; i < index; ++i)
                {
                    if (static_cast<unsigned>(joints[i].index) >= static_cast<unsigned>(rig->get_bone_count()))
                        return -1;

                    joints[i].local = rig->get_bone_global_pose(joints[i].index);
                }
                break;
            }
            case command::camera_focus:
                static_cast<camera_focus*>(request.fields)->accumulate(*rig, index, static_cast<int>(request.argument));
                break;
            case command::thumbnail:
            {
                auto skin = ObjectDB::get_instance<Skin>(ObjectID(static_cast<uint64_t>(request.argument)));
                if (!skin)
                    return -1;

                auto server = RenderingServer::get_singleton();
                RID handle = RID::from_uint64(*static_cast<uint64_t*>(request.fields));
                int count = skin->get_bind_count();
                server->skeleton_allocate_data(handle, count);
                for (auto bind = 0; bind < count; ++bind)
                {
                    int bone = skin->get_bind_bone(bind);
                    if (bone < 0 || bone >= rig->get_bone_count())
                        return -1;

                    server->skeleton_bone_set_transform(handle, bind, compose(rig->get_bone_global_pose(bone), skin->get_bind_pose(bind)));
                }
                break;
            }
            case command::bind_expressions:
            {
                const auto* bones = static_cast<const expression_joint*>(request.fields);
                for (auto i = 0; i < index; ++i)
                {
                    if (bones[i].index < 0 || bones[i].index >= rig->get_bone_count())
                        return -1;
                }

                rig->expression.resize(index);
                if (index)
                    std::copy_n(bones, index, rig->expression.begin());
                break;
            }
            case command::pick:
                return -1;
            case command::fit:
                return fit(*rig, *static_cast<const fit_batch*>(request.fields), index, static_cast<int>(request.argument)) ? 0 : -1;
            case command::append:
            case command::matches:
            case command::matches_layout:
            {
                auto source = ObjectDB::get_instance<AACharacterRig>(ObjectID(static_cast<uint64_t>(request.argument)));
                if (!source)
                    return -1;
                if (request.action != command::append)
                    return rig->matches(*source, index, request.action == command::matches);

                return index == rig->get_bone_count() && rig->append(*source) ? 0 : -1;
            }
            case command::model_pose:
                if (index != rig->get_bone_count())
                    return -1;
                if (request.argument)
                {
                    const auto* targets = static_cast<const pose_target*>(request.fields);
                    for (auto bone = 0; bone < index; ++bone)
                    {
                        if (!targets[bone].enabled)
                            continue;

                        const int parent = rig->get_bone_parent(bone);
                        if (parent >= 0 && !targets[parent].enabled)
                            return -1;

                        const auto& pose = targets[bone].pose;
                        const auto local = parent < 0 ? pose : compose(targets[parent].pose.affine_inverse(), pose);
                        rig->set_rest(bone, local);
                        rig->set_bone_pose(bone, local);
                    }
                }
                else
                {
                    apply_model_pose(*rig, static_cast<pose_target*>(request.fields));
                }
                break;
            case command::poses:
            case command::globals:
                if (request.argument != rig->get_bone_count())
                    return -1;
                for (auto bone = 0; bone < request.argument; ++bone)
                    f[bone] = request.action == command::globals ? rig->get_bone_global_pose(bone) : rig->get_bone_pose(bone);
                break;
            case command::solve_limb:
            case command::create:
                return -1;
            case command::clear:
                rig->campus.reset();
                if (!request.argument)
                    rig->detail.reset();

                rig->expression.clear();
                rig->head_frame = UINT64_MAX;
                rig->head_is_offset = false;
                rig->clear_joints();
                break;
            case command::parent:
                return rig->get_bone_parent(index) + 1;
            case command::world_pose:
            {
                auto* spatial = ObjectDB::get_instance<Node3D>(rig->spatial);
                if (!spatial)
                    return -1;

                *f = compose(spatial->get_global_transform(), rig->get_bone_global_pose(index));
                break;
            }
            case command::pose:
                *f = rig->get_bone_pose(index);
                break;
            case command::global:
                *f = rig->get_bone_global_pose(index);
                break;
            case command::rest:
                if (request.argument > rig->get_bone_count() - index)
                    return -1;
                for (auto i = 0; i < request.argument; ++i)
                    f[i] = rig->rest(index + i);
                break;
            case command::rest_offset:
                *f = compose(rig->world<true>(index), f->affine_inverse());
                break;
            case command::hair_root:
                if (request.argument)
                    for (auto bone = 0; bone < rig->get_bone_count(); ++bone)
                    {
                        if (bone != index)
                            rig->set_bone_pose(bone, rig->rest(bone));
                    }

                rig->set_bone_pose(index, compose(*f, rig->rest(index)));
                break;
            case command::parent_indices:
                if (index != rig->get_bone_count())
                    return -1;

                for (auto bone = 0; bone < index; ++bone)
                    static_cast<int*>(request.fields)[bone] = rig->get_bone_parent(bone);

                break;
            case command::chain:
            {
                auto& chain = *static_cast<chain_request*>(request.fields);
                int count = rig->get_bone_count();
                if (index < 0 || index >= count || chain.middle < 0 || chain.middle >= count || chain.end < 0 || chain.end >= count)
                    return -1;

                int parent = rig->get_bone_parent(index);
                chain.parent = parent < 0 ? Transform3D() : rig->get_bone_global_pose(parent);
                chain.root = rig->get_bone_pose(index);
                chain.middle_position = rig->get_bone_global_pose(chain.middle).origin;
                chain.end_position = rig->get_bone_global_pose(chain.end).origin;
                break;
            }
            case command::joint_state:
            {
                if (index < 0 || index >= rig->get_bone_count())
                    return -1;

                int parent = rig->get_bone_parent(index);
                const auto& pose = rig->poses[index];
                *static_cast<joint_state*>(request.fields) = {parent < 0 ? Transform3D() : rig->get_bone_global_pose(parent), pose.local.origin, pose.rotation, pose.scale};
                break;
            }
            case command::resolve_limb:
                resolve_limb(*rig, *static_cast<limb_bones*>(request.fields), index);
                break;
            case command::reset_adjustment:
            {
                if (!request.argument)
                {
                    f->origin = Vector3();
                    return !f->basis.is_equal_approx(Basis());
                }

                const Vector3 scale = f->basis.get_scale();
                f->basis = Basis::from_scale(scale);

                return !scale.is_equal_approx(Vector3(1, 1, 1)) || f->origin != Vector3();
            }
            case command::capture_limb:
                return capture_limb(*rig, *static_cast<limb_capture*>(request.fields));
            case command::rotate_joint:
            {
                const auto& edit = *static_cast<const joint_rotation*>(request.fields);
                Transform3D pose = edit.initial;
                pose.basis *= Basis::from_euler(edit.degrees * (static_cast<float>(Math::PI) / 180));
                rig->set_bone_pose(index, pose);
                break;
            }
            case command::capture_offsets:
            {
                struct offset_capture
                {
                    joint_pose* joints;
                    const Transform3D* baseline;
                    int waist;
                    Vector3 scale;
                };
                static_assert(sizeof(offset_capture) == 32);
                if (index != rig->get_bone_count())
                    return -1;

                const auto& capture = *static_cast<const offset_capture*>(request.fields);
                auto count = 0;
                for (auto bone = 0; bone < index; ++bone)
                {
                    const auto& current = rig->get_bone_pose(bone);
                    const auto& start = capture.baseline ? capture.baseline[bone] : rig->rest(bone);
                    const bool moved = capture.baseline ? !start.is_equal_approx(current) : start != current;
                    const bool adjusted = request.argument && capture.joints[bone].index >= 0;
                    if (!moved && !adjusted)
                        continue;

                    Transform3D offset = adjusted ? capture.joints[bone].local : Transform3D();
                    if (moved && !Math::is_zero_approx(start.basis.determinant()))
                    {
                        auto change = compose(start.affine_inverse(), current);
                        if (bone == capture.waist)
                        {
                            // The renderer scales the waist after applying photo adjustments.
                            const Transform3D scale(Basis::from_scale(capture.scale), Vector3());
                            change = compose(compose(scale, change), scale.affine_inverse());
                        }

                        offset = adjusted ? compose(offset, change) : change;
                    }

                    if (capture.baseline ? !offset.is_equal_approx(Transform3D()) : offset != Transform3D())
                        capture.joints[count++] = {bone, offset};
                }

                return count;
            }
            case command::offsets:
            {
                const auto* joints = static_cast<const joint_pose*>(request.fields);
                for (auto i = 0; i < index; ++i)
                {
                    const auto& joint = joints[i];
                    rig->set_bone_pose(joint.index, compose(rig->rest(joint.index), joint.local));
                }
                break;
            }
            case command::set_global:
            {
                int parent = rig->get_bone_parent(index);
                auto pose = *f;
                rig->set_bone_pose(index, parent < 0 ? pose : compose(rig->get_bone_global_pose(parent).affine_inverse(), pose));
                break;
            }
            case command::set_rest:
                rig->set_rest(index, *f);
                break;
            case command::position:
                *reinterpret_cast<Vector3*>(f) = rig->poses[index].local.origin;
                break;
            case command::rotation:
                *reinterpret_cast<Quaternion*>(f) = rig->poses[index].rotation;
                break;
            case command::scale:
                *reinterpret_cast<Vector3*>(f) = rig->poses[index].scale;
                break;
            case command::set_position:
                if (rig->poses[index].local.origin != *reinterpret_cast<Vector3*>(f))
                    rig->modify(index).local.origin = *reinterpret_cast<Vector3*>(f);
                break;
            case command::set_rotation:
            {
                if (rig->poses[index].rotation == *reinterpret_cast<Quaternion*>(f))
                    break;
                auto& pose = rig->modify(index);
                pose.rotation = *reinterpret_cast<Quaternion*>(f);
                pose.dirty = true;
                break;
            }
            case command::reset:
                for (auto bone = 0; bone < rig->get_bone_count(); ++bone)
                    rig->set_bone_pose(bone, rig->rest(bone));
                break;
            case command::publish:
            {
                enum class Publication : int64_t
                {
                    publish = 0,
                    register_only = 1,
                    place_mounts = 2
                };
                if (index >= 0)
                {
                    rig->mounts.resize(index);
                    if (index)
                        std::copy_n(static_cast<const AACharacterRig::rig_mount*>(request.fields), index, rig->mounts.begin());
                }
                switch (static_cast<Publication>(request.argument))
                {
                    case Publication::publish:
                        rig->begin();
                        rig->publish();
                        rig->restore();
                        break;
                    case Publication::register_only:
                        break;
                    case Publication::place_mounts:
                        rig->place_mounts();
                        break;
                    default:
                        return -1;
                }
                break;
            }
            case command::bind:
                return rig->attach(static_cast<uint64_t>(request.argument)) ? 0 : -1;
            case command::add:
                return rig->add();
            case command::link:
                if (index < 0 || index >= rig->get_bone_count() || !rig->link(index, static_cast<int>(request.argument)))
                    return -1;
                break;
            default:
                return -1;
        }
        return 0;
    }
}
