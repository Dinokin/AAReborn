#include "register_types.h"
#include "core/config/engine.h"
#include "core/io/compression.h"
#include "core/object/class_db.h"
#include "rig.h"
#include "scene/3d/node_3d.h"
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

    struct Submission
    {
        uint64_t skeleton;
        Frame* frames;
        Bone* bones;
        int32_t count;
    };

    static_assert(sizeof(Key) == 52 && sizeof(Track) == 44 && sizeof(Sampling) == 40);
    static_assert(sizeof(Frame) == 156 && sizeof(LocalSlot) == 52 && sizeof(Bone) == 16 && sizeof(Submission) == 32);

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

    Quaternion rotation(const Key& key) { return Quaternion(key.first.x, key.first.y, key.first.z, key.second.x).normalized(); }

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
            packet.weights.values[i] = from.frame == to.frame ? 0 : (frame - from.frame) / (float(to.frame) - from.frame);
            packet.first.set(i, Quaternion(from.first.x, from.first.y, from.first.z, from.second.x), from.third, from.fourth);
            packet.last.set(i, Quaternion(to.first.x, to.first.y, to.first.z, to.second.x), to.third, to.fourth);
        }

        packet.evaluate<true>(output);
    }

    void sample(const Sampling* request)
    {
        int index = 0;
        while (index < request->count)
        {
            int end = index;
            while (end < request->count && request->tracks[end].encoding == Encoding::Quaternion)
                ++end;

            for (; end - index >= int(simd::width); index += simd::width)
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
    }

    void scatter(const Transform3D* samples, const int32_t* slots, LocalSlot* output, int count)
    {
        for (int i = 0; i < count; ++i)
            output[slots[i]] = { samples[i], 1 };
    }

    bool matches(const Transform3D& previous, const Transform3D& current)
    {
        const float* a = &previous.basis[0].x;
        const float* b = &current.basis[0].x;
        #if defined(__aarch64__) || defined(_M_ARM64)
        const auto head = vceqq_f32(vld1q_f32(a), vld1q_f32(b));
        const auto middle = vceqq_f32(vld1q_f32(a + 4), vld1q_f32(b + 4));
        const auto tail = vceqq_f32(vld1q_f32(a + 8), vld1q_f32(b + 8));

        return vminvq_u32(vandq_u32(head, vandq_u32(middle, tail))) != 0;
        #else
        const auto head = _mm256_cmp_ps(_mm256_loadu_ps(a), _mm256_loadu_ps(b), _CMP_EQ_OQ);
        const auto tail = _mm_cmpeq_ps(_mm_loadu_ps(a + 8), _mm_loadu_ps(b + 8));

        return _mm256_movemask_ps(head) == 0xff && _mm_movemask_ps(tail) == 0xf;
        #endif
    }

    void map_frames(Frame* frames, int count, const LocalSlot* locals, int first)
    {
        for (auto i = 0; i < count; i++)
        {
            Frame& frame = frames[i];
            const auto& local = frame.slot >= 0 && locals[frame.slot].active ? locals[frame.slot].pose : frame.rest;
            frame.changed = first || !matches(frame.local, local);

            if (frame.changed)
                frame.local = local;
            else if (frame.parent >= 0)
                frame.changed = frames[frame.parent].changed;

            if (frame.changed)
                frame.global = frame.parent < 0 ? frame.local : aa::compose(frames[frame.parent].global, frame.local);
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

        for (int i = 0; i < count; ++i)
            rig->set_bone_pose(bindings[i].bone, samples[bindings[i].track]);
    }

    void submit(const Submission* request)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(request->skeleton));
        ERR_FAIL_NULL(rig);
        int previous = -1;
        Transform3D inverse;
        for (auto i = 0; i < request->count; i++)
        {
            const Bone& bone = request->bones[i];
            Transform3D pose = request->frames[bone.frame].global;

            if (bone.parent_frame >= 0)
            {
                if (previous != bone.parent_frame)
                {
                    previous = bone.parent_frame;
                    inverse = request->frames[previous].global.affine_inverse();
                }

                pose = aa::compose(inverse, pose);
            }
            else if (bone.parent_bone >= 0)
            {
                pose = aa::compose(rig->get_bone_global_pose(bone.parent_bone).affine_inverse(), pose);
            }

            rig->set_bone_pose(bone.index, pose);
        }
    }

    void attach(uint64_t skeleton, const Transform3D* delta, int reset)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(skeleton));
        ERR_FAIL_NULL(rig);
        for (auto bone = 0; bone < rig->get_bone_count(); ++bone)
        {
            if (rig->get_bone_parent(bone) < 0)
                rig->set_bone_pose(bone, *delta * rig->rest(bone));
            else if (reset)
                rig->set_bone_pose(bone, rig->rest(bone));
        }
    }

    struct HeadPiece
    {
        uint64_t instance;
        int32_t bone;
        Transform3D rest;
    };

    struct HeadBinding
    {
        uint64_t body;
        Transform3D inverse_neck;
        int32_t neck;
    };

    static_assert(sizeof(HeadPiece) == 64 && sizeof(HeadBinding) == 64);

    void move_head(const HeadBinding* binding, const HeadPiece* pieces, int count, int reset)
    {
        auto* body = ObjectDB::get_instance<AACharacterRig>(ObjectID(binding->body));
        ERR_FAIL_NULL(body);
        ERR_FAIL_INDEX(binding->neck, body->get_bone_count());
        const auto delta = aa::compose(body->get_bone_global_pose(binding->neck), binding->inverse_neck);
        uint64_t previous = 0;
        AACharacterRig* rig = nullptr;

        for (int i = 0; i < count; ++i)
        {
            const auto& piece = pieces[i];

            if (piece.bone < 0)
            {
                auto* node = ObjectDB::get_instance<Node3D>(ObjectID(piece.instance));
                ERR_FAIL_NULL(node);
                node->set_transform(aa::compose(delta, piece.rest));
                continue;
            }

            if (previous != piece.instance)
            {
                rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(piece.instance));
                ERR_FAIL_NULL(rig);
                previous = piece.instance;

                if (reset)
                    for (int bone = 0; bone < rig->get_bone_count(); ++bone)
                        rig->set_bone_pose(bone, rig->rest(bone));
            }

            ERR_FAIL_INDEX(piece.bone, rig->get_bone_count());
            rig->set_bone_pose(piece.bone, aa::compose(delta, piece.rest));
        }
    }

    enum class PhotoPhase : int32_t { Adjust = 0, Apply = 1, Restore = 2 };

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
        bool changed = false;

        for (int i = 0; i < update->count; ++i)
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

    int64_t decode_zstd(uint8_t* destination, int32_t capacity, const uint8_t* source, int32_t length) { return Compression::decompress(destination, capacity, source, length, Compression::MODE_ZSTD); }

    struct Api
    {
        decltype(&bind_motion) bind = bind_motion;
        decltype(&sample) sample_tracks = sample;
        decltype(&map_frames) map = map_frames;
        decltype(&submit) submit_bones = submit;
        decltype(&attach) attach_roots = attach;
        decltype(&aa::joint_command) joint = aa::joint_command;
        const void* simulation = aa::simulation_api();
        decltype(&decode_zstd) decode = decode_zstd;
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
    };

    const Api api;
}

class AARemakeAnimation : public Object
{
        GDCLASS(AARemakeAnimation, Object);

    protected:
        static void _bind_methods() { ClassDB::bind_method(D_METHOD("get_api", "version"), &AARemakeAnimation::get_api); }

    public:
        void flush_garments() { aa::flush_garments(); }

        int64_t get_api(int64_t version) const
        {
            constexpr int64_t api_version = 19;
            return version == api_version ? reinterpret_cast<int64_t>(&api) : 0;
        }
};

static AARemakeAnimation* runtime;

void initialize_aareborn_module(ModuleInitializationLevel level)
{
    if (level != MODULE_INITIALIZATION_LEVEL_SCENE)
        return;

    GDREGISTER_INTERNAL_CLASS(AACharacterRig);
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