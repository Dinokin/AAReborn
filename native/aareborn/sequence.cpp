#include "sequence.h"
#include "rig.h"
#include "transform_simd.h"
#include "physics/lanes.h"
#include "scene/3d/skeleton_3d.h"
#include <algorithm>

namespace
{
    struct Bind
    {
        int32_t bone;
        Transform3D inverse;
    };

    struct Surface
    {
        uint64_t skeleton;
        Transform3D transform;
        Transform3D* previous;
        const Bind* binds;
        Transform3D* bones;
        const Vector3* vertices;
        const int32_t* joints;
        const float* weights;
        const int32_t* indices;
        Vector3* posed;
        Vector3* triangles;
        int32_t bone_count, vertex_count, index_count, stride;
    };

    Vector3 skin(const Surface& surface, int vertex)
    {
        const Vector3& original = surface.vertices[vertex];
        if (!surface.stride)
            return original;

        Vector3 position;
        const int end = (vertex + 1) * surface.stride;

        for (int slot = vertex * surface.stride; slot < end; ++slot)
        {
            const float weight = surface.weights[slot];
            const int joint = surface.joints[slot];

            if (weight != 0 && unsigned(joint) < unsigned(surface.bone_count))
                position += surface.bones[joint].xform(original) * weight;
        }

        return position;
    }

    void transform_vertices(const Surface& surface, Vector3* output)
    {
        using namespace simd;
        int vertex = 0;

        for (; vertex <= surface.vertex_count - int(width); vertex += width)
        {
            column x, y, z;

            for (unsigned slot = 0; slot < width; ++slot)
            {
                const Vector3 point = skin(surface, vertex + slot);
                x.values[slot] = point.x;
                y.values[slot] = point.y;
                z.values[slot] = point.z;
            }

            column result[3];

            for (int row = 0; row < 3; ++row)
            {
                const Vector3& axis = surface.transform.basis[row];
                const lane xy = sum(product_of(x.read(), splat(axis.x)), product_of(y.read(), splat(axis.y)));
                result[row].write(sum(sum(xy, product_of(z.read(), splat(axis.z))), splat(surface.transform.origin[row])));
            }

            for (unsigned slot = 0; slot < width; ++slot)
                output[vertex + slot] = Vector3(result[0].values[slot], result[1].values[slot], result[2].values[slot]);
        }

        for (; vertex < surface.vertex_count; ++vertex)
            output[vertex] = surface.transform.xform(skin(surface, vertex));
    }

    int32_t deform(const Surface* surface)
    {
        bool changed = *surface->previous != surface->transform;
        *surface->previous = surface->transform;

        if (surface->bone_count)
        {
            auto* skeleton = ObjectDB::get_instance<Skeleton3D>(ObjectID(surface->skeleton));

            for (int i = 0; i < surface->bone_count; ++i)
            {
                const Bind& bind = surface->binds[i];
                const Transform3D pose = skeleton && bind.bone >= 0 ? aa::compose(skeleton->get_bone_global_pose(bind.bone), bind.inverse) : Transform3D();
                changed |= pose != surface->bones[i];
                surface->bones[i] = pose;
            }
        }

        if (!changed)
            return 0;

        transform_vertices(*surface, surface->index_count ? surface->posed : surface->triangles);

        for (int i = 0; i < surface->index_count; ++i)
            surface->triangles[i] = surface->posed[surface->indices[i]];

        return 1;
    }

    enum class Interpolation : int32_t { Linear = 0, Step = 1, Cubic = 2 };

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

    struct Pose
    {
        int32_t index;
        Transform3D local;
    };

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

    struct Face
    {
        const float* times;
        const Vector4* samples;
        const Curve* curves;
        Vector4* output;
        int32_t count;
        float seconds;
        int32_t gaze;
    };

    Quaternion rotation_of(const Vector4& key)
    {
        return Quaternion(key.x, key.y, key.z, key.w);
    }

    Vector3 vector_of(const Vector4& key)
    {
        return Vector3(key.x, key.y, key.z);
    }

