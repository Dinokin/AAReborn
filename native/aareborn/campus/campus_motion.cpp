#include "campus_motion.h"
#include "../rig/rig.h"
#include "../playback/playback.h"
#include "campus_hair.h"
#include "../simd/pose_simd.h"
#include "../jobs.h"
#include "scene/3d/node_3d.h"
#include <algorithm>
#include <array>
#include <cfloat>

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

    static int bind_campus(uint64_t rig_id, const campus_source& source, int count)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(rig_id));
        if (!rig)
            return -1;

        static std::vector<std::weak_ptr<const campus_motion>> motions;
        auto actor = std::make_shared<campus_binding>();
        actor->rig = rig;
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

        rig->campus = std::move(actor);

        return 0;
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
            if (frames[i].hair_count && !campus_hair::step_batch(frames[i].hair, frames[i].hair_count, milliseconds))
                return false;
        }

        return true;
    }

    struct campus_bone
    {
        Transform3D local;
        int parent, identity, scale_height;
        float height;
    };

    static_assert(sizeof(campus_bone) == 64);

    static int bind_campus_frames(uint64_t rig_id, const campus_bone* frames, int count)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(rig_id));
        if (!rig)
            return -1;

        for (auto i = 0; i < count; ++i)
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

        return 0;
    }

    static int submit_campus(const campus_request* frames, int count, uint32_t milliseconds)
    {
        return apply_campus(frames, count, milliseconds, true) ? 0 : -1;
    }

    static void advance_clocks(const campus_request* frames, int count, uint32_t milliseconds)
    {
        for (auto i = 0; i < count; ++i)
            advance_campus(frames[i], milliseconds);
    }

    static int apply_poses(const campus_request* frames, int count)
    {
        return apply_campus(frames, count, 0, false) ? 0 : -1;
    }

    const void* campus_api()
    {
        struct campus_interface
        {
            decltype(&campus_hair::initialize) initialize = campus_hair::initialize;
            decltype(&bind_campus) bind_motion = bind_campus;
            decltype(&bind_campus_frames) bind_frames = bind_campus_frames;
            decltype(&bind_campus_detail) bind_detail = bind_campus_detail;
            decltype(&submit_campus) submit = submit_campus;
            decltype(&advance_clocks) clocks = advance_clocks;
            decltype(&apply_poses) poses = apply_poses;
            decltype(&campus_detail_batch) detail_batch = campus_detail_batch;
        };

        static_assert(sizeof(campus_interface) == 8 * sizeof(void*));
        static constexpr campus_interface functions;

        return &functions;
    }
}
