#include <algorithm>
#include <cfloat>
#include "rig.h"
#include "pose_simd.h"
#include "jobs.h"
#include <array>
#include "limb.h"
#include "core/config/engine.h"
#include "core/math/face3.h"
#include "core/object/callable_mp.h"
#include "scene/3d/mesh_instance_3d.h"
#include "scene/resources/3d/skin.h"
#include "servers/rendering/rendering_server.h"

void AACharacterRig::skin_changed(int64_t skin)
{
    for (auto& binding : bindings_)
    {
        if (binding.skin != ObjectID(skin))
            continue;

        binding.published = 0;
        return;
    }
}

void AACharacterRig::geometry_changed(int64_t mesh)
{
    // Deferred cloth can land after pose publication. Forward+ checks the skeleton version before skinning.
    const auto frame = Engine::get_singleton()->get_frames_drawn();
    for (auto& binding : bindings_)
    {
        if (binding.dynamic_meshes.empty() || binding.submitted_frame == frame || binding.transforms.empty())
            continue;
        if (std::find(binding.dynamic_meshes.begin(), binding.dynamic_meshes.end(), ObjectID(mesh)) == binding.dynamic_meshes.end())
            continue;

        RenderingServer::get_singleton()->skeleton_bone_set_transform(binding.palette, 0, binding.transforms.front());
        binding.submitted_frame = frame;
    }
}

bool AACharacterRig::upload(skin_binding& binding)
{
    auto skin = ObjectDB::get_instance<Skin>(binding.skin);
    if (!skin)
        return false;
    if (binding.published == pose_revision())
        return true;

    auto server = RenderingServer::get_singleton();
    const int count = skin->get_bind_count();
    bool resized = static_cast<int>(binding.transforms.size()) != count;
    if (resized)
    {
        binding.transforms.resize(count);
        server->skeleton_allocate_data(binding.palette, count);
        binding.published = 0;
    }

    auto submitted = false;
    for (auto index = 0; index < count; ++index)
    {
        int joint = skin->get_bind_bone(index);
        if (joint < 0 || joint >= get_bone_count())
            joint = 0;
        if (!pose_changed(joint, binding.published))
            continue;

        auto palette_entry = aa::compose(get_bone_global_pose(joint), skin->get_bind_pose(index));
        if (!resized && binding.transforms[index] == palette_entry)
            continue;

        binding.transforms[index] = palette_entry;
        server->skeleton_bone_set_transform(binding.palette, index, binding.transforms[index]);
        submitted = true;
    }
    binding.published = pose_revision();
    if (submitted)
        binding.submitted_frame = Engine::get_singleton()->get_frames_drawn();

    return true;
}

// Editing and contact tests need the palette published before the temporary modifier pose was restored.
void AACharacterRig::palette(Skin& skin, Transform3D* output)
{
    for (const auto& binding : bindings_)
    {
        if (binding.skin == skin.get_instance_id() && static_cast<int>(binding.transforms.size()) == skin.get_bind_count())
        {
            std::copy(binding.transforms.begin(), binding.transforms.end(), output);
            return;
        }
    }

    for (auto i = 0; i < skin.get_bind_count(); ++i)
    {
        int joint = skin.get_bind_bone(i);
        output[i] = joint >= 0 && joint < get_bone_count() ? aa::compose(get_bone_global_pose(joint), skin.get_bind_pose(i)) : Transform3D();
    }
}