    template<typename Request>
    Vector4 evaluate(const Request& clip, const Curve& curve, bool rotation)
    {
        const float* times = clip.times + curve.time;
        const bool cubic = curve.mode == Interpolation::Cubic;
        const int stride = cubic ? 3 : 1;
        const Vector4* keys = clip.samples + curve.sample + int(cubic);
        const int next = int(std::lower_bound(times, times + curve.count, clip.seconds) - times);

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

    void expressions(const Face* face)
    {
        for (int i = 0; i < face->count; ++i)
            face->output[i] = evaluate(*face, face->curves[i], i == face->gaze);
    }

    Transform3D sample_target(const Clip& clip, const Target& target)
    {
        Transform3D pose = target.rest;

        if (clip.restore)
            return pose;

        if (target.position.count)
            pose.origin += target.travel.xform(vector_of(evaluate(clip, target.position, false)) - target.origin);

        if (!target.rotation.count && !target.scale.count)
            return pose;

        Quaternion rotation = target.orientation;

        if (target.rotation.count)
        {
            const Quaternion delta = rotation_of(evaluate(clip, target.rotation, true)) * target.inverse;
            rotation = target.axes * delta * target.axes.inverse() * rotation;
        }

        const Vector3 size = target.scale.count ? vector_of(evaluate(clip, target.scale, false)) * target.scale_ratio : target.size;
        pose.basis = Basis(rotation).scaled_local(size);

        return pose;
    }

    void sample_clip(const Clip* clip)
    {
        if (clip->rig)
        {
            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(clip->rig));
            ERR_FAIL_NULL(rig);

            for (int i = 0; i < clip->count; ++i)
            {
                const Target& target = clip->targets[i];
                ERR_FAIL_INDEX(target.index, rig->get_bone_count());
                rig->set_bone_pose(target.index, sample_target(*clip, target));
            }

            return;
        }

        uint64_t previous = 0;
        Skeleton3D* skeleton = nullptr;

        for (int i = 0; i < clip->count; ++i)
        {
            const Target& target = clip->targets[i];
            const auto pose = sample_target(*clip, target);

            if (target.index < 0)
            {
                auto* node = ObjectDB::get_instance<Node3D>(ObjectID(target.spatial));
                ERR_FAIL_NULL(node);
                node->set_transform(pose);
                previous = 0;
                continue;
            }

            if (previous != target.spatial)
            {
                skeleton = ObjectDB::get_instance<Skeleton3D>(ObjectID(target.spatial));
                ERR_FAIL_NULL(skeleton);
                previous = target.spatial;
            }

            skeleton->set_bone_pose(target.index, pose);
        }
    }

    struct JointRange
    {
        int32_t index;
        Transform3D from, to;
    };

    struct Layer
    {
        const JointRange* ranges;
        const Transform3D* base;
        Pose* output;
        int32_t count;
        float weight, influence;
        int32_t add_from, add_to;
    };

    void blend(const Layer* layer)
    {
        for (int i = 0; i < layer->count; ++i)
        {
            const JointRange& joint = layer->ranges[i];
            const Transform3D& base = layer->base[joint.index];
            Transform3D target = layer->add_from ? aa::compose(base, joint.from) : joint.from;

            if (layer->weight > 0)
            {
                const Transform3D end = layer->add_to ? aa::compose(base, joint.to) : joint.to;
                target = target.interpolate_with(end, layer->weight);
            }

            layer->output[i] = { joint.index, layer->influence == 1 ? target : base.interpolate_with(target, layer->influence) };
        }
    }

    static_assert(sizeof(Surface) == 144 && sizeof(Bind) == 52);
    static_assert(sizeof(Target) == 232 && sizeof(Pose) == 52 && sizeof(Clip) == 48);
    static_assert(sizeof(Face) == 48 && sizeof(JointRange) == 100 && sizeof(Layer) == 48);

    struct VectorRange
    {
        Vector3 first, last;
        float weight;

        Vector3 sample() const
        {
            return first.lerp(last, weight);
        }
    };

    struct Placement
    {
        uint64_t node;
        VectorRange position, rotation, scale, shear;
        int32_t rotating;
    };

    static_assert(sizeof(Placement) == 128);

    void place(const Placement* placements, int32_t count)
    {
        constexpr float radians = float(Math::PI) / 180;

        for (int i = 0; i < count; ++i)
        {
            const auto& placement = placements[i];
            auto* node = ObjectDB::get_instance<Node3D>(ObjectID(placement.node));
            ERR_FAIL_NULL(node);
            const auto& turn = placement.rotation;
            const auto start = turn.first * radians;
            const auto rotation = placement.rotating ? Basis(Quaternion::from_euler(start).slerp(Quaternion::from_euler(turn.last * radians), turn.weight)) : Basis::from_euler(start);
            const auto scale = placement.scale.sample();
            const auto shear = placement.shear.sample();
            const Basis stretch(scale.x, shear.x, shear.y, 0, scale.y, shear.z, 0, 0, scale.z);
            node->set_transform(Transform3D(rotation * stretch, placement.position.sample()));
        }
    }

    void blend_face(const float* first, const float* last, float weight, float* result)
    {
        #if defined(__aarch64__) || defined(_M_ARM64)
        for (int i = 0; i < 8; i += 4)
        {
            const auto start = vld1q_f32(first + i);
            const auto difference = vsubq_f32(vld1q_f32(last + i), start);
            vst1q_f32(result + i, vaddq_f32(start, vmulq_n_f32(difference, weight)));
        }
        #else
        const auto start = _mm256_loadu_ps(first);
        const auto difference = _mm256_sub_ps(_mm256_loadu_ps(last), start);
        _mm256_storeu_ps(result, _mm256_add_ps(start, _mm256_mul_ps(difference, _mm256_set1_ps(weight))));
        #endif
    }

    struct SequenceApi
    {
        decltype(&deform) collision = deform;
        decltype(&sample_clip) motion = sample_clip;
        decltype(&blend) layer = blend;
        decltype(&expressions) face = expressions;
        decltype(&place) placements = place;
        decltype(&blend_face) features = blend_face;
    };
}

const void* aa::sequence_api()
{
    static const SequenceApi api;

    return &api;
}
