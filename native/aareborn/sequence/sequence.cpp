#include "sequence.h"
#include "../rig/rig.h"
#include "../camera_focus.h"
#include "../simd/transform_simd.h"
#include "../simd/pose_simd.h"
#include "scene/3d/skeleton_3d.h"
#include <algorithm>
#include <limits>
#include "core/object/class_db.h"
#include <vector>
#include <utility>
#include "scene/3d/mesh_instance_3d.h"
#include "scene/resources/3d/skin.h"
#include "scene/resources/3d/concave_polygon_shape_3d.h"
#include "core/math/face3.h"
#include "scene/3d/camera_3d.h"
#include "scene/3d/physics/ray_cast_3d.h"

#include "prop_collision.inl"

namespace
{
    enum class Interpolation : int32_t
    {
        Linear = 0,
        Step = 1,
        Cubic = 2
    };

    struct Curve
    {
        int32_t time, sample, count;
        Interpolation mode;
    };

    struct Target
    {
        uint64_t spatial;
        Transform3D rest;
        Basis travel;
        Vector3 origin;
        Quaternion orientation, inverse, axes;
        Vector3 size, scale_ratio;
        Curve position, rotation, scale;
        int32_t index;
    };

    enum class BindResult : int
    {
        success,
        invalid_height,
        incompatible
    };

    struct Source
    {
        Transform3D rest;
        int start, count, human, parent;
        BindResult result;
    };

    struct Ancestors
    {
        const Transform3D* poses;
        int target_count;
    };

    static_assert(sizeof(Source) == 68 && sizeof(Ancestors) == 16);

    BindResult bind_target(Target& target, Source& source, AACharacterRig* rig, const Transform3D* parents)
    {
        if (rig)
        {
            target.rest = rig->rest(target.index);
            source.parent = rig->get_bone_parent(target.index);
        }

        const auto orientation = source.rest.basis.get_rotation_quaternion();
        const auto scale = source.rest.basis.get_scale();
        target.origin = source.rest.origin;
        target.orientation = target.rest.basis.get_rotation_quaternion();
        target.inverse = orientation.inverse();
        target.size = target.rest.basis.get_scale();
        target.scale_ratio = target.size / scale;
        target.travel = Basis();
        target.axes = Quaternion();
        if (!source.human)
        {
            if (std::abs(target.orientation.dot(orientation)) < .999f || (!rig && (target.rest.origin.distance_to(source.rest.origin) > .001f || target.size.distance_to(scale) > .001f)))
                return BindResult::incompatible;

            return BindResult::success;
        }

        Transform3D parent;
        for (auto i = 0; i < source.count; ++i)
            parent = aa::compose(parents[source.start + i], parent);

        const auto rest = source.parent < 0 ? Basis() : rig->get_bone_global_rest(source.parent).basis;
        target.axes = rest.get_rotation_quaternion().inverse() * parent.basis.get_rotation_quaternion();
        if (target.position.count)
        {
            const float height = parent.xform(source.rest.origin).y;
            if (height <= 0)
                return BindResult::invalid_height;

            const float ratio = std::abs(rig->get_bone_global_rest(target.index).origin.y) / height;
            target.travel = rest.inverse() * parent.basis.scaled(Vector3(ratio, ratio, ratio));
        }

        return BindResult::success;
    }

    void bind_targets(uint64_t id, Target* targets, Source* sources, const Ancestors& ancestors)
    {
        auto* rig = id ? ObjectDB::get_instance<AACharacterRig>(ObjectID(id)) : nullptr;
        for (auto i = 0; i < ancestors.target_count; ++i)
        {
            auto& source = sources[i];
            if ((id || source.human) && (!rig || static_cast<unsigned>(targets[i].index) >= static_cast<unsigned>(rig->get_bone_count())))
                source.result = BindResult::incompatible;
            else
                source.result = bind_target(targets[i], source, rig, ancestors.poses);
        }
    }

    struct Clip
    {
        const float* times;
        const Vector4* samples;
        const Target* targets;
        uint64_t rig;
        int32_t count;
        float seconds;
        int32_t restore;
    };

    enum class AvatarPreset : int32_t
    {
        aa,
        ih,
        ou,
        ee,
        oh,
        blink,
        blink_left,
        blink_right,
        happy,
        angry,
        sad,
        relaxed,
        surprised,
        neutral
    };

