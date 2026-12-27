#include "campus_motion.h"
#include "../rig/rig.h"
#include "../face/face.h"
#include "../jobs.h"
#include "../playback/playback.h"
#include "../simd/pose_simd.h"
#include "../runtime_random.h"
#include <algorithm>
#include <array>
#include <cstring>

namespace aa
{
    constexpr auto source_count = 17;
    constexpr auto body_count = 63;
    constexpr auto skirt_count = 40;
    constexpr int joint_count = body_count + skirt_count;

    struct detail_source
    {
        int index;
        Quaternion bind;
    };

    struct detail_target
    {
        int parent, source, blend;
        Vector3 offset;
        Quaternion axes;
    };

    struct leg_contact
    {
        int joint, tip;
        Vector3 position;
        Quaternion rotation;
        float height, radius;
    };

    struct detail_binding
    {
        const detail_source* sources;
        const detail_target* targets;
        const int* bones;
        leg_contact* contacts;
        Vector3 hip_offset;
        float size, height;
    };

    struct detail_sample
    {
        Vector3 position;
        Quaternion rotation;
    };

    struct detail_clip
    {
        const uint8_t* bytes;
        int frames, count, moving, turning;
    };

    struct detail_frame
    {
        uint64_t rig;
        const void* clock;
        const void* clips;
        detail_clip current, incoming;
        double delta;
        int closed;
        float openness;
        int reset;
    };

    static_assert(sizeof(detail_source) == 20 && sizeof(detail_target) == 40 && sizeof(leg_contact) == 44);
    static_assert(sizeof(detail_binding) == 56 && sizeof(detail_frame) == 96 && sizeof(detail_sample) == 28);

    // The bank's variable-length channel maps leave the following samples unaligned.
    template <typename T>
    static T channel(const uint8_t* bytes, int index)
    {
        T sample;
        std::memcpy(&sample, bytes + sizeof(T) * index, sizeof(T));
        return sample;
    }

    static simd::rotations packed_rotations(const uint8_t* bytes)
    {
        #if defined(__aarch64__) || defined(_M_ARM64)
        float samples[simd::width * 4]; std::memcpy(samples, bytes, sizeof(samples)); auto components = vld4q_f32(samples); return {components.val[0], components.val[1], components.val[2], components.val[3]};
        #else
        // Transpose two groups of four quaternions in parallel, one per 128-bit half.
        __m128 samples[simd::width];
        std::memcpy(samples, bytes, sizeof(samples));
        auto a = _mm256_set_m128(samples[4], samples[0]);
        auto b = _mm256_set_m128(samples[5], samples[1]);
        auto c = _mm256_set_m128(samples[6], samples[2]);
        auto d = _mm256_set_m128(samples[7], samples[3]);
        auto ab_xy = _mm256_unpacklo_ps(a, b);
        auto ab_zw = _mm256_unpackhi_ps(a, b);
        auto cd_xy = _mm256_unpacklo_ps(c, d);
        auto cd_zw = _mm256_unpackhi_ps(c, d);
        constexpr int low_pair = _MM_SHUFFLE(1, 0, 1, 0);
        constexpr int high_pair = _MM_SHUFFLE(3, 2, 3, 2);

        return {_mm256_shuffle_ps(ab_xy, cd_xy, low_pair), _mm256_shuffle_ps(ab_xy, cd_xy, high_pair), _mm256_shuffle_ps(ab_zw, cd_zw, low_pair), _mm256_shuffle_ps(ab_zw, cd_zw, high_pair)};
        #endif
    }

    static void sample_rotations(const detail_clip& clip, detail_sample* pose, int first, float fraction)
    {
        const auto* joints = clip.bytes + clip.count * sizeof(detail_sample) + clip.moving;
        const auto* rotations = joints + clip.turning + sizeof(Vector3) * clip.frames * clip.moving;
        const auto* start = rotations + sizeof(Quaternion) * first * clip.turning;
        const auto* end = start + sizeof(Quaternion) * clip.turning;
        if (fraction == 0)
        {
            for (auto i = 0; i < clip.turning; ++i)
                pose[joints[i]].rotation = channel<Quaternion>(start, i);

            return;
        }

        auto i = 0;
        const auto weight = simd::splat(fraction);
        for (; i + static_cast<int>(simd::width) <= clip.turning; i += simd::width)
        {
            const size_t offset = sizeof(Quaternion) * i;
            auto first_keys = packed_rotations(start + offset);
            auto last_keys = packed_rotations(end + offset);
            simd::rotation_columns result;
            result.write(first_keys.interpolate(last_keys, weight, nullptr));
            for (unsigned lane = 0; lane < simd::width; ++lane)
                pose[joints[i + lane]].rotation = result.get(lane);
        }

        for (; i < clip.turning; ++i)
            pose[joints[i]].rotation = channel<Quaternion>(start, i).slerp(channel<Quaternion>(end, i), fraction).normalized();
    }

