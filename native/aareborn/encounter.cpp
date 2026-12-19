#include "encounter.h"
#include "rig.h"
#include "pose_simd.h"
#include <algorithm>
#include <cmath>

namespace
{
    struct keyframe
    {
        int32_t frame;
        Quaternion rotation;
        Vector3 position, scale;
    };

    struct track
    {
        int32_t offset, count, ordered;
    };

    struct binding
    {
        track keys;
        int32_t bone, upper, fitted;
        Transform3D fit;
    };

    struct layer
    {
        binding* tracks;
        const keyframe* keys;
        int32_t count;
    };

    struct clip
    {
        float duration, start, end;
        int32_t cycles, reverse;
    };

    struct playback
    {
        double elapsed;
        clip main, first, second;
        float variation, axis, override_frame;
    };

    struct request
    {
        uint64_t rig;
        playback timing;
        layer main, first, second, outgoing;
        const int32_t* outgoing_by_bone;
        int32_t map_size;
        clip previous;
        float fade_start, fade_seconds, mouth_origin;
        int32_t reset, neck, anatomy, pelvis;
        Transform3D neck_inverse, from_pelvis;
        Transform3D head_delta;
        float relative_frame;
    };

    float frame_at(const clip& motion, double elapsed)
    {
        double time = std::max(0.0, elapsed);
        double fraction = 0;

        if (motion.duration > 0)
        {
            double remainder = std::fmod(time, motion.duration);
            fraction = (motion.cycles > 0 && time >= motion.duration * motion.cycles) || (time > 0 && remainder == 0) ? 1 : remainder / motion.duration;
        }

        float weight = static_cast<float>(motion.reverse ? 1 - fraction : fraction);

        return motion.start + (motion.end - motion.start) * weight;
    }

    int upper_key(const keyframe* keys, const track& range, float frame, int upper)
    {
        int first = 0;
        int last = range.count - 1;

        if (!range.ordered)
        {
            while (first < last && keys[first].frame < frame)
                ++first;

            return first;
        }

        if (keys[upper].frame < frame)
        {
            if (upper == last)
                return upper;

            first = upper + 1;
            if (keys[first].frame >= frame)
                return first;
        }
        else
        {
            if (upper == 0 || keys[upper - 1].frame < frame)
                return upper;

            last = upper - 1;
            if (last == 0 || keys[last - 1].frame < frame)
                return last;
        }

        while (first < last)
        {
            int middle = first + (last - first) / 2;
            if (keys[middle].frame < frame)
                first = middle + 1;
            else
                last = middle;
        }

        return first;
    }

    Transform3D interpolate(const keyframe* keys, float frame, int upper)
    {
        const auto& after = keys[upper];
        const auto& before = upper > 0 && after.frame >= frame ? keys[upper - 1] : after;
        float weight = before.frame == after.frame ? 0 : (frame - before.frame) / (after.frame - before.frame);
        Basis basis;
        basis.set_quaternion_scale(before.rotation.slerp(after.rotation, weight).normalized(), before.scale.lerp(after.scale, weight));

        return Transform3D(basis, before.position.lerp(after.position, weight));
    }

    void initial_pose(const keyframe* keys, const track& range, float frame, Transform3D* pose)
    {
        keys += range.offset;
        *pose = interpolate(keys, frame, upper_key(keys, range, frame, 0));
    }

    void fit_pose(const Transform3D& unscaled, const Transform3D& baseline, Transform3D* fit)
    {
        *fit = unscaled.affine_inverse() * baseline;
    }

    Transform3D sample(binding& bound, const keyframe* source, float frame)
    {
        const auto* keys = source + bound.keys.offset;
        bound.upper = upper_key(keys, bound.keys, frame, bound.upper);
        Transform3D pose = interpolate(keys, frame, bound.upper);

        return bound.fitted ? aa::compose(pose, bound.fit) : pose;
    }

    template<class Publish>
    void sample_layer(const layer& source, float frame, Publish publish)
    {
        int index = 0;
        for (; source.count - index >= int(simd::width); index += simd::width)
        {
            simd::pose_packet packet;
            for (unsigned i = 0; i < simd::width; ++i)
            {
                binding& bound = source.tracks[index + i];
                const auto* keys = source.keys + bound.keys.offset;
                bound.upper = upper_key(keys, bound.keys, frame, bound.upper);
                const auto& after = keys[bound.upper];
                const auto& before = bound.upper > 0 && after.frame >= frame ? keys[bound.upper - 1] : after;
                packet.weights.values[i] = before.frame == after.frame ? 0 : (frame - before.frame) / (after.frame - before.frame);
                packet.first.set(i, before.rotation, before.position, before.scale);
                packet.last.set(i, after.rotation, after.position, after.scale);
            }

            Transform3D poses[simd::width];
            packet.evaluate(poses);

            for (unsigned i = 0; i < simd::width; ++i)
            {
                const binding& bound = source.tracks[index + i];
                publish(bound, bound.fitted ? aa::compose(poses[i], bound.fit) : poses[i]);
            }
        }

        for (; index < source.count; ++index)
        {
            binding& bound = source.tracks[index];
            publish(bound, sample(bound, source.keys, frame));
        }
    }

