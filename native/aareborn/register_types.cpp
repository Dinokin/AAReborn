#include "register_types.h"
#include "audio.h"
#include "core/config/engine.h"
#include "core/io/compression.h"
#include "core/object/class_db.h"
#include "rig.h"
#include "scene/3d/node_3d.h"
#include "scene/resources/3d/skin.h"
#include "pose_simd.h"
#include "campus_hair.h"
#include "face.h"
#include "mmd.h"
#include "encounter.h"
#include "playback.h"
#include "sequence.h"
#include "jobs.h"
#include "servers/rendering/rendering_server.h"
#include "core/object/callable_mp.h"

#include <algorithm>
#include <cstring>
#include <memory>
#include <zstd.h>

aa::job_queue* aa::jobs = nullptr;

namespace
{
    enum class Encoding : int32_t
    {
        Quaternion = 0,
        Basis = 1,
        Euler = 2
    };

    struct Segment
    {
        int32_t frame;
        int32_t lower;
        int32_t upper;
    };

    struct Track
    {
        int32_t offset;
        int32_t count;
        Encoding encoding;
        int32_t dense;
        int32_t destination;
        Segment current;
        Segment incoming;
    };

    struct Key
    {
        int32_t frame;
        Vector3 first;
        Vector3 second;
        Vector3 third;
        Vector3 fourth;
    };

    struct Sampling
    {
        const uint8_t* bytes;
        Track* tracks;
        Transform3D* poses;
        int32_t count;
        float frame;
        float incoming;
        float weight;
    };

    struct Frame
    {
        Transform3D local;
        Transform3D global;
        int32_t parent;
        int32_t changed;
        Transform3D rest;
        int32_t slot;
    };

    struct LocalSlot
    {
        Transform3D pose;
        int32_t active;
    };

    struct Bone
    {
        int32_t index;
        int32_t frame;
        int32_t parent_frame;
        int32_t parent_bone;
    };

    struct IndexedBone;
    struct PhotoJoint;

    struct Submission
    {
        uint64_t skeleton;
        const Bone* bones;
        const IndexedBone* skirt;
        const Transform3D* samples;
        PhotoJoint* photo;
        const aa::HeadPiece* pieces;
        Transform3D neck_inverse, head_adjustment;
        int32_t count, skirt_count, photo_count, piece_count;
        int32_t first, neck, neck_bone, reset;
    };

    static_assert(sizeof(Key) == 52 && sizeof(Track) == 44 && sizeof(Sampling) == 40);
    static_assert(sizeof(Frame) == 156 && sizeof(LocalSlot) == 52 && sizeof(Bone) == 16 && sizeof(Submission) == 176);

    // XA keys follow variable-length names and are not necessarily aligned.
    int32_t key_frame(const uint8_t* keys, int index)
    {
        int32_t frame;
        std::memcpy(&frame, keys + index * sizeof(Key), sizeof(frame));
        return frame;
    }

    void locate(const uint8_t* keys, int last, int frame, Segment& segment)
    {
        if (segment.frame == frame)
            return;

        if (segment.upper == segment.lower + 1 && key_frame(keys, segment.lower) < frame && frame + 1 < key_frame(keys, segment.upper))
        {
            segment.frame = frame;
            return;
        }

        segment.frame = frame;
        auto low = 0;
        int high = last;
        while (low + 1 < high)
        {
            int middle = (low + high) / 2;
            int stamp = key_frame(keys, middle);
            if (stamp == frame)
            {
                low = middle;
                high = middle;
                break;
            }

            if (stamp > frame)
                high = middle;
            else
                low = middle;
        }

        segment.lower = key_frame(keys, high) == frame ? high : low;
        low = 0;
        high = last;
        while (low + 1 < high)
        {
            int middle = (low + high) / 2;
            if (key_frame(keys, middle) > frame + 1)
                high = middle;
            else
                low = middle;
        }

        segment.upper = key_frame(keys, low) == frame + 1 ? low : high;
    }

    Quaternion rotation(const Key& key)
    {
        return Quaternion(key.first.x, key.first.y, key.first.z, key.second.x).normalized();
    }

    void locate_track(const uint8_t* keys, const Track& track, float frame, Segment& segment)
    {
        int last = track.count - 1;
        // Sparse selection probes the following integer frame even during extrapolation.
        constexpr int last_probe = INT32_MAX - 1;
        int whole = frame >= static_cast<float>(INT32_MAX) ? last_probe : static_cast<int>(frame);
        if (track.dense)
        {
            segment.lower = std::clamp(whole, 0, last);
            segment.upper = std::clamp(whole + 1, 0, last);
        }
        else
        {
            locate(keys, last, whole, segment);
        }
    }