bool AACharacterRig::pick(MeshInstance3D& mesh, aa_ray& ray)
{
    Ref<Mesh> source = mesh.get_mesh();
    Ref<Skin> skin = mesh.get_skin();
    if (source.is_null() || skin.is_null())
        return false;

    std::vector<Transform3D> transforms;
    if (!source->has_meta(SNAME("_aa_gpu_skinned")))
    {
        transforms.resize(skin->get_bind_count());
        palette(**skin, transforms.data());
    }

    auto nearest = FLT_MAX;
    for (auto section = 0; section < source->get_surface_count(); ++section)
    {
        if (source->surface_get_primitive_type(section) != Mesh::PRIMITIVE_TRIANGLES)
            continue;

        Array arrays = source->surface_get_arrays(section);
        PackedVector3Array vertices = arrays[Mesh::ARRAY_VERTEX];
        if (vertices.is_empty())
            continue;

        PackedInt32Array indices = arrays[Mesh::ARRAY_INDEX];
        PackedInt32Array binds = arrays[Mesh::ARRAY_BONES];
        PackedFloat32Array weights = arrays[Mesh::ARRAY_WEIGHTS];
        int influences = binds.size() / vertices.size();
        auto* points = vertices.ptrw();
        if (source->get_blend_shape_count())
        {
            Array shapes = source->surface_get_blend_shape_arrays(section);
            float base = 1;
            Ref<ArrayMesh> morph_mesh = source;
            if (morph_mesh.is_valid() && morph_mesh->get_blend_shape_mode() == Mesh::BLEND_SHAPE_MODE_NORMALIZED)
                for (auto shape = 0; shape < shapes.size(); ++shape)
                    base -= mesh.get_blend_shape_value(shape);

            if (base != 1)
                for (auto index = 0; index < vertices.size(); ++index)
                    points[index] *= base;

            for (auto shape = 0; shape < shapes.size(); ++shape)
            {
                float weight = mesh.get_blend_shape_value(shape);
                if (weight == 0)
                    continue;

                Array attributes = shapes[shape];
                PackedVector3Array offsets = attributes[Mesh::ARRAY_VERTEX];
                if (offsets.size() == vertices.size())
                    for (auto index = 0; index < vertices.size(); ++index)
                        points[index] += offsets[index] * weight;
            }
        }

        if (!transforms.empty() && influences > 0 && binds.size() == weights.size())
            for (auto index = 0; index < vertices.size(); ++index)
            {
                Vector3 point;
                for (int slot = index * influences; slot < (index + 1) * influences; ++slot)
                {
                    if (weights[slot] > 0 && static_cast<unsigned>(binds[slot]) < transforms.size())
                        point += transforms[binds[slot]].xform(points[index]) * weights[slot];
                }
                points[index] = point;
            }

        int count = indices.is_empty() ? vertices.size() : indices.size();
        for (auto offset = 0; offset + 2 < count; offset += 3)
        {
            Face3 face;
            for (auto corner = 0; corner < 3; ++corner)
                face.vertex[corner] = points[indices.is_empty() ? offset + corner : indices[offset + corner]];

            Vector3 point;
            if (!face.intersects_segment(ray.start, ray.end, &point))
                continue;

            float distance = point.distance_squared_to(ray.start);
            if (distance < nearest)
            {
                nearest = distance;
                ray.point = point;
            }
        }
    }

    return nearest < FLT_MAX;
}

void AACharacterRig::publish()
{
    for (const auto& mount : mounts)
    {
        auto node = ObjectDB::get_instance<Node3D>(ObjectID(mount.instance));
        if (node && mount.index >= 0 && mount.index < get_bone_count())
        {
            const auto& pose = get_bone_global_pose(mount.index);
            if (node->get_transform() != pose)
                node->set_transform(pose);
        }
    }

    if (!get_bone_count())
        return;

    for (size_t index = bindings_.size(); index-- > 0;)
    {
        if (upload(bindings_[index]))
            continue;

        RenderingServer::get_singleton()->free_rid(bindings_[index].palette);
        if (index != bindings_.size() - 1)
            bindings_[index] = std::move(bindings_.back());
        bindings_.pop_back();
    }
}