    static void sample_detail(const detail_clip& clip, detail_sample* pose, float progress, bool initialize)
    {
        if (initialize)
            std::memcpy(pose, clip.bytes, clip.count * sizeof(detail_sample));

        if (!clip.moving && !clip.turning)
            return;

        float frame = progress * (clip.frames - 1);
        auto first = static_cast<int>(frame);
        float fraction = frame - first;
        const auto* joints = clip.bytes + sizeof(detail_sample) * clip.count;
        const auto* positions = joints + clip.moving + clip.turning;
        for (auto i = 0; i < clip.moving; ++i)
        {
            int index = first * clip.moving + i;
            auto start = channel<Vector3>(positions, index);
            pose[joints[i]].position = fraction == 0 ? start : start.lerp(channel<Vector3>(positions, index + clip.moving), fraction);
        }

        sample_rotations(clip, pose, first, fraction);
    }

    struct campus_detail : worker_job
    {
        ObjectID source_id;
        AACharacterRig* body;
        AACharacterRig* source_rig;
        detail_frame* frame;
        size_t batch_index = 0;
        static constexpr double breath_period = 4;
        std::array<detail_source, source_count> sources;
        std::array<detail_target, body_count> targets;
        std::array<int, joint_count> bones;
        std::array<detail_sample, joint_count> pose;
        std::array<detail_sample, skirt_count> skirt_rest;
        Vector3 hip_offset;
        float scale;
        double seconds = runtime_random::unit() * breath_period;
        campus_eyes eyes;
        static constexpr int original_pose = -2;
        int previous_slot = -1;
        bool skirt = false;
        bool seated = false;
        bool rebound = false;

        int bind_bones(const int* indices, int count)
        {
            skirt = count == joint_count;
            for (auto i = 0; i < count; ++i)
            {
                int index = indices[i];
                if (static_cast<unsigned>(index) >= static_cast<unsigned>(body->get_bone_count()))
                {
                    if (i < body_count)
                        return -1;

                    skirt = false;
                    break;
                }

                bones[i] = index;
                if (i >= body_count)
                    skirt_rest[i - body_count] = {body->poses[index].local.origin, body->poses[index].rotation};
            }

            return skirt ? joint_count : body_count;
        }

        void original(AACharacterRig& rig)
        {
            constexpr auto pelvis = 1;
            constexpr auto reference_height = 12.33f;
            Quaternion source[source_count], rotations[body_count];
            for (auto i = 0; i < source_count; ++i)
                source[i] = rig.get_bone_global_pose(sources[i].index).basis.get_rotation_quaternion() * sources[i].bind;

            for (auto i = 0; i < body_count; ++i)
            {
                const auto& joint = targets[i];
                Quaternion parent = joint.parent < 0 ? Quaternion() : rotations[joint.parent];
                Quaternion rotation = joint.source < 0 ? parent : source[joint.source];
                if (joint.blend >= 0)
                    rotation = rotation.slerp(source[joint.blend], .5f);

                rotations[i] = rotation;
                // Inherited rotation cancels the parent's rotation in local space.
                if (joint.parent >= 0 && joint.source < 0 && joint.blend < 0)
                {
                    if (previous_slot != original_pose)
                        pose[i] = {joint.offset, targets[joint.parent].axes.inverse() * joint.axes};

                    continue;
                }

                Quaternion basis = joint.parent < 0 ? Quaternion() : parent * targets[joint.parent].axes;
                Vector3 position = joint.offset;
                if (joint.parent < 0)
                    position = rig.get_bone_global_pose(sources[pelvis].index).origin / scale + rotation.xform(hip_offset) - Vector3(0, reference_height, 0);

                pose[i] = {position, basis.inverse() * rotation * joint.axes};
            }

            previous_slot = original_pose;
        }

        int corrected(const detail_frame& input)
        {
            auto progress = detail_progress(input.clock, input.clips);
            sample_detail(input.current, pose.data(), progress.current, previous_slot != progress.slot);
            previous_slot = progress.slot;
            if (!input.incoming.bytes)
                return input.current.count;

            detail_sample incoming[joint_count];
            sample_detail(input.incoming, incoming, progress.incoming, true);
            const auto weight = simd::splat(progress.weight);
            auto i = 0;
            for (; i + static_cast<int>(simd::width) <= body_count; i += simd::width)
            {
                simd::rotation_columns a, b;
                for (unsigned lane = 0; lane < simd::width; ++lane)
                {
                    auto& joint = pose[i + lane];
                    const auto& target = incoming[i + lane];
                    joint.position = joint.position.lerp(target.position, progress.weight);
                    a.set(lane, joint.rotation);
                    b.set(lane, target.rotation);
                }

                a.write(a.read().interpolate(b.read(), weight, nullptr));
                for (unsigned lane = 0; lane < simd::width; ++lane)
                    pose[i + lane].rotation = a.get(lane);
            }

            for (; i < body_count; ++i)
            {
                pose[i].position = pose[i].position.lerp(incoming[i].position, progress.weight);
                pose[i].rotation = pose[i].rotation.slerp(incoming[i].rotation, progress.weight);
            }

            std::copy(incoming + body_count, incoming + input.incoming.count, pose.begin() + body_count);
            previous_slot = -1;
            return input.incoming.count;
        }