    Transform3D evaluate(const uint8_t* keys, const Track& track, float frame, Segment& segment)
    {
        locate_track(keys, track, frame, segment);
        Key from;
        Key to;
        std::memcpy(&from, keys + segment.lower * sizeof(Key), sizeof(Key));
        std::memcpy(&to, keys + segment.upper * sizeof(Key), sizeof(Key));
        float blend = from.frame == to.frame ? 0 : (frame - from.frame) / (static_cast<float>(to.frame) - from.frame);

        switch (track.encoding)
        {
            case Encoding::Basis:
            {
                Transform3D start(Basis(from.first, from.second, from.third), Vector3());
                Transform3D end(Basis(to.first, to.second, to.third), Vector3());
                return start.interpolate_with(end, blend);
            }
            case Encoding::Euler:
            {
                Vector3 position = from.first.lerp(to.first, blend);
                Vector3 angles = from.second.lerp(to.second, blend);
                Vector3 scale = from.third.lerp(to.third, blend);
                Vector3 pivot = from.fourth.lerp(to.fourth, blend);
                Basis basis = Basis::from_euler(angles, EulerOrder::ZYX).scaled_local(scale);
                return Transform3D(basis, position + pivot - basis.xform(pivot));
            }
            case Encoding::Quaternion: default:
            {
                Quaternion orientation = rotation(from).slerp(rotation(to), blend).normalized();
                return Transform3D(Basis(orientation).scaled_local(from.fourth.lerp(to.fourth, blend)), from.third.lerp(to.third, blend));
            }
        }
    }

    enum class PoseResult : int
    {
        missing,
        sample,
        fallback
    };

    struct InitialTrack
    {
        int offset, count;
        Transform3D pose;
        PoseResult result;
    };

    static_assert(sizeof(InitialTrack) == 60);

    Transform3D initial_transform(const uint8_t* keys, int index)
    {
        Key key;
        std::memcpy(&key, keys + index * sizeof(Key), sizeof(Key));
        return Transform3D(Basis(rotation(key)).scaled_local(key.fourth), key.third);
    }

    void initial_pose(const uint8_t* bytes, InitialTrack* tracks, int count, float frame)
    {
        for (auto i = 0; i < count; ++i)
        {
            auto& track = tracks[i];
            const auto* keys = bytes + track.offset;
            int previous = -1;
            track.result = PoseResult::missing;
            for (auto j = 0; j < track.count; ++j)
            {
                const int current = key_frame(keys, j);
                if (current < frame)
                {
                    previous = current;
                    continue;
                }

                track.pose = initial_transform(keys, j);
                if (previous >= 0)
                    track.pose = initial_transform(keys, j - 1).interpolate_with(track.pose, (frame - previous) / (current - previous));

                track.result = PoseResult::sample;
                break;
            }

            if (track.result == PoseResult::missing && previous >= 0)
            {
                track.pose = initial_transform(keys, track.count - 1);
                track.result = PoseResult::fallback;
            }
        }
    }

    int bind_motion(const Sampling* request)
    {
        auto active = 0;
        for (auto i = 0; i < request->count; ++i)
        {
            auto track = request->tracks[i];
            const auto* keys = request->bytes + track.offset;
            track.current = track.incoming = {-1, 0, 0};
            if (track.count == 1)
            {
                track.dense = 1;
                request->poses[i] = evaluate(keys, track, 0, track.current);
                continue;
            }

            int32_t last;
            std::memcpy(&last, keys + (track.count - 1) * sizeof(Key), sizeof(last));
            track.dense = last < track.count;
            track.destination = i;
            request->tracks[active++] = track;
        }

        // Each track writes its original destination, so mixed encodings can share full packets.
        if (active >= static_cast<int>(simd::width))
            std::partition(request->tracks, request->tracks + active, [](const Track& track)
            {
                return track.encoding == Encoding::Quaternion;
            });

        return active;
    }

    void sample_quaternions(const Sampling& request, Track* tracks, bool incoming, Transform3D* output)
    {
        simd::pose_packet packet;
        float frame = incoming ? request.incoming : request.frame;

        for (unsigned i = 0; i < simd::width; ++i)
        {
            Track& track = tracks[i];
            Segment& segment = incoming ? track.incoming : track.current;
            const uint8_t* keys = request.bytes + track.offset;
            locate_track(keys, track, frame, segment);
            Key from, to;
            std::memcpy(&from, keys + segment.lower * sizeof(Key), sizeof(Key));
            std::memcpy(&to, keys + segment.upper * sizeof(Key), sizeof(Key));
            packet.weights.values[i] = from.frame == to.frame ? 0 : (frame - from.frame) / (static_cast<float>(to.frame) - from.frame);
            packet.first.set(i, Quaternion(from.first.x, from.first.y, from.first.z, from.second.x), from.third, from.fourth);
            packet.last.set(i, Quaternion(to.first.x, to.first.y, to.first.z, to.second.x), to.third, to.fourth);
        }

        packet.evaluate<true>(output);
    }