    enum AvatarChannel : int32_t
    {
        lips = 1,
        expression = 2,
        gaze = 4
    };

    struct AvatarCurve
    {
        Curve range;
        AvatarPreset preset;
    };

    struct AvatarPose
    {
        Vector2 gaze;
        float left, right, openness;
        int32_t mouth, brow;
    };

    struct Face
    {
        const float* times;
        const Vector4* samples;
        const AvatarCurve* curves;
        int32_t count;
        float seconds;
        int32_t channels;
        Curve look;
        Vector2 limit;
    };

    Quaternion rotation_of(const Vector4& key)
    {
        return Quaternion(key.x, key.y, key.z, key.w);
    }

    Vector3 vector_of(const Vector4& key)
    {
        return Vector3(key.x, key.y, key.z);
    }

    struct SampleCursor
    {
        int next = 0;

        int locate(const float* times, int count, float seconds)
        {
            // Adjacent channels often use the same key grid, even at different offsets.
            if (next > count || (next > 0 && !(times[next - 1] < seconds)) || (next < count && times[next] < seconds))
                next = static_cast<int>(std::lower_bound(times, times + count, seconds) - times);

            return next;
        }
    };

    template <typename Request>
    Vector4 evaluate(const Request& clip, const Curve& curve, bool rotation, SampleCursor& cursor)
    {
        const float* times = clip.times + curve.time;
        const bool cubic = curve.mode == Interpolation::Cubic;
        const int stride = cubic ? 3 : 1;
        const Vector4* keys = clip.samples + curve.sample + static_cast<int>(cubic);
        const int next = cursor.locate(times, curve.count, clip.seconds);

        if (next == 0 || (next < curve.count && times[next] == clip.seconds))
            return keys[next * stride];

        const Vector4* left = keys + (next - 1) * stride;

        if (next == curve.count || curve.mode == Interpolation::Step)
            return *left;

        const float interval = times[next] - times[next - 1];
        const float t = (clip.seconds - times[next - 1]) / interval;

        if (cubic)
        {
            const float square = t * t;
            const float cube = square * t;
            const Vector4 point = left[0] * (2 * cube - 3 * square + 1) + left[3] * (3 * square - 2 * cube) + (left[1] * (cube - 2 * square + t) + left[2] * (cube - square)) * interval;

            return rotation ? point.normalized() : point;
        }

        if (!rotation)
            return left[0].lerp(left[1], t);

        const Quaternion result = rotation_of(left[0]).slerp(rotation_of(left[1]), t);

        return Vector4(result.x, result.y, result.z, result.w);
    }

    void expressions(const Face& face, AvatarPose& pose)
    {
        constexpr int mouths[] = {5, 14, 10, 1, 9};
        constexpr int brows[] = {5, 3, 6, 5, 2, 0};
        constexpr float maximum_opening = 9;
        float blink = 0, left = 0, right = 0, vowel = 0, emotion = 0;
        auto has_lips = false;
        SampleCursor cursor;

        for (auto i = 0; i < face.count; ++i)
        {
            const auto& curve = face.curves[i];
            const auto preset = curve.preset;
            const bool lip = preset <= AvatarPreset::oh;
            if (!(face.channels & (lip ? lips : expression)))
                continue;

            float weight = std::clamp(evaluate(face, curve.range, false, cursor).x, 0.f, 1.f);
            if (lip)
            {
                has_lips = true;
                if (weight > vowel)
                {
                    vowel = weight;
                    pose.mouth = mouths[static_cast<int>(preset)];
                }
            }
            else if (preset >= AvatarPreset::happy)
            {
                if (weight > emotion)
                {
                    emotion = weight;
                    pose.brow = brows[static_cast<int>(preset) - static_cast<int>(AvatarPreset::happy)];
                }
            }
            else
            {
                switch (preset)
                {
                    case AvatarPreset::blink:
                        blink = weight;
                        break;
                    case AvatarPreset::blink_left:
                        left = weight;
                        break;
                    case AvatarPreset::blink_right:
                        right = weight;
                        break;
                    default: ERR_FAIL();
                }
            }
        }

        if (has_lips)
            pose.openness = maximum_opening * vowel;

        pose.left *= 1 - std::max(blink, left);
        pose.right *= 1 - std::max(blink, right);
        if ((face.channels & gaze) && face.look.count)
        {
            Vector3 angles = Basis(rotation_of(evaluate(face, face.look, true, cursor))).get_euler();
            pose.gaze = Vector2(Math::rad_to_deg(angles.y), -Math::rad_to_deg(angles.x)).clamp(-face.limit, face.limit);
        }
    }