        bool apply(AACharacterRig& rig, int count, bool breathe)
        {
            constexpr auto chest = 2;
            const bool sitting = skirt && count > body_count;
            const bool reset = !rebound && seated != sitting;
            rebound = false;
            if (seated && !sitting)
                std::copy(skirt_rest.begin(), skirt_rest.end(), pose.begin() + body_count);

            const int active = seated || sitting ? joint_count : body_count;
            seated = sitting;
            for (auto i = 0; i < active; ++i)
            {
                Vector3 position = pose[i].position;
                if (breathe && i == chest)
                {
                    constexpr Vector3 lift(0, .06f, .025f);
                    position += pose[i].rotation.xform(lift) * static_cast<float>(Math::cos(Math::TAU * seconds / breath_period));
                }

                rig.set_motion(bones[i], position, pose[i].rotation);
            }

            return reset;
        }
    };

    int bind_campus_detail(uint64_t rig_id, const detail_binding& input, int count, uint64_t source_id)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(rig_id));
        if (!rig || (count != body_count && count != joint_count))
            return -1;

        // An outfit reuses the source, contacts and clocks. Only the target bone layout changed.
        if (!source_id)
        {
            if (!rig->detail)
                return -1;

            auto& state = *rig->detail;
            state.previous_slot = -1;
            state.seated = false;
            state.rebound = true;
            return state.bind_bones(input.bones, count);
        }

        auto* source = ObjectDB::get_instance<AACharacterRig>(ObjectID(source_id));
        if (!source)
            return -1;

        auto state = std::make_shared<campus_detail>();
        state->source_id = source->get_instance_id();
        state->body = rig;
        state->scale = input.size * input.height;
        state->hip_offset = input.hip_offset;
        std::copy_n(input.sources, source_count, state->sources.begin());
        std::copy_n(input.targets, body_count, state->targets.begin());
        for (const auto& joint : state->sources)
        {
            if (static_cast<unsigned>(joint.index) >= static_cast<unsigned>(source->get_bone_count()))
                return -1;
        }

        const int bound = state->bind_bones(input.bones, count);
        if (bound < 0)
            return -1;

        constexpr float radii[] = {.22f, .16f, .22f, .16f};
        for (auto i = 0; i < 4; ++i)
        {
            auto& contact = input.contacts[i];
            if (static_cast<unsigned>(contact.joint) >= static_cast<unsigned>(rig->get_bone_count()) || static_cast<unsigned>(contact.tip) >= static_cast<unsigned>(rig->get_bone_count()))
                return -1;

            const auto& start = rig->get_bone_global_pose(contact.joint);
            Vector3 axis = start.affine_inverse().xform(rig->get_bone_global_pose(contact.tip).origin);
            float length = axis.length();
            if (length <= CMP_EPSILON)
                return -1;

            contact.position = axis * .5f;
            contact.rotation = Quaternion(Vector3(0, 1, 0), axis / length);
            contact.radius = length * radii[i];
            contact.height = length + 2 * contact.radius;
        }

        rig->detail = std::move(state);
        return bound;
    }

    static void evaluate_detail(worker_job* job)
    {
        auto& state = *static_cast<campus_detail*>(job);
        auto& input = *state.frame;
        int count = body_count;
        if (input.current.bytes)
            count = state.corrected(input);
        else
            state.original(*state.source_rig);

        input.reset = state.apply(*state.body, count, input.current.bytes != nullptr);
    }

    int campus_detail_batch(detail_frame* frames, int count)
    {
        thread_local std::vector<campus_detail*> actors;
        actors.clear();
        for (auto i = 0; i < count; ++i)
        {
            auto& input = frames[i];
            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
            if (!rig || !rig->detail)
                return -1;

            auto* actor = rig->detail.get();
            if (actor->batch_index < actors.size() && actors[actor->batch_index] == actor)
                return -1;

            if (!input.current.bytes)
            {
                actor->source_rig = ObjectDB::get_instance<AACharacterRig>(actor->source_id);
                if (!actor->source_rig)
                    return -1;
            }

            actor->batch_index = actors.size();
            actor->frame = &input;
            actor->seconds += input.delta;
            input.openness = actor->eyes.advance(input.delta, input.closed != 0);
            actors.push_back(actor);
        }

        jobs->run_batch(actors, evaluate_detail);

        return 0;
    }
}