    struct Scatter;
    void scatter(const Scatter& input, const Transform3D* samples);

    void sample(const Sampling* request, const Scatter* output)
    {
        auto index = 0;
        while (index < request->count)
        {
            int end = index;
            while (end < request->count && request->tracks[end].encoding == Encoding::Quaternion)
                ++end;

            for (; end - index >= static_cast<int>(simd::width); index += simd::width)
            {
                Track* tracks = request->tracks + index;
                Transform3D poses[simd::width];
                sample_quaternions(*request, tracks, false, poses);

                if (request->incoming >= 0)
                {
                    Transform3D incoming[simd::width];
                    sample_quaternions(*request, tracks, true, incoming);

                    simd::pose_packet::crossfade(poses, incoming, request->weight);
                }

                for (unsigned slot = 0; slot < simd::width; ++slot)
                    request->poses[tracks[slot].destination] = poses[slot];
            }

            if (end < request->count)
                ++end;

            for (; index < end; ++index)
            {
                Track& track = request->tracks[index];
                const uint8_t* keys = request->bytes + track.offset;
                Transform3D pose = evaluate(keys, track, request->frame, track.current);

                if (request->incoming >= 0)
                    pose = pose.interpolate_with(evaluate(keys, track, request->incoming, track.incoming), request->weight);

                request->poses[track.destination] = pose;
            }
        }

        if (output)
            scatter(*output, request->poses);
    }

    struct Scatter
    {
        const int32_t* slots;
        LocalSlot* output;
        const Frame* frames;
        const Basis* rotations;
        int32_t count, ribbon, alternate;
    };

    static_assert(sizeof(Scatter) == 48);

    void scatter(const Scatter& input, const Transform3D* samples)
    {
        for (auto i = 0; i < input.count; ++i)
            input.output[input.slots[i]] = {samples[i], 1};

        if (!input.rotations)
            return;

        auto rotate = [&](int index, const Basis& rotation)
        {
            if (index < 0)
                return;

            LocalSlot& slot = input.output[index];
            if (!slot.active)
                slot = {input.frames[index].rest, 1};

            slot.pose.basis *= rotation;
        };

        rotate(input.ribbon, input.rotations[0]);
        rotate(input.alternate, input.rotations[1]);
    }

    bool matches(const Transform3D& previous, const Transform3D& current)
    {
        const float* a = &previous.basis[0].x;
        const float* b = &current.basis[0].x;
        #if defined(__aarch64__) || defined(_M_ARM64)
        const auto head = vceqq_f32(vld1q_f32(a), vld1q_f32(b)); const auto middle = vceqq_f32(vld1q_f32(a + 4), vld1q_f32(b + 4)); const auto tail = vceqq_f32(vld1q_f32(a + 8), vld1q_f32(b + 8)); return vminvq_u32(vandq_u32(head, vandq_u32(middle, tail))) != 0;
        #else
        const auto head = _mm256_cmp_ps(_mm256_loadu_ps(a), _mm256_loadu_ps(b), _CMP_EQ_OQ);
        const auto tail = _mm_cmpeq_ps(_mm_loadu_ps(a + 8), _mm_loadu_ps(b + 8));

        return _mm256_movemask_ps(head) == 0xff && _mm_movemask_ps(tail) == 0xf;
        #endif
    }

    struct Mapping
    {
        Frame* frames;
        LocalSlot* locals;
        int32_t count, first, waist;
        Vector3 scale;
    };

    static_assert(sizeof(Mapping) == 40);

    void map_frames(const Mapping& input, Transform3D& authored)
    {
        auto* frames = input.frames;
        const auto* locals = input.locals;
        for (auto i = 0; i < input.count; i++)
        {
            Frame& frame = frames[i];
            const auto& local = frame.slot >= 0 && locals[frame.slot].active ? locals[frame.slot].pose : frame.rest;
            frame.changed = input.first || !matches(frame.local, local);

            if (frame.changed)
                frame.local = local;
            else if (frame.parent >= 0)
                frame.changed = frames[frame.parent].changed;

            if (frame.changed)
                frame.global = frame.parent < 0 ? frame.local : aa::compose(frames[frame.parent].global, frame.local);
        }

        // Children inherit the authored waist, before the draw-space correction.
        if (input.waist >= 0)
        {
            auto& waist = frames[input.waist].global;
            authored = waist;
            waist.basis = waist.basis.scaled_local(input.scale);
        }
    }

