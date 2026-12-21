#include "encounter.h"
#include "playback.h"
#include "rig.h"
#include "pose_simd.h"
#include <algorithm>
#include <cmath>
#include <cstring>

namespace
{
    struct keyframe
    {
        int32_t frame;
        Quaternion rotation;
        Vector3 position, scale;
    };

    struct key_block
    {
        int32_t source_bytes, destination, count;
    };

    void decode_keys(const uint8_t* bytes, keyframe* keys, const key_block* blocks, int count)
    {
        // XA tracks can start unaligned and have two unused floats after the quaternion.
        constexpr int stride = 52;
        constexpr int position_offset = 28;
        for (int i = 0; i < count; ++i)
        {
            const auto& block = blocks[i];
            const auto* source = bytes + block.source_bytes;
            for (int j = 0; j < block.count; ++j, source += stride)
            {
                auto& key = keys[block.destination + j];
                std::memcpy(&key.frame, source, sizeof(key.frame));
                std::memcpy(&key.rotation, source + sizeof(key.frame), sizeof(Quaternion));
                std::memcpy(&key.position, source + position_offset, sizeof(Vector3));
                std::memcpy(&key.scale, source + position_offset + sizeof(Vector3), sizeof(Vector3));
                key.rotation *= 1.f / key.rotation.length();
            }
        }
    }

    struct track
    {
        int32_t offset, count, ordered;
    };

    struct binding
    {
        track keys;
        int32_t bone, upper, fit;
        simd::rotation_arc arc;

        Transform3D corrected(const Transform3D& pose, const Transform3D* fits) const
        {
            return fit ? aa::compose(pose, fits[fit - 1]) : pose;
        }
    };

    struct layer
    {
        binding* tracks;
        const keyframe* keys;
        int32_t count;
        const Transform3D* fits;
    };

    struct fade_source
    {
        binding* tracks;
        const keyframe* keys;
        int32_t matches;
        const Transform3D* fits;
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
        layer main, first, second;
        fade_source outgoing;
        const int32_t* outgoing_by_bone;
        int32_t map_size;
        clip previous;
        float fade_start, fade_seconds, mouth_origin;
        int32_t reset, neck, anatomy, pelvis;
        Transform3D neck_inverse, from_pelvis;
        float relative_frame;
        const aa::HeadPiece* head;
        int32_t piece_count;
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

    void initial_pose(const keyframe* keys, const track* ranges, const clip& window, Transform3D* poses, int count)
    {
        float frame = window.reverse ? window.end : window.start;
        for (int i = 0; i < count; ++i)
        {
            const auto* source = keys + ranges[i].offset;
            poses[i] = interpolate(source, frame, upper_key(source, ranges[i], frame, 0));
        }
    }

    struct fit_request
    {
        int32_t index;
        Transform3D unscaled, baseline;
        int32_t bone;
    };

    static_assert(sizeof(fit_request) == 104);

    void fit_pose(fit_request* requests, int count, uint64_t staged)
    {
        const auto* rig = staged ? ObjectDB::get_instance<AACharacterRig>(ObjectID(staged)) : nullptr;
        for (int i = 0; i < count; ++i)
        {
            auto& request = requests[i];
            request.baseline = request.unscaled.affine_inverse() * (rig ? rig->rest(request.bone) : request.baseline);
        }
    }

    Transform3D sample(binding& bound, const keyframe* source, float frame, const Transform3D* fits)
    {
        const auto* keys = source + bound.keys.offset;
        bound.upper = upper_key(keys, bound.keys, frame, bound.upper);
        Transform3D pose = interpolate(keys, frame, bound.upper);

        return bound.corrected(pose, fits);
    }

    template<class TrackAt>
    void sample_packet(const keyframe* source, float frame, TrackAt track_at, Transform3D* poses)
    {
        simd::pose_packet packet;
        simd::key_intervals intervals;
        simd::rotation_arc* arcs[simd::width];
        for (unsigned i = 0; i < simd::width; ++i)
        {
            binding& bound = track_at(i);
            arcs[i] = &bound.arc;
            const auto* keys = source + bound.keys.offset;
            bound.upper = upper_key(keys, bound.keys, frame, bound.upper);
            const auto& after = keys[bound.upper];
            const auto& before = bound.upper > 0 && after.frame >= frame ? keys[bound.upper - 1] : after;
            intervals.set(i, before.frame, after.frame);
            packet.first.set(i, before.rotation, before.position, before.scale);
            packet.last.set(i, after.rotation, after.position, after.scale);
        }

        packet.weights.write(intervals.weights(frame));
        packet.evaluate(poses, arcs);
    }