bool AACharacterRig::attach(uint64_t instance)
{
    auto mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(instance));
    if (!mesh || mesh->get_skin().is_null())
        return false;

    auto dynamic = false;
    const Ref<Mesh> geometry = mesh->get_mesh();
    if (geometry.is_valid())
        for (auto section = 0; section < geometry->get_surface_count(); ++section)
        {
            if (geometry->surface_get_format(section) & Mesh::ARRAY_FLAG_USE_DYNAMIC_UPDATE)
            {
                dynamic = true;
                break;
            }
        }

    if (dynamic && geometry->has_meta(SNAME("_aa_gpu_skinned")))
    {
        RenderingServer::get_singleton()->instance_attach_skeleton(mesh->get_instance(), RID());
        return true;
    }

    ObjectID skin = mesh->get_skin()->get_instance_id();
    auto server = RenderingServer::get_singleton();
    auto binding = std::find_if(bindings_.begin(), bindings_.end(), [skin](const skin_binding& entry) { return entry.skin == skin; });
    if (binding == bindings_.end())
    {
        bindings_.emplace_back();
        binding = bindings_.end() - 1;
        binding->skin = skin;
        binding->palette = server->skeleton_create();
        mesh->get_skin()->connect_changed(callable_mp(this, &AACharacterRig::skin_changed).bind(static_cast<int64_t>(skin)));
        if (get_bone_count())
            upload(*binding);
    }

    if (dynamic)
    {
        ObjectID id = geometry->get_instance_id();
        auto& meshes = binding->dynamic_meshes;
        if (std::find(meshes.begin(), meshes.end(), id) == meshes.end())
        {
            auto expired = std::remove_if(meshes.begin(), meshes.end(), [](ObjectID previous) { return !ObjectDB::get_instance(previous); });
            meshes.erase(expired, meshes.end());
            meshes.push_back(id);
            geometry->connect_changed(callable_mp(this, &AACharacterRig::geometry_changed).bind(static_cast<int64_t>(id)));
        }
    }

    server->instance_attach_skeleton(mesh->get_instance(), binding->palette);
    return true;
}

AACharacterRig::~AACharacterRig()
{
    for (auto& binding : bindings_)
        RenderingServer::get_singleton()->free_rid(binding.palette);
}

namespace aa
{
    struct campus_key
    {
        int32_t frame;
        Quaternion rotation;
        Vector3 position, scale;
    };

    struct campus_track
    {
        int32_t start, count;
    };

    using motion_digest = std::array<uint8_t, 32>;

    struct campus_source
    {
        const campus_key* keys;
        const campus_track* tracks;
        const int32_t* bones;
        const uint8_t* digest;
        int32_t key_count, spine;
    };

    struct campus_motion
    {
        motion_digest digest;
        std::vector<campus_key> keys;
        std::vector<campus_track> tracks;
    };

    struct campus_frame
    {
        uint64_t id;
        float frame, incoming, weight, offset;
        int32_t blend, held;
    };

    static_assert(sizeof(campus_key) == 44 && sizeof(campus_source) == 40 && sizeof(campus_frame) == 32);

    static int campus_upper(const campus_key* keys, int count, float frame)
    {
        auto lower = 0;
        int upper = count - 1;
        while (lower + 1 < upper)
        {
            int middle = (lower + upper) / 2;
            if (keys[middle].frame < frame)
                lower = middle;
            else
                upper = middle;
        }

        return upper;
    }

    static Transform3D campus_sample(const campus_key* keys, int count, float frame)
    {
        int upper = campus_upper(keys, count, frame);
        const auto& first = keys[upper ? upper - 1 : 0];
        const auto& last = keys[upper];
        float weight = first.frame == last.frame ? 0 : std::clamp((frame - first.frame) / (last.frame - first.frame), 0.0f, 1.0f);
        auto rotation = first.rotation.slerp(last.rotation, weight).normalized();

        return Transform3D(Basis(rotation).scaled_local(first.scale.lerp(last.scale, weight)), first.position.lerp(last.position, weight));
    }

    struct campus_binding : worker_job
    {
        AACharacterRig* rig;
        std::shared_ptr<const campus_motion> motion;
        std::vector<int32_t> bones;
        std::vector<Transform3D> poses;
        int spine;
        float held_frame = -FLT_MAX;
        campus_frame playback;
        campus_binding* sample;