    Transform3D resolve(const Frame* frames, const LocalSlot* locals, int index)
    {
        const Frame& frame = frames[index];
        const auto parent = frame.parent < 0 ? Transform3D() : resolve(frames, locals, frame.parent);
        if (frame.slot < 0)
            return parent;

        const LocalSlot& local = locals[frame.slot];

        return aa::compose(parent, local.active ? local.pose : frame.rest);
    }

    struct View
    {
        uint64_t model, body;
        double delta;
        int32_t spine, slot, reference, write_spine;
    };

    using aa::Neck;

    static_assert(sizeof(Neck) == 64 && sizeof(View) == 40);

    int update_view(const Mapping& input, const View& view, aa::BreathClock* state, const Neck* neck)
    {
        aa::CameraView camera;
        if (!aa::camera_target(view.model, &camera))
            return 0;

        auto frame = [&input](int index)
        {
            if (index < 0)
                return Transform3D();

            auto pose = resolve(input.frames, input.locals, index);
            if (index == input.waist)
                pose.basis = pose.basis.scaled_local(input.scale);

            return pose;
        };

        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(view.body));
        if (!rig)
            return 0;

        if (view.reference >= 0)
        {
            const aa::Breath breath {view.delta, camera.position, frame(view.reference).origin, camera.world};
            auto spine = view.slot >= 0 && input.locals[view.slot].active ? input.locals[view.slot].pose : rig->rest(view.spine);
            aa::breathe(*state, breath, spine);
            if (view.write_spine)
                input.locals[view.slot] = {spine, 1};
        }

        if (!neck)
            return 0;

        // The neck must see the current breath before the remaining skeleton is mapped.
        Transform3D poses[2];
        poses[1] = frame(neck->parent);
        if (neck->neck >= 0 && neck->neck != input.waist && neck->parent != input.waist && input.frames[neck->neck].parent == neck->parent)
        {
            const auto& joint = input.frames[neck->neck];
            if (joint.slot < 0)
            {
                poses[0] = poses[1];
            }
            else
            {
                const auto& local = input.locals[joint.slot];
                poses[0] = aa::compose(poses[1], local.active ? local.pose : joint.rest);
            }
        }
        else
        {
            poses[0] = frame(neck->neck);
        }

        if (neck->parent < 0 && neck->parent_bone >= 0)
            poses[1] = rig->get_bone_global_pose(neck->parent_bone);

        Vector3 target;
        if (neck->base)
        {
            const auto anchor = neck->anchor >= 0 && neck->anchor == neck->parent ? poses[1] : frame(neck->anchor);
            target = aa::compose(aa::compose(anchor, *neck->base), *neck->offset).origin;
        }
        else if (neck->camera)
        {
            target = camera.local();
        }

        aa::apply_neck(*neck, poses, target);
        if (neck->write_neck)
            input.locals[neck->neck] = {poses[0], 1};

        return 1;
    }

    void compose_frame(const Transform3D& parent, const Transform3D& local, int relative, Transform3D& output)
    {
        output = aa::compose(relative ? parent.affine_inverse() : parent, local);
    }

    void rotate_photo(Transform3D& joint, Transform3D* mirror, const Vector3& radians)
    {
        const Basis rotation = Basis::from_euler(radians);
        joint.basis = rotation.scaled_local(joint.basis.get_scale());

        if (mirror)
        {
            const Basis reflection = Basis::from_scale(Vector3(-1, 1, 1));
            mirror->basis = (reflection * rotation * reflection).scaled_local(mirror->basis.get_scale());
        }
    }

    struct IndexedBone
    {
        int32_t bone, track;
    };

    void submit_indexed(uint64_t skeleton, const IndexedBone* bindings, const Transform3D* samples, int count)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(skeleton));
        ERR_FAIL_NULL(rig);

        for (auto i = 0; i < count; ++i)
            rig->set_bone_pose(bindings[i].bone, samples[bindings[i].track]);
    }

    void submit_body(AACharacterRig& rig, const Submission& request, const Frame* frames)
    {
        int previous = -1;
        Transform3D inverse;
        for (auto i = 0; i < request.count; i++)
        {
            const Bone& bone = request.bones[i];
            Transform3D pose = frames[bone.frame].global;

            if (bone.parent_frame >= 0)
            {
                if (previous != bone.parent_frame)
                {
                    previous = bone.parent_frame;
                    inverse = frames[previous].global.affine_inverse();
                }

                pose = aa::compose(inverse, pose);
            }
            else if (bone.parent_bone >= 0)
            {
                pose = aa::compose(rig.get_bone_global_pose(bone.parent_bone).affine_inverse(), pose);
            }

            rig.set_bone_pose(bone.index, pose);
        }
    }

    void attach(uint64_t skeleton, const Transform3D* delta, int reset)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(skeleton));
        ERR_FAIL_NULL(rig);
        if (reset)
            for (auto bone = 0; bone < rig->get_bone_count(); ++bone)
            {
                if (rig->get_bone_parent(bone) >= 0)
                    rig->set_bone_pose(bone, rig->rest(bone));
            }

        for (int bone = rig->get_first_root(); bone >= 0; bone = rig->get_bone_sibling(bone))
            rig->set_bone_pose(bone, *delta * rig->rest(bone));
    }

    using aa::HeadPiece;
    using aa::place_head;

    using aa::HeadBinding;
    using aa::move_head;

    static_assert(sizeof(HeadPiece) == 64 && sizeof(HeadBinding) == 64);
}