    template<class Publish>
    void sample_layer(const layer& source, float frame, Publish publish)
    {
        int index = 0;
        for (; source.count - index >= int(simd::width); index += simd::width)
        {
            Transform3D poses[simd::width];
            auto track_at = [&](unsigned i) -> binding& { return source.tracks[index + i]; };
            sample_packet(source.keys, frame, track_at, poses);

            for (unsigned i = 0; i < simd::width; ++i)
            {
                const binding& bound = track_at(i);
                publish(bound, bound.corrected(poses[i], source.fits));
            }
        }

        for (; index < source.count; ++index)
        {
            binding& bound = source.tracks[index];
            publish(bound, sample(bound, source.keys, frame, source.fits));
        }
    }

    void blend(AACharacterRig& rig, const layer& variation, float frame, float weight)
    {
        if (weight <= 0)
            return;

        auto apply_variation = [&](const binding& bound, Transform3D pose)
        {
            if (weight != 1)
            {
                const auto& current = rig.get_bone_pose(bound.bone);
                if (pose.basis == Basis() && current.basis == Basis())
                    pose.origin = current.origin.lerp(pose.origin, weight);
                else
                    pose = current.interpolate_with(pose, weight);
            }

            rig.set_bone_pose(bound.bone, pose);
        };
        if (weight == 1)
        {
            sample_layer(variation, frame, apply_variation);
            return;
        }

        constexpr int width = simd::width;
        int index = 0;
        for (; index + width <= variation.count; index += width)
        {
            Transform3D incoming[width], current[width];
            auto track_at = [&](unsigned i) -> binding& { return variation.tracks[index + i]; };
            sample_packet(variation.keys, frame, track_at, incoming);
            bool independent = true;
            bool translated = true;
            for (int i = 0; i < width; ++i)
            {
                const auto& bound = track_at(i);
                incoming[i] = bound.corrected(incoming[i], variation.fits);
                current[i] = rig.get_bone_pose(bound.bone);
                translated = translated && incoming[i].basis == Basis() && current[i].basis == Basis();
                for (int j = 0; j < i; ++j)
                    independent &= bound.bone != track_at(j).bone;
            }

            if (!independent || translated)
            {
                for (int i = 0; i < width; ++i)
                    apply_variation(track_at(i), incoming[i]);

                continue;
            }

            simd::pose_packet::crossfade(current, incoming, weight);
            for (int i = 0; i < width; ++i)
                rig.set_bone_pose(track_at(i).bone, current[i]);
        }

        for (; index < variation.count; ++index)
        {
            auto& bound = variation.tracks[index];
            apply_variation(bound, sample(bound, variation.keys, frame, variation.fits));
        }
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

        if (input.outgoing.matches && timing.elapsed < input.fade_seconds)
        {
            const auto& previous = input.previous;
            float delta = previous.duration == 0 ? 0 : static_cast<float>((previous.end - previous.start) * timing.elapsed / previous.duration);
            outgoing_frame = std::clamp(previous.reverse ? input.fade_start - delta : input.fade_start + delta, previous.start, previous.end);
            fade_weight = static_cast<float>(timing.elapsed / input.fade_seconds);
        }

        if (input.reset)
            for (int bone = 0; bone < rig->get_bone_count(); ++bone)
                rig->set_bone_pose(bone, rig->rest(bone));

        constexpr int width = simd::width;
        if (fade_weight < 1 && input.outgoing.matches >= width)
        {
            binding* outgoing[width];
            Transform3D incoming[width];
            int slots[width];
            int count = 0;

            // Keep intervening unmapped tracks intact and publish in original track order.
            constexpr int capacity = width * 4;
            Transform3D pending[capacity];
            int first = 0;
            int length = 0;
            auto flush = [&]()
            {
                if (count == width)
                {
                    Transform3D poses[simd::width];
                    auto track_at = [&](unsigned i) -> binding& { return *outgoing[i]; };
                    sample_packet(input.outgoing.keys, outgoing_frame, track_at, poses);

                    for (int i = 0; i < count; ++i)
                        poses[i] = outgoing[i]->corrected(poses[i], input.outgoing.fits);

                    simd::pose_packet::crossfade(poses, incoming, fade_weight);
                    for (int i = 0; i < count; ++i)
                        pending[slots[i]] = poses[i];
                }
                else
                {
                    for (int i = 0; i < count; ++i)
                    {
                        const auto pose = sample(*outgoing[i], input.outgoing.keys, outgoing_frame, input.outgoing.fits);
                        pending[slots[i]] = pose.interpolate_with(incoming[i], fade_weight);
                    }
                }

                for (int i = 0; i < length; ++i)
                    rig->set_bone_pose(input.main.tracks[first + i].bone, pending[i]);

                first += length;
                length = 0;
                count = 0;
            };

            auto apply_main = [&](const binding& bound, const Transform3D& pose)
            {
                const int mapped = bound.bone < input.map_size ? input.outgoing_by_bone[bound.bone] : 0;
                if (mapped > 0)
                {
                    outgoing[count] = input.outgoing.tracks + mapped - 1;
                    slots[count] = length;
                    incoming[count++] = pose;
                }
                else
                {
                    pending[length] = pose;
                }

                ++length;
                if (count == width || length == capacity)
                    flush();
            };
            sample_layer(input.main, frame, apply_main);
            if (length)
                flush();
        }
        else
        {
            auto publish = [&](const binding& bound, Transform3D pose)
            {
                if (fade_weight < 1 && bound.bone < input.map_size)
                {
                    const int mapped = input.outgoing_by_bone[bound.bone];
                    if (mapped > 0)
                        pose = sample(input.outgoing.tracks[mapped - 1], input.outgoing.keys, outgoing_frame, input.outgoing.fits).interpolate_with(pose, fade_weight);
                }

                rig->set_bone_pose(bound.bone, pose);
            };
            sample_layer(input.main, frame, publish);
        }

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
        if (input.piece_count)
            aa::place_head(rig->get_bone_global_pose(input.neck) * input.neck_inverse, input.head, input.piece_count, input.reset);

        return 1;
    }