        static void sample_tracks(const campus_motion& source, size_t index, float frame, Transform3D* output)
        {
            simd::pose_packet packet;

            for (unsigned i = 0; i < simd::width; ++i)
            {
                const auto& track = source.tracks[index + i];
                const auto* keys = source.keys.data() + track.start;
                int upper = campus_upper(keys, track.count, frame);
                const auto& first = keys[upper ? upper - 1 : 0];
                const auto& last = keys[upper];
                packet.weights.values[i] = first.frame == last.frame ? 0 : std::clamp((frame - first.frame) / (last.frame - first.frame), 0.f, 1.f);
                packet.first.set(i, first.rotation, first.position, first.scale);
                packet.last.set(i, last.rotation, last.position, last.scale);
            }

            packet.evaluate(output);
        }

        static void evaluate(worker_job* job)
        {
            auto& actor = *static_cast<campus_binding*>(job);
            const auto& input = actor.playback;
            const auto& source = *actor.motion;
            size_t i = 0;
            for (; i + simd::width <= source.tracks.size(); i += simd::width)
            {
                Transform3D* poses = actor.poses.data() + i;
                sample_tracks(source, i, input.frame, poses);

                if (input.blend)
                {
                    Transform3D incoming[simd::width];
                    sample_tracks(source, i, input.incoming, incoming);

                    simd::pose_packet::crossfade(poses, incoming, input.weight);
                }
            }

            for (; i < source.tracks.size(); ++i)
            {
                const auto& track = source.tracks[i];
                auto keys = source.keys.data() + track.start;
                auto pose = campus_sample(keys, track.count, input.frame);
                if (input.blend)
                    pose = pose.interpolate_with(campus_sample(keys, track.count, input.incoming), input.weight);

                actor.poses[i] = pose;
            }

            actor.held_frame = input.held ? input.frame : -FLT_MAX;
        }

        static void map_pose(worker_job* job)
        {
            auto& actor = *static_cast<campus_binding*>(job);
            const auto& sampled = actor.sample->poses;
            for (size_t i = 0; i < actor.bones.size(); ++i)
            {
                int bone = actor.bones[i];
                if (bone < 0)
                    continue;

                auto local = sampled[i];
                if (bone == actor.spine)
                    local.origin += local.basis.get_column(1) * actor.playback.offset;

                actor.rig->set_bone_pose(bone, local);
            }
        }
    };

    static void bind_campus(AACharacterRig& rig, const campus_source& source, int count)
    {
        static std::vector<std::weak_ptr<const campus_motion>> motions;
        auto actor = std::make_shared<campus_binding>();
        actor->rig = &rig;
        actor->spine = source.spine;
        actor->bones.assign(source.bones, source.bones + count);
        actor->poses.resize(count);
        for (auto it = motions.begin(); it != motions.end();)
        {
            auto motion = it->lock();
            if (!motion)
            {
                it = motions.erase(it);
                continue;
            }

            if (std::equal(motion->digest.begin(), motion->digest.end(), source.digest))
                actor->motion = motion;

            ++it;
        }

        if (!actor->motion)
        {
            auto motion = std::make_shared<campus_motion>();
            std::copy_n(source.digest, motion->digest.size(), motion->digest.begin());
            motion->keys.assign(source.keys, source.keys + source.key_count);
            motion->tracks.assign(source.tracks, source.tracks + count);
            motions.push_back(motion);
            actor->motion = std::move(motion);
        }

        rig.campus = std::move(actor);
    }

    static void run_campus(const std::vector<campus_binding*>& batch, void (*run)(worker_job*))
    {
        if (batch.size() < job_queue::parallel_threshold)
        {
            for (auto actor : batch)
                run(actor);

            return;
        }

        for (auto actor : batch)
        {
            actor->run = run;
            jobs->submit(*actor);
        }

        jobs->finish(batch);
    }