namespace aa
{
    void place_head(const Transform3D& delta, const HeadPiece* pieces, int count, int reset)
    {
        uint64_t previous = 0;
        AACharacterRig* rig = nullptr;

        for (auto i = 0; i < count; ++i)
        {
            const auto& piece = pieces[i];

            constexpr int live_roots = -2;
            if (piece.bone == live_roots)
            {
                attach(piece.instance, &delta, reset);
                continue;
            }

            if (piece.bone < 0)
            {
                auto* node = ObjectDB::get_instance<Node3D>(ObjectID(piece.instance));
                ERR_FAIL_NULL(node);
                node->set_transform(compose(delta, piece.rest));
                continue;
            }

            if (previous != piece.instance)
            {
                rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(piece.instance));
                ERR_FAIL_NULL(rig);
                previous = piece.instance;

                if (reset)
                    for (auto bone = 0; bone < rig->get_bone_count(); ++bone)
                        rig->set_bone_pose(bone, rig->rest(bone));
            }

            ERR_FAIL_INDEX(piece.bone, rig->get_bone_count());
            rig->set_bone_pose(piece.bone, compose(delta, piece.rest));
        }
    }

    void move_head(const HeadBinding& binding, const HeadPiece* pieces, int count, int reset)
    {
        auto* body = ObjectDB::get_instance<AACharacterRig>(ObjectID(binding.body));
        ERR_FAIL_NULL(body);
        ERR_FAIL_INDEX(binding.neck, body->get_bone_count());
        const auto delta = compose(body->get_bone_global_pose(binding.neck), binding.inverse_neck);
        place_head(delta, pieces, count, reset);
    }
}

namespace
{
    struct HeadOrigin
    {
        Transform3D reference;
        uint64_t rig;
        int bone, inverted;
    };

    struct HeadPlacement
    {
        const HeadPiece* pieces;
        int count, reset;
    };

    void submit_head(const HeadPlacement& placement, const Transform3D& pose, const HeadOrigin* origin)
    {
        Transform3D delta = pose;
        if (origin)
        {
            auto inverse = origin->inverted ? origin->reference : origin->reference.affine_inverse();
            if (origin->rig)
            {
                auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(origin->rig));
                ERR_FAIL_NULL(rig);
                ERR_FAIL_INDEX(origin->bone, rig->get_bone_count());
                delta = aa::compose(aa::compose(rig->get_bone_global_pose(origin->bone), inverse), pose);
            }
            else
            {
                delta = aa::compose(pose, inverse);
            }
        }

