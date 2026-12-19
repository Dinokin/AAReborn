#include "register_types.h"
#include "core/config/engine.h"
#include "core/io/compression.h"
#include "core/object/class_db.h"
#include "rig.h"
#include "pose_simd.h"
#include "campus_hair.h"
#include "face.h"
#include "mmd.h"
#include "encounter.h"
#include "playback.h"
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
    };

    struct Bone
    {
        int32_t index;
        int32_t frame;
        int32_t parent_frame;
        int32_t parent_bone;
        Transform3D pose;
    };

    struct Submission
    {
        uint64_t skeleton;
        Frame* frames;
        Bone* bones;
        int32_t count;
    };

    static_assert(sizeof(Key) == 52 && sizeof(Track) == 44 && sizeof(Sampling) == 40);
    static_assert(sizeof(Frame) == 104 && sizeof(Bone) == 64 && sizeof(Submission) == 32);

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

    void map_frames(Frame* frames, int count)
    {
        for (auto i = 0; i < count; i++)
        {
            Frame& frame = frames[i];
            if (frame.parent >= 0 && frames[frame.parent].changed)
                frame.changed = 1;

            if (frame.changed)
                frame.global = frame.parent < 0 ? frame.local : aa::compose(frames[frame.parent].global, frame.local);
        }
    }

    void submit(const Submission* request)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(request->skeleton));
        ERR_FAIL_NULL(rig);
        int previous = -1;
        Transform3D inverse;
        for (auto i = 0; i < request->count; i++)
        {
            Bone& bone = request->bones[i];
            if (bone.frame >= 0)
            {
                bone.pose = request->frames[bone.frame].global;
                if (bone.parent_frame >= 0)
                {
                    if (previous != bone.parent_frame)
                    {
                        previous = bone.parent_frame;
                        inverse = request->frames[previous].global.affine_inverse();
                    }
                    bone.pose = aa::compose(inverse, bone.pose);
                }
                else
                    if (bone.parent_bone >= 0) { bone.pose = rig->get_bone_global_pose(bone.parent_bone).affine_inverse() * bone.pose; }
            }

            rig->set_bone_pose(bone.index, bone.pose);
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
            constexpr int64_t api_version = 14;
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