    static bool apply_campus(const campus_frame* frames, int count)
    {
        thread_local std::vector<campus_binding*> actors, samples;
        actors.clear();
        samples.clear();
        for (auto i = 0; i < count; ++i)
        {
            const auto& input = frames[i];
            auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.id));
            if (!rig || !rig->campus)
                return false;

            auto actor = rig->campus.get();
            actor->sample = actor;
            actor->playback = input;
            for (auto other : actors)
            {
                if (other == actor)
                    return false;

                const auto& previous = other->playback;
                if (other->motion == actor->motion && previous.frame == input.frame && previous.blend == input.blend && previous.incoming == input.incoming && previous.weight == input.weight)
                    actor->sample = other->sample;
            }

            if (actor->sample == actor && !(input.held && actor->held_frame == input.frame))
                samples.push_back(actor);

            actors.push_back(actor);
        }

        run_campus(samples, campus_binding::evaluate);
        run_campus(actors, campus_binding::map_pose);

        return true;
    }

    struct joint_pose
    {
        int index;
        Transform3D local;
    };

    struct pose_batch
    {
        joint_pose* joints;
        float weight;
    };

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

    struct joint_motion
    {
        int index;
        Vector3 position;
        Quaternion rotation;
    };

    struct joint_expression
    {
        float scale_x, offset_x, scale_xz;
        int32_t offset_only;
    };

    static void apply_expression(AACharacterRig& rig, const joint_expression& input)
    {
        Basis scale_x = Basis::from_scale(Vector3(input.scale_x, 1, 1));
        Basis scale_xz = Basis::from_scale(Vector3(input.scale_xz, 1, input.scale_xz));

        for (const auto& joint : rig.expression)
        {
            if (input.offset_only && joint.operation != aa_expression_op::offset_x)
                continue;

            auto pose = rig.rest(joint.index);
            switch (joint.operation)
            {
                case aa_expression_op::scale_x:
                    pose.basis *= scale_x;
                    break;
                case aa_expression_op::scale_xz:
                    // 0x50DA30 transposes S * rest into Godot rest * S, preserving translation.
                    pose.basis *= scale_xz;
                    break;
                case aa_expression_op::offset_x:
                    pose.origin.x += input.offset_x;
                    break;
                default:
                    continue;
            }
            rig.set_bone_pose(joint.index, pose);
        }
    }

    static_assert(sizeof(joint_pose) == 52 && sizeof(joint_motion) == 32 && sizeof(pose_batch) == 16 && sizeof(joint_expression) == 16);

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

    static bool fit(AACharacterRig& rig, fitted_joint* frames, int count)
    {
        for (auto i = 0; i < count; ++i)
        {
            auto& frame = frames[i];
            if (frame.index < 0 || frame.index > rig.get_bone_count())
                return false;
            if (frame.index == rig.get_bone_count())
                rig.add();
            if (!rig.link(frame.index, frame.parent))
                return false;

            auto inverse = frame.parent >= 0 ? rig.world<true>(frame.parent).affine_inverse() : Transform3D();
            auto local = frame.parent >= 0 ? inverse * frame.global : frame.global;
            rig.set_rest(frame.index, local);
            rig.set_bone_pose(frame.index, local);
            frame.global = inverse;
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
                local = aa::compose(base.affine_inverse(), local);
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
            owner->set_meta(SNAME("_aa_rig"), instance);
            return instance->get_instance_id();
        }

        if (request.action == command::campus)
            return apply_campus(static_cast<const campus_frame*>(request.fields), request.joint) ? 0 : -1;

        if (request.action == command::solve_limb)
        {
            using editor_limb = limb_solver<Vector3, Basis, Quaternion, Transform3D>;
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

                    server->skeleton_bone_set_transform(handle, bind, aa::compose(rig->get_bone_global_pose(bone), skin->get_bind_pose(bind)));
                }
                break;
            }
            case command::bind_expressions:
            {
                const auto* bones = static_cast<const aa_expression_joint*>(request.fields);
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
            case command::expression:
                apply_expression(*rig, *static_cast<joint_expression*>(request.fields));
                break;
            case command::campus:
                return -1;
            case command::bind_campus:
                bind_campus(*rig, *static_cast<const campus_source*>(request.fields), index);
                break;
            case command::fit:
                return fit(*rig, static_cast<fitted_joint*>(request.fields), index) ? 0 : -1;
            case command::append:
            case command::matches:
            {
                auto source = ObjectDB::get_instance<AACharacterRig>(ObjectID(static_cast<uint64_t>(request.argument)));
                if (!source)
                    return -1;
                if (request.action == command::matches)
                    return rig->matches(*source, index);

                return index == rig->get_bone_count() && rig->append(*source) ? 0 : -1;
            }
            case command::model_pose:
                if (index != rig->get_bone_count())
                    return -1;
                apply_model_pose(*rig, static_cast<pose_target*>(request.fields));
                break;
            case command::pick:
            {
                auto mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(static_cast<uint64_t>(request.argument)));
                return mesh && rig->pick(*mesh, *static_cast<aa_ray*>(request.fields));
            }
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
                rig->expression.clear();
                rig->clear_joints();
                break;
            case command::parent:
                return rig->get_bone_parent(index) + 1;
            case command::pose:
                *f = rig->get_bone_pose(index);
                break;
            case command::global:
                *f = rig->get_bone_global_pose(index);
                break;
            case command::rest:
                *f = rig->rest(index);
                break;
            case command::global_rest:
                *f = rig->world<true>(index);
                break;
            case command::set_pose:
                rig->set_bone_pose(index, *f);
                break;
            case command::parents:
                for (auto i = 0; i < index; ++i)
                {
                    auto& joint = static_cast<joint_pose*>(request.fields)[i];
                    if (joint.index >= rig->get_bone_count())
                        return -1;

                    int parent = joint.index < 0 ? -1 : rig->get_bone_parent(joint.index);
                    joint.local = parent < 0 ? Transform3D() : rig->get_bone_global_pose(parent);
                }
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
            case command::restore_poses:
                if (index != rig->get_bone_count())
                    return -1;

                for (int bone = 0; bone < index; ++bone)
                    rig->set_bone_pose(bone, f[bone]);

                break;
            case command::set_poses:
            {
                const auto& batch = *static_cast<const pose_batch*>(request.fields);
                for (auto i = 0; i < index; ++i)
                {
                    auto& joint = batch.joints[i];
                    if (joint.index < 0 || joint.index >= rig->get_bone_count())
                        return -1;

                    if (batch.weight == 1)
                        rig->set_bone_pose(joint.index, joint.local);
                    else
                        rig->set_bone_pose(joint.index, rig->get_bone_pose(joint.index).interpolate_with(joint.local, batch.weight));
                }
                break;
            }
            case command::set_motions:
            {
                const auto* motions = static_cast<const joint_motion*>(request.fields);
                for (auto i = 0; i < index; ++i)
                {
                    const auto& motion = motions[i];
                    if (motion.index < 0 || motion.index >= rig->get_bone_count())
                        return -1;

                    const auto& current = rig->poses[motion.index];
                    if (current.local.origin == motion.position && current.rotation == motion.rotation)
                        continue;

                    auto& pose = rig->modify(motion.index);
                    pose.local.origin = motion.position;
                    pose.rotation = motion.rotation;
                    pose.dirty = true;
                }
                break;
            }
            case command::set_global:
            {
                int parent = rig->get_bone_parent(index);
                auto pose = *f;
                rig->set_bone_pose(index, parent < 0 ? pose : aa::compose(rig->get_bone_global_pose(parent).affine_inverse(), pose));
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
                if (index >= 0)
                {
                    rig->mounts.resize(index);
                    if (index)
                        std::copy_n(static_cast<const AACharacterRig::rig_mount*>(request.fields), index, rig->mounts.begin());
                }
                if (!request.argument)
                    rig->publish();
                break;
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