        place_head(delta, placement.pieces, placement.count, placement.reset);
    }

    enum class PhotoPhase : int32_t
    {
        Adjust = 0,
        Apply = 1,
        Restore = 2
    };

    struct PhotoJoint
    {
        int32_t bone, slot;
        Transform3D offset, base, applied;
        int32_t extra;
    };

    struct PhotoUpdate
    {
        uint64_t rig;
        PhotoJoint* joints;
        LocalSlot* locals;
        int32_t count;
        PhotoPhase phase;
    };

    static_assert(sizeof(PhotoJoint) == 156 && sizeof(PhotoUpdate) == 32);

    int32_t adjust_photo(const PhotoUpdate* update)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(update->rig));
        ERR_FAIL_NULL_V(rig, 0);
        auto changed = false;

        for (auto i = 0; i < update->count; ++i)
        {
            auto& joint = update->joints[i];
            const int bone = joint.bone;

            if (update->phase == PhotoPhase::Adjust)
            {
                const bool root = bone >= 0 && rig->get_bone_parent(bone) < 0;
                joint.extra = bone >= 0 && (root || joint.extra) && joint.offset != Transform3D();

                if (root || joint.slot < 0)
                    continue;

                auto& local = update->locals[joint.slot];

                if (local.active || bone >= 0)
                {
                    local.pose = aa::compose(local.active ? local.pose : rig->rest(bone), joint.offset);
                    local.active = 1;
                }

                continue;
            }

            if (!joint.extra)
                continue;

            if (update->phase == PhotoPhase::Restore)
            {
                // Physics may have replaced this joint after the photo pose was applied.
                if (rig->get_bone_pose(bone).is_equal_approx(joint.applied))
                    rig->set_bone_pose(bone, joint.base);
            }
            else
            {
                joint.base = rig->get_bone_pose(bone);
                rig->set_bone_pose(bone, aa::compose(joint.base, joint.offset));
                joint.applied = rig->get_bone_pose(bone);
                changed = true;
            }
        }

        return changed;
    }

    int submit(const Submission& request, const Mapping& mapping, Transform3D& authored)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(request.skeleton));
        ERR_FAIL_NULL_V(rig, 0);
        map_frames(mapping, authored);
        submit_body(*rig, request, mapping.frames);

        if (request.skirt_count)
            submit_indexed(request.skeleton, request.skirt, request.samples, request.skirt_count);

        auto extra = 0;
        if (request.photo_count)
        {
            const PhotoUpdate update {request.skeleton, request.photo, nullptr, request.photo_count, PhotoPhase::Apply};
            extra = adjust_photo(&update);
        }

        if (request.neck >= 0 && request.piece_count)
        {
            const auto& neck = extra && request.neck_bone >= 0 ? rig->get_bone_global_pose(request.neck_bone) : mapping.frames[request.neck].global;
            const auto delta = aa::compose(aa::compose(neck, request.neck_inverse), request.head_adjustment);
            rig->head_transform = delta;
            rig->head_frame = Engine::get_singleton()->get_process_frames();
            rig->head_is_offset = false;
            place_head(delta, request.pieces, request.piece_count, request.reset);
        }

        return extra;
    }

    int32_t encode_zstd(uint8_t* destination, int32_t capacity, const uint8_t* source, int32_t length)
    {
        constexpr auto cache_compression_level = 1;
        thread_local std::unique_ptr<ZSTD_CCtx, decltype(&ZSTD_freeCCtx)> context(ZSTD_createCCtx(), ZSTD_freeCCtx);
        if (!context)
            return 0;

        const size_t written = ZSTD_compressCCtx(context.get(), destination, capacity, source, length, cache_compression_level);
        return ZSTD_isError(written) ? 0 : static_cast<int32_t>(written);
    }

    int64_t decode_zstd(uint8_t* destination, int32_t capacity, const uint8_t* source, int32_t length)
    {
        return Compression::decompress(destination, capacity, source, length, Compression::MODE_ZSTD);
    }

    constexpr auto midpoint = 50;
    constexpr auto half_range = .02f;

    float proportion(int size, float low, float high)
    {
        if (size <= midpoint)
            return low + (1 - low) * (size * half_range);

        return 1 + (high - 1) * ((size - midpoint) * half_range);
    }

    void fit_head(Transform3D& neck, int size, int length, const Transform3D* rest)
    {
        const float width = proportion(size, .95f, 1.14f);
        const float height = width * proportion(length, .90f, 1.10f);
        neck.basis = neck.basis.scaled_local(Vector3(width, height, width));
        if (rest)
            neck = aa::compose(neck, rest->affine_inverse());
    }

    void fit_waist(int figure, int size, Vector3& scale)
    {
        constexpr float low[] = {.85f, .8f, .75f};
        constexpr float high[] = {1.2f, 1.18f, 1.1f};
        size = std::clamp(size, 0, 100);
        scale = Vector3(proportion(size, low[figure], high[figure]), 1, proportion(size, .75f, figure == 0 ? 1.1f : 1.f));
    }

    void fit_ribbons(int figure, int size, int height, Basis* rotations)
    {
        constexpr float small[] = {33, 33, 45};
        constexpr float large[] = {-33, -33, -20};
        constexpr float alternate_small[] = {25, 25, 22};
        constexpr float alternate_large[] = {-30, -25, -30};
        constexpr float lift[] = {-20, -10, -20};
        const float fraction = std::abs(size - midpoint) * half_range;
        const float raised = std::max(0, height - midpoint) * half_range;
        const float regular = (size > midpoint ? large : small)[figure] * fraction;
        const float alternate = (size > midpoint ? alternate_large : alternate_small)[figure] * fraction + lift[figure] * raised;
        rotations[0] = Basis(Vector3(1, 0, 0), Math::deg_to_rad(regular));
        rotations[1] = Basis(Vector3(1, 0, 0), Math::deg_to_rad(alternate));
    }

    struct ChestRange
    {
        Transform3D first, last;
        int present;
    };

    void fit_chest(ChestRange* ranges, int count, int size)
    {
        const int offset = size > midpoint ? midpoint : 0;
        const float weight = (std::min(size, 100) - offset) * half_range;
        for (auto i = 0; i < count; ++i)
        {
            if (ranges[i].present)
                ranges[i].first = ranges[i].first.interpolate_with(ranges[i].last, weight);
        }
    }

    struct SkinBind
    {
        Transform3D bind, modifier, open, closed;
        int joint, modified, has_open, has_closed;
    };

    static_assert(sizeof(SkinBind) == 208);

    void bind_skin(uint64_t id, SkinBind* bindings, int count, const int* frame_bone)
    {
        auto* skin = id ? ObjectDB::get_instance<Skin>(ObjectID(id)) : nullptr;
        auto next = 0;
        if (skin)
        {
            next = skin->get_bind_count();
            int end = next + (frame_bone != nullptr);
            for (auto i = 0; i < count; ++i)
                end += bindings[i].joint >= 0;
            if (end != next)
                skin->set_bind_count(end);
        }

        for (auto i = 0; i < count; ++i)
        {
            auto& bone = bindings[i];
            const auto bind = bone.modified ? aa::compose(bone.bind, bone.modifier) : bone.bind;
            if (bone.has_open)
                bone.open = aa::compose(bone.open, bind);
            if (bone.has_closed)
                bone.closed = aa::compose(bone.closed, bind);
            if (skin && bone.joint >= 0)
            {
                skin->set_bind_bone(next, bone.joint);
                skin->set_bind_pose(next, bind);
                ++next;
            }
        }

        if (skin && frame_bone)
        {
            skin->set_bind_bone(next, *frame_bone);
            skin->set_bind_pose(next, Transform3D());
        }
    }

    struct SliderTransform
    {
        Vector3 scale, rotation, translation;
    };

    enum class SliderOperation : int
    {
        add = 0,
        multiply = 1,
        divide = 2
    };

    struct SliderPreview
    {
        SliderTransform baseline, factors, delta;
        Basis offset;
        int frame;
    };

    struct SliderResult
    {
        Transform3D modifier;
        Vector3 translation;
    };

    static_assert(sizeof(SliderTransform) == 36 && sizeof(SliderPreview) == 148 && sizeof(SliderResult) == 60);

    Vector3 replace_zero(Vector3 axes, float fallback)
    {
        for (auto i = 0; i < 3; ++i)
        {
            if (axes[i] == 0)
                axes[i] = fallback;
        }

        return axes;
    }

    int adjust_slider(SliderTransform& target, const SliderTransform& change, SliderOperation operation)
    {
        switch (operation)
        {
            case SliderOperation::add:
                target.scale += change.scale;
                target.translation += change.translation;
                break;
            case SliderOperation::multiply:
                target.scale *= replace_zero(change.scale, 1);
                target.translation *= replace_zero(change.translation, 1);
                break;
            case SliderOperation::divide:
                target.scale /= replace_zero(change.scale, 1);
                target.translation /= replace_zero(change.translation, 1);
                break;
            default:
                return 0;
        }

        target.rotation += change.rotation;
        return 1;
    }

    void compose_slider(const SliderTransform& slider, int frame, Transform3D& transform)
    {
        constexpr auto minimum_frame_scale = .0001f;
        const auto scale = frame ? replace_zero(slider.scale, minimum_frame_scale) : slider.scale;
        transform = Transform3D(Basis::from_euler(slider.rotation).scaled_local(scale), slider.translation);
    }

    void preview_slider(const SliderPreview& input, SliderResult& result)
    {
        const auto translation = input.delta.translation * input.factors.translation;
        const SliderTransform slider {input.baseline.scale + input.delta.scale * input.factors.scale, input.baseline.rotation + input.delta.rotation, input.baseline.translation + translation};
        compose_slider(slider, input.frame, result.modifier);
        result.translation = input.frame ? Vector3() : input.offset.xform(translation);
    }

    struct RestBind
    {
        Transform3D pose;
        int joint;
    };

    static_assert(sizeof(RestBind) == 52);

    void bind_rest(uint64_t id, const RestBind* bindings, int count)
    {
        auto* skin = ObjectDB::get_instance<Skin>(ObjectID(id));
        if (!skin || !count)
            return;

        const int first = skin->get_bind_count();
        skin->set_bind_count(first + count);
        for (auto i = 0; i < count; ++i)
        {
            skin->set_bind_bone(first + i, bindings[i].joint);
            skin->set_bind_pose(first + i, bindings[i].pose);
        }
    }

    void inverse_frame(Transform3D& frame)
    {
        frame = frame.affine_inverse();
    }

    struct ModelFrame
    {
        Transform3D pose;
        int parent;
    };

    static_assert(sizeof(ModelFrame) == 52);

    void compose_hierarchy(ModelFrame* frames, int count)
    {
        for (auto index = 1; index < count; ++index)
        {
            auto& frame = frames[index];
            if (frame.parent >= 0)
                frame.pose = aa::compose(frames[frame.parent].pose, frame.pose);
        }
    }

    struct SliderChange
    {
        SliderTransform adjustment;
        int target;
        SliderOperation operation;
    };

    struct SliderTarget
    {
        SliderTransform combined;
        Transform3D pose;
    };

    static_assert(sizeof(SliderChange) == 44 && sizeof(SliderTarget) == 84);

    struct SliderLayout
    {
        int count, frame;
    };

    int slider_modifiers(const SliderChange* changes, int count, SliderTarget* targets, SliderLayout layout)
    {
        for (auto i = 0; i < count; ++i)
        {
            const auto& change = changes[i];
            if (static_cast<unsigned>(change.target) >= static_cast<unsigned>(layout.count) || !adjust_slider(targets[change.target].combined, change.adjustment, change.operation))
                return 0;
        }

        for (auto i = 0; i < layout.count; ++i)
            compose_slider(targets[i].combined, layout.frame, targets[i].pose);

        return 1;
    }

    struct Api
    {
        decltype(&bind_motion) bind = bind_motion;
        decltype(&sample) sample_tracks = sample;
        decltype(&update_view) view = update_view;
        decltype(&submit) submit_bones = submit;
        decltype(&submit_head) place_head_pieces = submit_head;
        decltype(&aa::joint_command) joint = aa::joint_command;
        const void* simulation = aa::simulation_api();
        decltype(&decode_zstd) decode = decode_zstd;
        decltype(&encode_zstd) encode = encode_zstd;
        const void* campus_hair = aa::campus_hair_api();
        const void* face = aa::face_api();
        const void* mmd = aa::mmd_api();
        const void* encounter = aa::encounter_api();
        const void* playback = aa::playback_api();
        const void* sequence = aa::sequence_api();
        decltype(&scatter) scatter_samples = scatter;
        decltype(&submit_indexed) indexed = submit_indexed;
        decltype(&move_head) head = move_head;
        decltype(&adjust_photo) photo = adjust_photo;
        decltype(&compose_frame) compose = compose_frame;
        decltype(&rotate_photo) rotate_joint = rotate_photo;
        decltype(&initial_pose) initial = initial_pose;
        decltype(&fit_head) head_fit = fit_head;
        decltype(&fit_waist) waist_fit = fit_waist;
        decltype(&fit_ribbons) ribbon_fit = fit_ribbons;
        decltype(&fit_chest) chest_fit = fit_chest;
        decltype(&bind_skin) skin = bind_skin;
        decltype(&inverse_frame) inverse = inverse_frame;
        decltype(&compose_hierarchy) hierarchy = compose_hierarchy;
        decltype(&bind_rest) rest = bind_rest;
        decltype(&adjust_slider) adjust = adjust_slider;
        decltype(&compose_slider) compose_srt = compose_slider;
        decltype(&preview_slider) preview_srt = preview_slider;
        decltype(&aa::read_opus) opus = aa::read_opus;
        decltype(&slider_modifiers) modifiers = slider_modifiers;
    };

    const Api api;
}

