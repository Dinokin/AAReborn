#include "encounter.h"
#include "../runtime_random.h"
#include "../rig/head_placement.h"
#include "../playback/playback.h"
#include "../rig/rig.h"
#include "../simd/pose_simd.h"
#include <algorithm>
#include <cmath>
#include <cstring>

namespace
{
    using aa::keyframe;
    constexpr double milliseconds_per_second = 1000;

    #include "encounter_clock.inl"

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

        auto weight = static_cast<float>(motion.reverse ? 1 - fraction : fraction);

        return motion.start + (motion.end - motion.start) * weight;
    }

    int upper_key(const keyframe* keys, const track& range, float frame, int upper)
    {
        auto first = 0;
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
        for (auto i = 0; i < count; ++i)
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
        for (auto i = 0; i < count; ++i)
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

    template <class TrackAt>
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

    void publish_packet(AACharacterRig& rig, const binding* tracks, const Transform3D* poses);

    template <class Publish>
    void sample_layer(const layer& source, float frame, Publish publish, AACharacterRig* direct = nullptr)
    {
        auto index = 0;
        for (; source.count - index >= static_cast<int>(simd::width); index += simd::width)
        {
            Transform3D poses[simd::width];
            auto track_at = [&](unsigned i) -> binding&
            {
                return source.tracks[index + i];
            };
            sample_packet(source.keys, frame, track_at, poses);

            if (direct)
            {
                for (unsigned i = 0; i < simd::width; ++i)
                    poses[i] = track_at(i).corrected(poses[i], source.fits);

                publish_packet(*direct, source.tracks + index, poses);
            }
            else
            {
                for (unsigned i = 0; i < simd::width; ++i)
                {
                    const binding& bound = track_at(i);
                    publish(bound, bound.corrected(poses[i], source.fits));
                }
            }
        }

        for (; index < source.count; ++index)
        {
            binding& bound = source.tracks[index];
            publish(bound, sample(bound, source.keys, frame, source.fits));
        }
    }

    simd::lane axis_dot(const simd::lane* a, const simd::lane* b)
    {
        using namespace simd;

        return sum(sum(product_of(a[0], b[0]), product_of(a[1], b[1])), product_of(a[2], b[2]));
    }

    simd::lane determinant(const simd::lane (&axes)[3][3])
    {
        using namespace simd;
        const auto& [x, y, z] = axes;
        const lane yz = difference(product_of(y[1], z[2]), product_of(y[2], z[1]));
        const lane xz = difference(product_of(y[0], z[2]), product_of(y[2], z[0]));
        const lane xy = difference(product_of(y[0], z[1]), product_of(y[1], z[0]));

        return sum(difference(product_of(x[0], yz), product_of(x[1], xz)), product_of(x[2], xy));
    }

    bool decompose(const Transform3D* poses, simd::endpoints& output)
    {
        using namespace simd;
        column elements[3][3];
        for (unsigned i = 0; i < width; ++i)
        {
            const Basis& basis = poses[i].basis;
            for (auto axis = 0; axis < 3; ++axis)
            {
                output.position[axis].values[i] = poses[i].origin[axis];
                for (auto row = 0; row < 3; ++row)
                    elements[axis][row].values[i] = basis[row][axis];
            }
        }

        lane axes[3][3];
        for (auto axis = 0; axis < 3; ++axis)
        {
            for (auto row = 0; row < 3; ++row)
                axes[axis][row] = elements[axis][row].read();
        }

        const lane det = determinant(axes);
        const lane signs = select(greater(det, zero_lane()), splat(1), select(less(det, zero_lane()), splat(-1), zero_lane()));

        // Match Godot's Gram-Schmidt order. Both projections of Z use the original column.
        for (auto axis = 0; axis < 3; ++axis)
        {
            lane original[3];
            for (auto row = 0; row < 3; ++row)
                original[row] = axes[axis][row];

            lane length = square_root(axis_dot(original, original));
            output.scale[axis].write(product_of(length, signs));
            for (auto previous = 0; previous < axis; ++previous)
            {
                const lane projection = axis_dot(axes[previous], original);
                for (auto row = 0; row < 3; ++row)
                    axes[axis][row] = difference(axes[axis][row], product_of(axes[previous][row], projection));
            }

            if (axis != 0)
                length = square_root(axis_dot(axes[axis], axes[axis]));

            if (!all_lanes(greater(length, zero_lane())) || !all_lanes(less(length, splat(INFINITY))))
                return false;

            for (auto row = 0; row < 3; ++row)
                axes[axis][row] = quotient(axes[axis][row], length);
        }

        #ifndef MATH_CHECKS
        // Keep Basis::get_quaternion's positive-trace branch in lanes for ordinary rotations.
        const lane trace = sum(sum(axes[0][0], axes[1][1]), axes[2][2]); if (all_lanes(greater(trace, zero_lane())) && all_lanes(greater_equal(determinant(axes), zero_lane())))
        {
            const lane root = square_root(sum(trace, splat(1)));
            const lane factor = quotient(splat(0.5f), root);
            output.w.write(product_of(root, splat(0.5f)));
            output.x.write(product_of(difference(axes[1][2], axes[2][1]), factor));
            output.y.write(product_of(difference(axes[2][0], axes[0][2]), factor));
            output.z.write(product_of(difference(axes[0][1], axes[1][0]), factor));

            return true;
        }
        #endif

        for (auto axis = 0; axis < 3; ++axis)
        {
            for (auto row = 0; row < 3; ++row)
                elements[axis][row].write(axes[axis][row]);
        }

        for (unsigned i = 0; i < width; ++i)
        {
            Basis rotation;
            for (auto axis = 0; axis < 3; ++axis)
            {
                for (auto row = 0; row < 3; ++row)
                    rotation[row][axis] = elements[axis][row].values[i];
            }

            if (rotation.determinant() < 0)
                rotation.scale(Vector3(-1, -1, -1));

            output.rotation_columns::set(i, rotation.get_quaternion());
        }

        return true;
    }

    void publish_packet(AACharacterRig& rig, const binding* tracks, const Transform3D* poses)
    {
        // Decompose the final matrices, including any fit correction, just as set_bone_pose does.
        simd::endpoints components;
        bool translated[simd::width];
        auto rotations = false;
        for (unsigned i = 0; i < simd::width; ++i)
        {
            translated[i] = poses[i].basis == Basis();
            rotations |= !translated[i];
        }

        if (rotations && !decompose(poses, components))
        {
            for (unsigned i = 0; i < simd::width; ++i)
                rig.set_bone_pose(tracks[i].bone, poses[i]);

            return;
        }

        for (unsigned i = 0; i < simd::width; ++i)
        {
            if (translated[i])
                rig.set_components(tracks[i].bone, {Quaternion(), Vector3(1, 1, 1), poses[i].origin});
            else
                rig.set_components(tracks[i].bone, {components.get(i), Vector3(components.scale[0].values[i], components.scale[1].values[i], components.scale[2].values[i]), poses[i].origin});
        }
    }

    void blend_packet(Transform3D* current, const Transform3D* incoming, float weight)
    {
        simd::pose_packet packet;
        if (decompose(current, packet.first) && decompose(incoming, packet.last))
        {
            packet.weights.write(simd::splat(weight));
            packet.evaluate(current);
        }
        else
        {
            simd::pose_packet::crossfade(current, incoming, weight);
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
            sample_layer(variation, frame, apply_variation, &rig);
            return;
        }

        constexpr int width = simd::width;
        auto index = 0;
        for (; index + width <= variation.count; index += width)
        {
            Transform3D incoming[width], current[width];
            auto track_at = [&](unsigned i) -> binding&
            {
                return variation.tracks[index + i];
            };
            sample_packet(variation.keys, frame, track_at, incoming);
            auto independent = true;
            auto translated = true;
            for (auto i = 0; i < width; ++i)
            {
                const auto& bound = track_at(i);
                incoming[i] = bound.corrected(incoming[i], variation.fits);
                current[i] = rig.get_bone_pose(bound.bone);
                translated = translated && incoming[i].basis == Basis() && current[i].basis == Basis();
                for (auto j = 0; j < i; ++j)
                    independent &= bound.bone != track_at(j).bone;
            }

            if (!independent)
            {
                for (auto i = 0; i < width; ++i)
                    apply_variation(track_at(i), incoming[i]);

                continue;
            }

            if (translated)
            {
                for (auto i = 0; i < width; ++i)
                    rig.set_components(track_at(i).bone, {Quaternion(), Vector3(1, 1, 1), current[i].origin.lerp(incoming[i].origin, weight)});

                continue;
            }

            blend_packet(current, incoming, weight);
            publish_packet(rig, variation.tracks + index, current);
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
            for (auto bone = 0; bone < rig->get_bone_count(); ++bone)
                rig->set_bone_pose(bone, rig->rest(bone));

        constexpr int width = simd::width;
        if (fade_weight < 1 && input.outgoing.matches >= width)
        {
            binding* outgoing[width];
            Transform3D incoming[width];
            int slots[width];
            auto count = 0;

            // Keep intervening unmapped tracks intact and publish in original track order.
            constexpr int capacity = width * 4;
            Transform3D pending[capacity];
            auto first = 0;
            auto length = 0;
            auto flush = [&]()
            {
                if (count == width)
                {
                    Transform3D poses[simd::width];
                    auto track_at = [&](unsigned i) -> binding&
                    {
                        return *outgoing[i];
                    };
                    sample_packet(input.outgoing.keys, outgoing_frame, track_at, poses);

                    for (auto i = 0; i < count; ++i)
                        poses[i] = outgoing[i]->corrected(poses[i], input.outgoing.fits);

                    blend_packet(poses, incoming, fade_weight);
                    for (auto i = 0; i < count; ++i)
                        pending[slots[i]] = poses[i];
                }
                else
                {
                    for (auto i = 0; i < count; ++i)
                    {
                        const auto pose = sample(*outgoing[i], input.outgoing.keys, outgoing_frame, input.outgoing.fits);
                        pending[slots[i]] = pose.interpolate_with(incoming[i], fade_weight);
                    }
                }

                auto i = 0;
                for (; i + width <= length; i += width)
                    publish_packet(*rig, input.main.tracks + first + i, pending + i);
                for (; i < length; ++i)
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
            sample_layer(input.main, frame, publish, fade_weight < 1 ? nullptr : rig);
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
        for (auto layer_index = 0; layer_index < count; ++layer_index)
        {
            const auto& group = layers[layer_index];
            for (auto i = 0; i < group.count; ++i)
            {
                int bone = group.tracks[i].bone;
                if (static_cast<unsigned>(bone) < static_cast<unsigned>(input.count))
                    rig->set_bone_pose(bone, input.poses[bone]);
            }
        }
    }

    int bind_fade(const bindings& previous, const bindings& current, int* map, int count)
    {
        std::fill_n(map, count, 0);
        for (auto i = 0; i < previous.count; ++i)
        {
            int bone = previous.tracks[i].bone;
            if (static_cast<unsigned>(bone) < static_cast<unsigned>(count))
                map[bone] = i + 1;
        }

        auto matches = 0;
        for (auto i = 0; i < current.count; ++i)
        {
            int bone = current.tracks[i].bone;
            if (static_cast<unsigned>(bone) < static_cast<unsigned>(count) && map[bone])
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
        decltype(&advance_encounter) encounter = advance_encounter;
        decltype(&sample_position) position = sample_position;
    };
}

const void* aa::encounter_api()
{
    static constexpr api functions;
    return &functions;
}