    void blend(AACharacterRig& rig, const layer& variation, float frame, float weight)
    {
        if (weight <= 0)
            return;

        auto apply_variation = [&](const binding& bound, Transform3D pose)
        {
            if (weight != 1)
                pose = rig.get_bone_pose(bound.bone).interpolate_with(pose, weight);

            rig.set_bone_pose(bound.bone, pose);
        };
        sample_layer(variation, frame, apply_variation);
    }

    int32_t apply(request& input)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
        if (!rig)
            return 0;

        const auto& timing = input.timing;
        float frame = frame_at(timing.main, timing.elapsed);
        input.relative_frame = frame - input.mouth_origin;
        float fade_weight = 1;
        float outgoing_frame = 0;

        if (input.outgoing.count && timing.elapsed < input.fade_seconds)
        {
            const auto& previous = input.previous;
            float delta = previous.duration == 0 ? 0 : static_cast<float>((previous.end - previous.start) * timing.elapsed / previous.duration);
            outgoing_frame = std::clamp(previous.reverse ? input.fade_start - delta : input.fade_start + delta, previous.start, previous.end);
            fade_weight = static_cast<float>(timing.elapsed / input.fade_seconds);
        }

        if (input.reset)
            for (int bone = 0; bone < rig->get_bone_count(); ++bone)
                rig->set_bone_pose(bone, rig->rest(bone));

        auto apply_main = [&](const binding& bound, Transform3D pose)
        {
            if (fade_weight < 1 && bound.bone < input.map_size)
            {
                int outgoing = input.outgoing_by_bone[bound.bone] - 1;
                if (outgoing >= 0)
                    pose = sample(input.outgoing.tracks[outgoing], input.outgoing.keys, outgoing_frame).interpolate_with(pose, fade_weight);
            }

            rig->set_bone_pose(bound.bone, pose);
        };
        sample_layer(input.main, frame, apply_main);

        if (input.anatomy >= 0)
        {
            Transform3D pose = rig->get_bone_global_pose(input.pelvis) * input.from_pelvis;
            int parent = rig->get_bone_parent(input.anatomy);
            rig->set_bone_pose(input.anatomy, parent < 0 ? pose : rig->get_bone_global_pose(parent).affine_inverse() * pose);
        }

        // Recovery uses one absolute frame. Otherwise the variations follow the main clip in sequence.
        bool recovery = timing.override_frame >= 0;
        float variation = recovery ? timing.variation : std::clamp(timing.variation, 0.f, 1.f);
        float axis = std::clamp(timing.axis, 0.f, 1.f);
        float relative = frame - timing.main.start;
        blend(*rig, input.first, recovery ? timing.override_frame : std::clamp(relative + timing.first.start, timing.first.start, timing.first.end), variation * axis);
        blend(*rig, input.second, recovery ? timing.override_frame : std::clamp(relative + timing.second.start, timing.second.start, timing.second.end), variation * (1 - axis));
        input.head_delta = rig->get_bone_global_pose(input.neck) * input.neck_inverse;

        return 1;
    }

    struct loop_clock
    {
        double absolute, elapsed;
        int32_t boundary, finished;
    };

    void advance(loop_clock& clock, const clip& motion, double elapsed)
    {
        double previous = clock.elapsed;
        clock.elapsed += std::max(0.0, elapsed - clock.absolute);
        clock.absolute = elapsed;
        float limit = motion.duration * motion.cycles;
        clock.boundary = motion.duration > 0 && previous > 0 && (motion.cycles == 0 || previous <= limit)
                && std::ceil(clock.elapsed / motion.duration) > std::ceil(previous / motion.duration);
        clock.finished = motion.duration > 0 && motion.cycles > 0 && clock.elapsed > limit;
    }

    static_assert(sizeof(request) == 392 && sizeof(binding) == 72 && sizeof(keyframe) == 44);

    struct api
    {
        decltype(&frame_at) frame = frame_at;
        decltype(&initial_pose) initial = initial_pose;
        decltype(&fit_pose) fit = fit_pose;
        decltype(&apply) pose = apply;
        decltype(&advance) tick = advance;
    };
}

const void* aa::encounter_api()
{
    static const api functions;
    return &functions;
}