class AARemakeAnimation : public Object
{
        GDCLASS(AARemakeAnimation, Object);

    protected:
        static void _bind_methods()
        {
            ClassDB::bind_method(D_METHOD("get_api", "version"), &AARemakeAnimation::get_api);
        }

    public:
        void flush_garments()
        {
            aa::flush_garments();
        }

        int64_t get_api(int64_t version) const
        {
            constexpr int64_t api_version = 56;
            return version == api_version ? reinterpret_cast<int64_t>(&api) : 0;
        }
};

static AARemakeAnimation* runtime;

void initialize_aareborn_module(ModuleInitializationLevel level)
{
    if (level != MODULE_INITIALIZATION_LEVEL_SCENE)
        return;

    GDREGISTER_INTERNAL_CLASS(AACharacterRig);
    aa::register_prop_collision();
    aa::register_mosaic();
    GDREGISTER_INTERNAL_CLASS(AARemakeAnimation);
    aa::jobs = new aa::job_queue;
    runtime = memnew(AARemakeAnimation);
    RenderingServer::get_singleton()->connect(SNAME("frame_pre_draw"), callable_mp(runtime, &AARemakeAnimation::flush_garments));
    Engine::get_singleton()->add_singleton(Engine::Singleton("AARemakeAnimation", runtime));
}

void uninitialize_aareborn_module(ModuleInitializationLevel level)
{
    if (level != MODULE_INITIALIZATION_LEVEL_SCENE)
        return;

    Engine::get_singleton()->remove_singleton("AARemakeAnimation");
    memdelete(runtime);
    delete aa::jobs;
    aa::jobs = nullptr;
    aa::shutdown_simulation();
}