    void advance(aa::loop_clock& clock, const clip& motion, double elapsed)
    {
        aa::advance_loop(clock, motion.duration, motion.cycles, elapsed);
    }

    static_assert(sizeof(request) == 392 && sizeof(binding) == 36 && sizeof(keyframe) == 44);

    struct bindings
    {
        const binding* tracks;
        int count;
    };

    struct baseline
    {
        uint64_t rig;
        const Transform3D* poses;
        int count;
    };

    static_assert(sizeof(bindings) == 16 && sizeof(baseline) == 24);

    void reset_tracks(const baseline& input, const bindings* layers, int count)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
        ERR_FAIL_NULL(rig);
        for (int layer_index = 0; layer_index < count; ++layer_index)
        {
            const auto& group = layers[layer_index];
            for (int i = 0; i < group.count; ++i)
            {
                int bone = group.tracks[i].bone;
                if (unsigned(bone) < unsigned(input.count))
                    rig->set_bone_pose(bone, input.poses[bone]);
            }
        }
    }

    int bind_fade(const bindings& previous, const bindings& current, int* map, int count)
    {
        std::fill_n(map, count, 0);
        for (int i = 0; i < previous.count; ++i)
        {
            int bone = previous.tracks[i].bone;
            if (unsigned(bone) < unsigned(count))
                map[bone] = i + 1;
        }

        int matches = 0;
        for (int i = 0; i < current.count; ++i)
        {
            int bone = current.tracks[i].bone;
            if (unsigned(bone) < unsigned(count) && map[bone])
                ++matches;
        }

        return matches;
    }

    struct api
    {
        decltype(&frame_at) frame = frame_at;
        decltype(&initial_pose) initial = initial_pose;
        decltype(&fit_pose) fit = fit_pose;
        decltype(&apply) pose = apply;
        decltype(&advance) tick = advance;
        decltype(&reset_tracks) reset = reset_tracks;
        decltype(&bind_fade) fade = bind_fade;
        decltype(&decode_keys) decode = decode_keys;
    };
}

const void* aa::encounter_api()
{
    static const api functions;
    return &functions;
}