    Transform3D sample_target(const Clip& clip, const Target& target, SampleCursor& cursor)
    {
        Transform3D pose = target.rest;

        if (clip.restore)
            return pose;

        if (target.position.count)
            pose.origin += target.travel.xform(vector_of(evaluate(clip, target.position, false, cursor)) - target.origin);

        if (!target.rotation.count && !target.scale.count)
            return pose;

        Quaternion rotation = target.orientation;

        if (target.rotation.count)
        {
            const Quaternion delta = rotation_of(evaluate(clip, target.rotation, true, cursor)) * target.inverse;
            rotation = target.axes * delta * target.axes.inverse() * rotation;
        }

        const Vector3 size = target.scale.count ? vector_of(evaluate(clip, target.scale, false, cursor)) * target.scale_ratio : target.size;
        pose.basis = Basis(rotation).scaled_local(size);

        return pose;
    }

    struct ObjectJoint
    {
        uint64_t spatial;
        int index;
    };

    struct ObjectCursor
    {
        uint64_t previous = 0;
        Node3D* node = nullptr;
        Skeleton3D* skeleton = nullptr;

        bool resolve(uint64_t spatial, int index)
        {
            if (spatial != previous)
            {
                node = ObjectDB::get_instance<Node3D>(ObjectID(spatial));
                skeleton = Object::cast_to<Skeleton3D>(node);
                previous = spatial;
            }

            return index < 0 ? node != nullptr : skeleton && index < skeleton->get_bone_count();
        }

        Transform3D read(int index) const
        {
            return index < 0 ? node->get_transform() : skeleton->get_bone_pose(index);
        }

        void write(int index, const Transform3D& pose) const
        {
            if (index >= 0)
                skeleton->set_bone_pose(index, pose);
            else if (node->get_transform() != pose)
                node->set_transform(pose);
        }
    };

    struct PropJoint
    {
        int frame, bone;
        Transform3D pose;
    };

    static_assert(sizeof(PropJoint) == 56);

    int capture_joints(const ObjectJoint& start, int frame, PropJoint* joints, int count)
    {
        auto* skeleton = ObjectDB::get_instance<Skeleton3D>(ObjectID(start.spatial));
        if (!skeleton)
            return 0;

        const int end = std::min(skeleton->get_bone_count(), start.index + count);
        auto written = 0;
        for (int bone = start.index; bone < end; ++bone)
        {
            const auto& pose = skeleton->get_bone_pose(bone);
            if (!pose.is_equal_approx(skeleton->get_bone_rest(bone)))
                joints[written++] = {frame, bone, pose};
        }

        return written;
    }

    void restore_joints(uint64_t spatial, const PropJoint* joints, int count)
    {
        auto* skeleton = ObjectDB::get_instance<Skeleton3D>(ObjectID(spatial));
        if (!skeleton)
            return;

        const auto bones = static_cast<unsigned>(skeleton->get_bone_count());
        for (auto index = 0; index < count; ++index)
        {
            const auto& joint = joints[index];
            if (static_cast<unsigned>(joint.bone) < bones)
                skeleton->set_bone_pose(joint.bone, joint.pose);
        }
    }

    void sample_clip(const Clip* clip)
    {
        SampleCursor cursor;
        if (clip->rig)
        {
            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(clip->rig));
            ERR_FAIL_NULL(rig);

            for (auto i = 0; i < clip->count; ++i)
            {
                const Target& target = clip->targets[i];
                ERR_FAIL_INDEX(target.index, rig->get_bone_count());
                rig->set_bone_pose(target.index, sample_target(*clip, target, cursor));
            }

            return;
        }

