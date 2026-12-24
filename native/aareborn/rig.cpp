#include <algorithm>
#include <cfloat>
#include "rig.h"
#include "encounter.h"
#include "playback.h"
#include "campus_hair.h"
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
const std::vector<Transform3D>& AACharacterRig::palette(Skin& skin, std::vector<Transform3D>& fallback)
{
    for (const auto& binding : bindings_)
    {
        if (binding.skin == skin.get_instance_id() && static_cast<int>(binding.transforms.size()) == skin.get_bind_count())
            return binding.transforms;
    }

    fallback.resize(skin.get_bind_count());
    for (auto i = 0; i < skin.get_bind_count(); ++i)
    {
        int joint = skin.get_bind_bone(i);
        fallback[i] = joint >= 0 && joint < get_bone_count() ? aa::compose(get_bone_global_pose(joint), skin.get_bind_pose(i)) : Transform3D();
    }

    return fallback;
}

bool AACharacterRig::pick(MeshInstance3D& mesh, aa_ray& ray)
{
    Ref<Mesh> source = mesh.get_mesh();
    Ref<Skin> skin = mesh.get_skin();
    if (source.is_null() || skin.is_null())
        return false;

    std::vector<Transform3D> fallback;
    const auto& transforms = source->has_meta(SNAME("_aa_gpu_skinned")) ? fallback : palette(**skin, fallback);

    auto nearest = FLT_MAX;
    auto first_shape = 0;
    const int shape_count = source->get_blend_shape_count();
    while (first_shape < shape_count && mesh.get_blend_shape_value(first_shape) == 0)
        ++first_shape;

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
        const bool skin_vertices = !transforms.empty() && influences > 0 && binds.size() == weights.size();
        const bool morph = first_shape < shape_count;
        auto* writable = morph || skin_vertices ? vertices.ptrw() : nullptr;
        const auto* points = writable ? writable : vertices.ptr();
        if (morph)
        {
            Array shapes = source->surface_get_blend_shape_arrays(section);
            float base = 1;
            Ref<ArrayMesh> morph_mesh = source;
            if (morph_mesh.is_valid() && morph_mesh->get_blend_shape_mode() == Mesh::BLEND_SHAPE_MODE_NORMALIZED)
                for (auto shape = first_shape; shape < shapes.size(); ++shape)
                    base -= mesh.get_blend_shape_value(shape);

            if (base != 1)
                for (auto index = 0; index < vertices.size(); ++index)
                    writable[index] *= base;

            for (auto shape = first_shape; shape < shapes.size(); ++shape)
            {
                float weight = mesh.get_blend_shape_value(shape);
                if (weight == 0)
                    continue;

                Array attributes = shapes[shape];
                PackedVector3Array offsets = attributes[Mesh::ARRAY_VERTEX];
                if (offsets.size() == vertices.size())
                    for (auto index = 0; index < vertices.size(); ++index)
                        writable[index] += offsets[index] * weight;
            }
        }

        if (skin_vertices)
            for (auto index = 0; index < vertices.size(); ++index)
            {
                Vector3 point;
                for (int slot = index * influences; slot < (index + 1) * influences; ++slot)
                {
                    if (weights[slot] > 0 && static_cast<unsigned>(binds[slot]) < transforms.size())
                        point += transforms[binds[slot]].xform(points[index]) * weights[slot];
                }
                writable[index] = point;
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

void AACharacterRig::place_mounts(bool display)
{
    for (const auto& mount : mounts)
    {
        if (display && mount.simulation_only)
            continue;

        auto node = ObjectDB::get_instance<Node3D>(ObjectID(mount.instance));
        if (node && mount.index >= 0 && mount.index < get_bone_count())
        {
            const auto& pose = get_bone_global_pose(mount.index);
            if (node->get_transform() != pose)
                node->set_transform(pose);
        }
    }
}

void AACharacterRig::publish()
{
    // Apply the neck correction after hair has sampled its live anchors.
    if (head_frame != UINT64_MAX && head_frame == Engine::get_singleton()->get_process_frames())
        for (int bone = get_first_root(); bone >= 0; bone = get_bone_sibling(bone))
            set_bone_pose(bone, aa::compose(head_offset, get_bone_pose(bone)));

    place_mounts(true);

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
    auto binding = std::find_if(bindings_.begin(), bindings_.end(), [skin](const skin_binding& entry)
    {
        return entry.skin == skin;
    });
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
            auto expired = std::remove_if(meshes.begin(), meshes.end(), [](ObjectID previous)
            {
                return !ObjectDB::get_instance(previous);
            });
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
    struct campus_track
    {
        int32_t start, count;
    };

    using motion_digest = std::array<uint8_t, 32>;

    struct campus_source
    {
        const uint8_t* bytes;
        const key_block* blocks;
        const int32_t* bones;
        const uint8_t* digest;
        int32_t key_count, spine;
    };

    struct campus_motion
    {
        motion_digest digest;
        std::vector<keyframe> keys;
        std::vector<campus_track> tracks;
        std::vector<int> unordered_tracks;
    };

    static_assert(sizeof(keyframe) == 44 && sizeof(campus_source) == 40);

    static int campus_upper(const keyframe* keys, int count, float frame)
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

    static Transform3D campus_sample(const keyframe* keys, int count, float frame)
    {
        int upper = campus_upper(keys, count, frame);
        const auto& first = keys[upper ? upper - 1 : 0];
        const auto& last = keys[upper];
        float weight = first.frame == last.frame ? 0 : std::clamp((frame - first.frame) / (last.frame - first.frame), 0.0f, 1.0f);
        auto rotation = first.rotation.slerp(last.rotation, weight).normalized();

        return Transform3D(Basis(rotation).scaled_local(first.scale.lerp(last.scale, weight)), first.position.lerp(last.position, weight));
    }

    struct campus_cursor
    {
        int upper = 0;
        simd::rotation_arc arc {};

        int locate(const keyframe* keys, int count, float frame)
        {
            if (count <= 2)
                return count - 1;

            if (upper < 0)
                return campus_upper(keys, count, frame);

            if (upper && keys[upper - 1].frame < frame)
            {
                if (keys[upper].frame >= frame || upper == count - 1)
                    return upper;

                if (keys[upper + 1].frame >= frame)
                    return ++upper;
            }

            upper = campus_upper(keys, count, frame);

            return upper;
        }
    };

    struct campus_binding : worker_job
    {
        AACharacterRig* rig;
        std::shared_ptr<const campus_motion> motion;
        std::vector<int32_t> bones;

        struct sampled_pose
        {
            pose_components local;
            Vector3 up;

            void assign(const Transform3D& pose)
            {
                local.assign(pose);
                up = pose.basis.get_column(1);
            }
        };

        std::vector<sampled_pose> poses;
        std::vector<campus_cursor> cursors;
        int spine;
        float held_frame = -FLT_MAX;
        campus_frame playback;
        campus_binding* sample;
        size_t batch_index = 0;

        void sample_tracks(size_t index, float frame, Transform3D* output, bool incoming)
        {
            const auto& source = *motion;
            auto* cursor = cursors.data() + index + (incoming ? source.tracks.size() : 0);
            simd::pose_packet packet;
            simd::key_intervals intervals;
            simd::rotation_arc* arcs[simd::width];

            for (unsigned i = 0; i < simd::width; ++i)
            {
                const auto& track = source.tracks[index + i];
                const auto* keys = source.keys.data() + track.start;
                int upper = cursor[i].locate(keys, track.count, frame);
                arcs[i] = &cursor[i].arc;
                const auto& first = keys[upper ? upper - 1 : 0];
                const auto& last = keys[upper];
                intervals.set(i, first.frame, last.frame);
                packet.first.set(i, first.rotation, first.position, first.scale);
                packet.last.set(i, last.rotation, last.position, last.scale);
            }

            auto weight = intervals.weights(frame);
            weight = simd::select(simd::less(weight, simd::zero_lane()), simd::zero_lane(), weight);
            packet.weights.write(simd::select(simd::greater(weight, simd::splat(1)), simd::splat(1), weight));
            packet.evaluate(output, arcs);
        }

        static void evaluate(worker_job* job)
        {
            auto& actor = *static_cast<campus_binding*>(job);
            const auto& input = actor.playback;
            const auto& source = *actor.motion;

            // Separate SIMD sampling from decomposition without buffering the entire rig.
            constexpr size_t block_size = 32;
            static_assert(block_size % simd::width == 0);
            Transform3D poses[block_size];
            const size_t packed = source.tracks.size() / simd::width * simd::width;
            size_t i = 0;

            while (i < packed)
            {
                const size_t count = std::min(block_size, packed - i);
                for (size_t start = 0; start < count; start += simd::width)
                {
                    actor.sample_tracks(i + start, input.frame, poses + start, false);

                    if (input.blend)
                    {
                        Transform3D incoming[simd::width];
                        actor.sample_tracks(i + start, input.incoming, incoming, true);

                        simd::pose_packet::crossfade(poses + start, incoming, input.weight);
                    }
                }

                for (size_t index = 0; index < count; ++index)
                    actor.poses[i + index].assign(poses[index]);

                i += count;
            }

            for (; i < source.tracks.size(); ++i)
            {
                const auto& track = source.tracks[i];
                auto keys = source.keys.data() + track.start;
                auto pose = campus_sample(keys, track.count, input.frame);
                if (input.blend)
                    pose = pose.interpolate_with(campus_sample(keys, track.count, input.incoming), input.weight);

                actor.poses[i].assign(pose);
            }

            actor.held_frame = input.held ? input.frame : -FLT_MAX;
        }

        bool needs_sample() const
        {
            return !playback.held || held_frame != playback.frame;
        }

        static void evaluate_and_map(worker_job* job)
        {
            if (static_cast<campus_binding*>(job)->needs_sample())
                evaluate(job);

            map_pose(job);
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

                auto local = sampled[i].local;
                if (bone == actor.spine)
                    local.origin += sampled[i].up * actor.playback.offset;

                actor.rig->set_components(bone, local);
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
        actor->cursors.resize(2 * count);

        auto live = motions.begin();
        for (auto it = motions.begin(); it != motions.end(); ++it)
        {
            auto motion = it->lock();
            if (!motion)
                continue;

            if (!actor->motion && std::equal(motion->digest.begin(), motion->digest.end(), source.digest))
                actor->motion = std::move(motion);
            if (live != it)
                *live = std::move(*it);
            ++live;
        }
        motions.erase(live, motions.end());

        if (!actor->motion)
        {
            auto motion = std::make_shared<campus_motion>();
            std::copy_n(source.digest, motion->digest.size(), motion->digest.begin());
            motion->keys.resize(source.key_count);
            decode_keys(source.bytes, motion->keys.data(), source.blocks, count);
            motion->tracks.reserve(count);

            // Scan each motion once. Unordered tracks need the original binary search.
            for (auto i = 0; i < count; ++i)
            {
                const auto& block = source.blocks[i];
                const auto& track = motion->tracks.emplace_back(campus_track {block.destination, block.count});
                const auto* keys = motion->keys.data() + track.start;
                if (!std::is_sorted(keys, keys + track.count, [](const keyframe& a, const keyframe& b)
                {
                    return a.frame < b.frame;
                }))
                    motion->unordered_tracks.push_back(i);
            }

            motions.push_back(motion);
            actor->motion = std::move(motion);
        }

        for (int index : actor->motion->unordered_tracks)
        {
            actor->cursors[index].upper = -1;
            actor->cursors[count + index].upper = -1;
        }

        rig.campus = std::move(actor);
    }

    static bool apply_campus(const campus_request* frames, int count, uint32_t milliseconds, bool advance)
    {
        thread_local std::vector<campus_binding*> actors, samples;
        actors.clear();
        samples.clear();

        for (auto i = 0; i < count; ++i)
        {
            auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(frames[i].id));
            if (!rig || !rig->campus)
                return false;

            auto actor = rig->campus.get();
            if (actor->batch_index < actors.size() && actors[actor->batch_index] == actor)
                return false;

            actor->batch_index = actors.size();
            actor->sample = actor;
            if (advance)
                advance_campus(frames[i], milliseconds);

            const auto& input = actor->playback = campus_pose(frames[i]);
            for (auto other : samples)
            {
                const auto& previous = other->playback;
                if (other->motion == actor->motion && previous.frame == input.frame && previous.blend == input.blend && previous.incoming == input.incoming && previous.weight == input.weight)
                {
                    actor->sample = other;
                    break;
                }
            }

            if (actor->sample == actor)
                samples.push_back(actor);

            actors.push_back(actor);
        }

        if (samples.size() != actors.size())
        {
            // Held poses remain eligible to supply a shared sample, but need no evaluation.
            auto held = std::remove_if(samples.begin(), samples.end(), [](campus_binding* actor)
            {
                return !actor->needs_sample();
            });
            samples.erase(held, samples.end());
            jobs->run_batch(samples, campus_binding::evaluate);
            jobs->run_batch(actors, campus_binding::map_pose);
        }
        else
        {
            jobs->run_batch(actors, campus_binding::evaluate_and_map);
        }

        // KYS samples the mounted heads and consumes random draws in roster order.
        for (auto i = 0; i < count; ++i)
        {
            const auto& frame = frames[i];
            if (frame.head && frame.bone >= 0)
            {
                auto* head = ObjectDB::get_instance<Node3D>(ObjectID(frame.head));
                if (head)
                {
                    const auto& pose = actors[i]->rig->get_bone_global_pose(frame.bone);
                    if (head->get_transform() != pose)
                        head->set_transform(pose);
                }
            }
        }

        for (auto i = 0; i < count; ++i)
        {
            if (frames[i].hair_count && !step_campus_hair(frames[i].hair, frames[i].hair_count, milliseconds))
                return false;
        }

        return true;
    }

    struct joint_pose
    {
        int index;
        Transform3D local;
    };

    enum class offset_mode : int32_t
    {
        apply_rest = 0,
        to_additive = 1,
        to_absolute = 2
    };

    enum class capture_mode : int32_t
    {
        absolute = 0,
        rest = 1,
        local = 2,
        layer = 3
    };

    struct capture_batch
    {
        Transform3D* output;
        const Transform3D* frames;
        int32_t first;
        capture_mode mode;
        int32_t draft;
        Transform3D initial;
    };

    static_assert(sizeof(capture_batch) == 80);

    struct offset_batch
    {
        joint_pose* joints;
        const Transform3D* frames;
        offset_mode mode;
    };

    using editor_limb = limb_solver<Vector3, Basis, Quaternion, Transform3D>;

    struct limb_bones
    {
        int32_t upper, bend, end;
    };

    void resolve_limb(AACharacterRig& rig, limb_bones& bones, int mirror)
    {
        auto has_ancestor = [&](int bone, int ancestor)
        {
            for (int parent = rig.get_bone_parent(bone); parent >= 0; parent = rig.get_bone_parent(parent))
            {
                if (parent == ancestor)
                    return true;
            }

            return false;
        };

        if (bones.upper >= 0 && bones.bend >= 0 && has_ancestor(bones.end, bones.bend) && has_ancestor(bones.bend, bones.upper))
            return;

        auto parent_with_length = [&](int bone)
        {
            const Vector3 position = rig.get_bone_global_rest(bone).origin;
            constexpr float minimum = editor_limb::minimum_distance;

            for (int parent = rig.get_bone_parent(bone); parent >= 0; parent = rig.get_bone_parent(parent))
            {
                if (mirror >= 0 && (parent == mirror || has_ancestor(mirror, parent)))
                    break;

                if (position.distance_squared_to(rig.get_bone_global_rest(parent).origin) >= minimum * minimum)
                    return parent;
            }

            return -1;
        };

        bones.bend = parent_with_length(bones.end);
        bones.upper = bones.bend < 0 ? -1 : parent_with_length(bones.bend);
    }

    struct limb_capture
    {
        editor_limb chain;
        Basis world;
        int32_t upper, bend, end, foot, mirror;
    };

    static_assert(sizeof(limb_capture) == 560);

    bool capture_limb(AACharacterRig& rig, limb_capture& capture)
    {
        auto& chain = capture.chain;
        const Transform3D& anchor = rig.get_bone_global_pose(capture.upper);
        if (Math::is_zero_approx(anchor.basis.determinant()))
            return false;

        // Work before the upper adjustment so scaled parents keep their reach.
        const Basis from_rig = chain.upper.adjustment.basis * anchor.basis.inverse();
        Basis world_to_rig = capture.world.inverse();
        if (capture.mirror)
            world_to_rig[0] = -world_to_rig[0];

        chain.from_rig = from_rig * world_to_rig;
        chain.upper.to_joint = Basis();
        if (capture.upper == capture.end)
            return true;

        auto bind_joint = [&](int bone, editor_limb::bone_joint& joint)
        {
            const Transform3D& pose = rig.get_bone_global_pose(bone);
            const Basis axes = from_rig * pose.basis;
            if (Math::is_zero_approx(axes.determinant()))
                return false;

            joint.position = from_rig.xform(pose.origin - anchor.origin);
            joint.to_joint = joint.adjustment.basis * axes.inverse();

            return true;
        };

        if (!bind_joint(capture.end, chain.end))
            return false;

        chain.segments = 1;
        if (capture.bend < 0)
            return true;

        if (!bind_joint(capture.bend, chain.bend))
            return false;

        chain.segments = 2;
        chain.upper_length = chain.bend.position.length();
        chain.lower_length = chain.end.position.distance_to(chain.bend.position);
        constexpr float minimum = editor_limb::minimum_distance;
        if (chain.upper_length < minimum || chain.lower_length < minimum)
            return false;

        const Vector3 direction = chain.end.position.normalized();
        Vector3 pole = direction.is_zero_approx() ? chain.bend.position : chain.bend.position.slide(direction);
        if (pole.length_squared() < minimum * minimum)
            pole = from_rig.xform(Vector3(0, 0, capture.foot ? 1 : -1));

        chain.pole = pole.normalized();

        return true;
    }

    struct joint_rotation
    {
        Transform3D initial;
        Vector3 degrees;
    };

    static_assert(sizeof(offset_batch) == 24 && sizeof(joint_rotation) == 60);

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

    void apply_expression(AACharacterRig& rig, const joint_expression& input)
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
            struct pick_candidate
            {
                uint64_t rig, mesh;
                Transform3D world;
                Vector3 start, end;
                int order;
                Vector3 point;
                int hit;
            };
            static_assert(sizeof(pick_candidate) == 112);
            auto candidates = static_cast<pick_candidate*>(request.fields);
            for (auto i = 0; i < request.joint; ++i)
            {
                auto& candidate = candidates[i];
                auto skeleton = ObjectDB::get_instance<AACharacterRig>(ObjectID(candidate.rig));
                auto mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(candidate.mesh));
                aa_ray ray {candidate.start, candidate.end, {}};
                candidate.hit = skeleton && mesh && skeleton->pick(*mesh, ray);
                candidate.point = ray.point;
            }

            return 0;
        }

        switch (request.action)
        {
            case command::campus_clocks:
            {
                const auto* frames = static_cast<const campus_request*>(request.fields);
                for (auto i = 0; i < request.joint; ++i)
                    advance_campus(frames[i], static_cast<uint32_t>(request.argument));

                return 0;
            }
            case command::campus:
            case command::campus_poses:
                return apply_campus(static_cast<const campus_request*>(request.fields), request.joint, static_cast<uint32_t>(request.argument), request.action == command::campus) ? 0 : -1;
            default:
                break;
        }

        if (request.action == command::campus_detail_batch)
            return campus_detail_batch(request.fields, request.joint) ? 0 : -1;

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
                    node->set_transform(rig->get_bone_global_pose(index));

                break;
            }
            case command::encounter_focus:
            {
                struct FocusPoint
                {
                    Transform3D world;
                    Vector3 point;
                };
                auto& focus = *static_cast<FocusPoint*>(request.fields);
                focus.point = focus.world.xform(rig->get_bone_global_pose(index).xform(focus.point));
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
            case command::pick:
            case command::campus:
            case command::campus_poses:
            case command::campus_clocks:
            case command::campus_detail_batch:
                return -1;
            case command::bind_campus_detail:
                return bind_campus_detail(*rig, request);
            case command::bind_campus:
                bind_campus(*rig, *static_cast<const campus_source*>(request.fields), index);
                break;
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
            case command::head_roots:
            {
                auto* roots = static_cast<HeadPiece*>(request.fields);
                auto count = 0;
                for (int bone = rig->get_first_root(); bone >= 0; bone = rig->get_bone_sibling(bone))
                {
                    if (count < index)
                        roots[count] = {request.id, bone, rig->rest(bone)};

                    ++count;
                }

                return count;
            }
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

                for (auto bone = 0; bone < index; ++bone)
                    rig->set_bone_pose(bone, f[bone]);

                break;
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
            case command::capture_joints:
            {
                const auto& batch = *static_cast<const capture_batch*>(request.fields);
                for (auto i = 0; i < index; ++i)
                {
                    const int bone = batch.first + i;
                    const Transform3D local = rig->get_bone_pose(bone);
                    if (batch.mode == capture_mode::absolute)
                    {
                        batch.output[i] = local;
                        continue;
                    }

                    const Transform3D& base = bone == batch.draft ? batch.initial : batch.mode == capture_mode::layer ? batch.frames[bone] : batch.mode == capture_mode::rest ? rig->rest(bone) : local;
                    batch.output[i] = compose(base.affine_inverse(), local);
                }
                break;
            }
            case command::rotate_joint:
            {
                const auto& edit = *static_cast<const joint_rotation*>(request.fields);
                Transform3D pose = edit.initial;
                pose.basis *= Basis::from_euler(edit.degrees * (static_cast<float>(Math::PI) / 180));
                rig->set_bone_pose(index, pose);
                break;
            }
            case command::offsets:
            {
                const auto& batch = *static_cast<const offset_batch*>(request.fields);
                for (auto i = 0; i < index; ++i)
                {
                    auto& joint = batch.joints[i];
                    const int bone = joint.index;
                    switch (batch.mode)
                    {
                        case offset_mode::apply_rest:
                            rig->set_bone_pose(bone, compose(rig->rest(bone), joint.local));
                            break;
                        case offset_mode::to_additive:
                            joint.local = compose(batch.frames[bone].affine_inverse(), joint.local);
                            break;
                        case offset_mode::to_absolute:
                            joint.local = compose(batch.frames[bone], joint.local);
                            break;
                        default:
                            return -1;
                    }
                }
                break;
            }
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

                    rig->set_motion(motion.index, motion.position, motion.rotation);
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
            case command::campus_frames:
            {
                struct CampusFrame
                {
                    Transform3D local;
                    int parent, identity, scale_height;
                    float height;
                };

                static_assert(sizeof(CampusFrame) == 64);
                const auto* frames = static_cast<const CampusFrame*>(request.fields);
                for (auto i = 0; i < index; ++i)
                {
                    const auto& frame = frames[i];
                    const int bone = rig->add();
                    if (!rig->link(bone, frame.parent))
                        return -1;

                    auto rest = frame.identity ? Transform3D() : frame.local;
                    if (frame.scale_height)
                        rest.basis = Basis::from_scale(Vector3(frame.height, frame.height, frame.height));

                    rig->set_rest(bone, rest);
                    rig->set_bone_pose(bone, rest);
                }
                break;
            }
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