        ObjectCursor objects;
        for (auto i = 0; i < clip->count; ++i)
        {
            const Target& target = clip->targets[i];
            ERR_FAIL_COND(!objects.resolve(target.spatial, target.index));
            objects.write(target.index, sample_target(*clip, target, cursor));
        }
    }

    struct Endpoint
    {
        uint64_t rig;
        const ObjectJoint* joints;
        aa::pose_components* previous;
        int count;
    };

    static_assert(sizeof(Target) == 232 && sizeof(Clip) == 48);
    static_assert(sizeof(Face) == 64 && sizeof(AvatarPose) == 28 && sizeof(AvatarCurve) == 20);
    static_assert(sizeof(Endpoint) == 32 && sizeof(ObjectJoint) == 16 && sizeof(aa::pose_components) == 40);

    aa::pose_components crossfade(const aa::pose_components& from, const aa::pose_components& to, float weight)
    {
        if (weight == 0)
            return from;

        const auto rotation = simd::interpolate_rotation(from.rotation, to.rotation, weight).normalized();

        return {rotation, from.scale.lerp(to.scale, weight), from.origin.lerp(to.origin, weight)};
    }

    template <bool capture>
    void transition(const Endpoint& endpoint, float weight)
    {
        if (endpoint.rig)
        {
            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(endpoint.rig));
            ERR_FAIL_COND(!rig || rig->get_bone_count() != endpoint.count);
            for (auto i = 0; i < endpoint.count; ++i)
            {
                const auto& local = rig->poses[i];
                const aa::pose_components incoming {local.rotation, local.scale, local.local.origin};
                auto& outgoing = endpoint.previous[i];
                if constexpr (capture)
                    outgoing = incoming;
                else if (!(outgoing == incoming))
                    rig->set_components(i, crossfade(outgoing, incoming, weight));
            }

            return;
        }

        ObjectCursor objects;
        for (auto i = 0; i < endpoint.count; ++i)
        {
            const ObjectJoint& joint = endpoint.joints[i];
            ERR_FAIL_COND(!objects.resolve(joint.spatial, joint.index));
            aa::pose_components incoming;
            incoming.assign(objects.read(joint.index));
            auto& outgoing = endpoint.previous[i];
            if constexpr (capture)
            {
                outgoing = incoming;
            }
            else if (!(outgoing == incoming))
            {
                const auto pose = crossfade(outgoing, incoming, weight);
                Transform3D result;
                result.basis.set_quaternion_scale(pose.rotation, pose.scale);
                result.origin = pose.origin;
                objects.write(joint.index, result);
            }
        }
    }

    #include "camera_clearance.inl"

    constexpr auto time_tolerance = 1e-9;
    constexpr double frame_rate = 30;

    struct Timing
    {
        double start, length, in, out, speed;
        int repeat;

        double sample(double seconds) const
        {
            const double elapsed = std::clamp(seconds - start, 0., length) * speed;
            const double span = out - in;
            if (!repeat)
                return in + std::min(elapsed, span);

            const double tolerance = std::min(time_tolerance, span * 1e-6);
            const double offset = std::fmod(elapsed, span);
            if (offset > tolerance && span - offset > tolerance)
                return in + offset;

            return elapsed > tolerance && length * speed - elapsed <= tolerance ? out : in;
        }
    };

    static_assert(sizeof(Timing) == 48);

    float source_frame(const Timing& clip, double seconds)
    {
        return seconds + time_tolerance < clip.start ? -1.f : static_cast<float>(clip.sample(seconds) * frame_rate);
    }

    double source_time(const Timing& clip, double seconds)
    {
        return clip.sample(seconds);
    }

    struct SequenceApi
    {
        decltype(&bind_prop) collision = bind_prop;
        decltype(&update_props) update = update_props;
        decltype(&sample_clip) motion = sample_clip;
        decltype(&expressions) face = expressions;
        decltype(&transition<true>) capture = transition<true>;
        decltype(&transition<false>) blend = transition<false>;
        decltype(&clear_camera) clear = clear_camera;
        decltype(&source_frame) source = source_frame;
        decltype(&source_time) time = source_time;
        decltype(&bind_targets) bind = bind_targets;
        decltype(&capture_joints) capture_prop = capture_joints;
        decltype(&restore_joints) restore_prop = restore_joints;
    };
}

const void* aa::sequence_api()
{
    static constexpr SequenceApi api;

    return &api;
}
