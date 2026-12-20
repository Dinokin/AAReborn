#include "sequence.h"
#include "rig.h"
#include "transform_simd.h"
#include "pose_simd.h"
#include "scene/3d/skeleton_3d.h"
#include <algorithm>
#include <limits>
#include "core/object/class_db.h"
#include <vector>
#include "core/config/engine.h"
#include "scene/audio/audio_stream_player.h"
#include "servers/audio/audio_server.h"
#include "scene/3d/mesh_instance_3d.h"
#include "scene/resources/3d/skin.h"
#include "scene/resources/3d/concave_polygon_shape_3d.h"
#include "core/math/face3.h"
#include "scene/3d/camera_3d.h"
#include "scene/resources/camera_attributes.h"
#include "scene/resources/environment.h"
#include "scene/resources/sky.h"
#include "scene/resources/material.h"
#include "servers/rendering/rendering_server.h"
#include "core/io/image.h"
#include "scene/3d/light_3d.h"
#include "scene/3d/physics/ray_cast_3d.h"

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

    int32_t deform(Surface* surface, bool initialize, Vector<Vector3>& triangles, int offset)
    {
        bool changed = initialize || *surface->previous != surface->transform;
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

        surface->triangles = triangles.ptrw() + offset;
        transform_vertices(*surface, surface->index_count ? surface->posed : surface->triangles);

        for (int i = 0; i < surface->index_count; ++i)
            surface->triangles[i] = surface->posed[surface->indices[i]];

        return 1;
    }

    struct PropSurface
    {
        ObjectID instance, skeleton;
        Transform3D previous;
        Vector<Vector3> vertices;
        Vector<int> indices, joints;
        Vector<float> weights;
        std::vector<Bind> binds;
        std::vector<Transform3D> bones;
        std::vector<Vector3> posed;
        int stride = 0;
        int offset = 0;
        bool initialized = false;

        bool bind(MeshInstance3D& node, const Array& arrays, Skeleton3D* rig, int start)
        {
            instance = node.get_instance_id();
            offset = start;
            vertices = arrays[Mesh::ARRAY_VERTEX];
            indices = arrays[Mesh::ARRAY_INDEX];
            if (count() % 3)
                return false;

            for (int index : indices)
                if (unsigned(index) >= unsigned(vertices.size()))
                    return false;

            if (!indices.is_empty())
                posed.resize(vertices.size());

            const auto reference = node.get_skin_reference();
            if (!rig || reference.is_null() || arrays[Mesh::ARRAY_BONES].get_type() == Variant::NIL)
                return true;

            const auto skin = reference->get_skin();
            if (skin.is_null())
                return true;

            joints = arrays[Mesh::ARRAY_BONES];
            weights = arrays[Mesh::ARRAY_WEIGHTS];
            if (joints.size() != weights.size() || vertices.is_empty() || weights.size() % vertices.size())
                return false;

            stride = weights.size() / vertices.size();
            skeleton = rig->get_instance_id();
            binds.resize(skin->get_bind_count());
            bones.resize(binds.size());
            for (int i = 0; i < skin->get_bind_count(); ++i)
            {
                const auto name = skin->get_bind_name(i);
                binds[i] = { name == StringName() ? skin->get_bind_bone(i) : rig->find_bone(name), skin->get_bind_pose(i) };
            }

            return true;
        }

        int count() const
        {
            return indices.is_empty() ? vertices.size() : indices.size();
        }

        bool write(const Transform3D& local, Vector<Vector3>& triangles)
        {
            auto* mesh = ObjectDB::get_instance<MeshInstance3D>(instance);
            if (!mesh || !count())
                return false;

            Surface surface{ uint64_t(skeleton), aa::compose(local, mesh->get_global_transform()), &previous, binds.data(), bones.data(),
                vertices.ptr(), joints.ptr(), weights.ptr(), indices.ptr(), posed.data(), nullptr,
                int(binds.size()), int(vertices.size()), int(indices.size()), stride };
            const bool changed = deform(&surface, !initialized, triangles, offset);
            initialized = true;

            return changed;
        }
    };
}

class AAPropCollision : public RefCounted
{
    GDCLASS(AAPropCollision, RefCounted);

protected:
    static void _bind_methods() {}

public:
    ObjectID pivot, shape;
    Transform3D mesh_space;
    std::vector<PropSurface> surfaces;
    Vector<Vector3> triangles;
    int count = 0;

    bool collect(Node3D& node, const Transform3D& inverse, bool moving)
    {
        if (!node.is_visible())
            return true;

        auto* instance = Object::cast_to<MeshInstance3D>(&node);
        if (instance && instance->get_mesh().is_valid())
        {
            auto mesh = instance->get_mesh();
            if (moving)
            {
                auto* rig = Object::cast_to<Skeleton3D>(instance->get_node_or_null(instance->get_skeleton_path()));
                for (int i = 0; i < mesh->get_surface_count(); ++i)
                {
                    if (Object::cast_to<ArrayMesh>(mesh.ptr()) && mesh->surface_get_primitive_type(i) != Mesh::PRIMITIVE_TRIANGLES)
                        continue;

                    auto& surface = surfaces.emplace_back();
                    if (!surface.bind(*instance, mesh->surface_get_arrays(i), rig, count) || surface.count() > INT32_MAX - count)
                        return false;

                    count += surface.count();
                }
            }
            else
            {
                const auto reference = instance->get_skin_reference();
                if (reference.is_valid() && reference->get_skeleton().is_valid())
                {
                    auto baked = instance->bake_mesh_from_current_skeleton_pose();
                    if (baked.is_valid() && baked->get_surface_count() > 0)
                        mesh = baked;
                }

                const auto faces = mesh->get_faces();
                if (faces.size() > (INT32_MAX - count) / 3)
                    return false;

                const auto relative = aa::compose(inverse, node.get_global_transform());
                triangles.resize(count + faces.size() * 3);
                auto* output = triangles.ptrw();
                for (const auto& face : faces)
                    for (const auto& vertex : face.vertex)
                        output[count++] = relative.xform(vertex);
            }
        }

        for (int i = 0; i < node.get_child_count(); ++i)
        {
            auto* child = Object::cast_to<Node3D>(node.get_child(i));
            if (child && !collect(*child, inverse, moving))
                return false;
        }

        return true;
    }

    void update()
    {
        auto* root = ObjectDB::get_instance<Node3D>(pivot);
        auto* collision = ObjectDB::get_instance<ConcavePolygonShape3D>(shape);
        if (!root || !collision)
            return;

        const auto local = aa::compose(mesh_space, root->get_global_transform().affine_inverse());
        bool changed = false;
        for (auto& surface : surfaces)
            changed |= surface.write(local, triangles);

        if (changed)
            collision->set_faces(triangles);
    }
};

void aa::register_prop_collision()
{
    GDREGISTER_INTERNAL_CLASS(AAPropCollision);
}

namespace
{
    struct Prop
    {
        uint64_t pivot, visual, shape;
        int moving;
        Transform3D placement;
        uint64_t binding;
    };

    static_assert(sizeof(Prop) == 88);

    int bind_prop(Prop& request)
    {
        auto* pivot = ObjectDB::get_instance<Node3D>(ObjectID(request.pivot));
        auto* visual = ObjectDB::get_instance<Node3D>(ObjectID(request.visual));
        auto* shape = ObjectDB::get_instance<ConcavePolygonShape3D>(ObjectID(request.shape));
        if (!pivot || !visual || !shape)
            return -1;

        const auto world = pivot->get_global_transform();
        request.placement = world.orthonormalized();
        auto& axes = request.placement.basis;
        if (axes.determinant() < 0)
            axes.set_column(0, -axes.get_column(0));

        Ref<AAPropCollision> prop;
        prop.instantiate();
        const auto inverse = request.placement.affine_inverse();
        if (!prop->collect(*visual, inverse, request.moving != 0))
            return -1;

        if (!prop->count)
            return 0;

        if (request.moving)
        {
            prop->shape = shape->get_instance_id();
            prop->pivot = pivot->get_instance_id();
            prop->mesh_space = aa::compose(inverse, world);
            prop->triangles.resize(prop->count);
            prop->update();
            shape->set_meta(SNAME("_aa_prop"), prop);
            request.binding = prop->get_instance_id();
        }
        else
        {
            shape->set_faces(prop->triangles);
        }

        return 1;
    }

    void update_prop(uint64_t binding)
    {
        if (auto* prop = ObjectDB::get_instance<AAPropCollision>(ObjectID(binding)))
            prop->update();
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

    struct Source
    {
        uint64_t rig;
        Transform3D rest;
        const Transform3D* parents;
        int count, human;
    };

    static_assert(sizeof(Source) == 72);

    enum class BindResult : int { success, invalid_height, incompatible };

    BindResult bind_target(Target& target, const Source& source)
    {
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
            if (std::abs(target.orientation.dot(orientation)) < .999f || (!source.rig && (target.rest.origin.distance_to(source.rest.origin) > .001f || target.size.distance_to(scale) > .001f)))
                return BindResult::incompatible;

            return BindResult::success;
        }

        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(source.rig));
        if (!rig || unsigned(target.index) >= unsigned(rig->get_bone_count()))
            return BindResult::incompatible;

        Transform3D parent;
        for (int i = 0; i < source.count; ++i)
            parent = aa::compose(source.parents[i], parent);

        const int index = rig->get_bone_parent(target.index);
        const auto rest = index < 0 ? Basis() : rig->get_bone_global_rest(index).basis;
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

    enum class AvatarPreset : int32_t
    {
        aa, ih, ou, ee, oh, blink, blink_left, blink_right, happy, angry, sad, relaxed, surprised, neutral
    };

    enum AvatarChannel : int32_t { lips = 1, expression = 2, gaze = 4 };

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
                next = int(std::lower_bound(times, times + count, seconds) - times);

            return next;
        }
    };

    template<typename Request>
    Vector4 evaluate(const Request& clip, const Curve& curve, bool rotation, SampleCursor& cursor)
    {
        const float* times = clip.times + curve.time;
        const bool cubic = curve.mode == Interpolation::Cubic;
        const int stride = cubic ? 3 : 1;
        const Vector4* keys = clip.samples + curve.sample + int(cubic);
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
        constexpr int mouths[] = { 5, 14, 10, 1, 9 };
        constexpr int brows[] = { 5, 3, 6, 5, 2, 0 };
        constexpr float maximum_opening = 9;
        float blink = 0, left = 0, right = 0, vowel = 0, emotion = 0;
        bool has_lips = false;
        SampleCursor cursor;

        for (int i = 0; i < face.count; ++i)
        {
            const auto& curve = face.curves[i];
            const auto preset = curve.preset;
            const bool lip = preset <= AvatarPreset::oh;
            if (!(face.channels & (lip ? AvatarChannel::lips : AvatarChannel::expression)))
                continue;

            float weight = std::clamp(evaluate(face, curve.range, false, cursor).x, 0.f, 1.f);
            if (lip)
            {
                has_lips = true;
                if (weight > vowel)
                {
                    vowel = weight;
                    pose.mouth = mouths[int(preset)];
                }
            }
            else if (preset >= AvatarPreset::happy)
            {
                if (weight > emotion)
                {
                    emotion = weight;
                    pose.brow = brows[int(preset) - int(AvatarPreset::happy)];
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
                    default:
                        ERR_FAIL();
                }
            }
        }

        if (has_lips)
            pose.openness = maximum_opening * vowel;

        pose.left *= 1 - std::max(blink, left);
        pose.right *= 1 - std::max(blink, right);
        if ((face.channels & AvatarChannel::gaze) && face.look.count)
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

    void sample_clip(const Clip* clip)
    {
        SampleCursor cursor;
        if (clip->rig)
        {
            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(clip->rig));
            ERR_FAIL_NULL(rig);

            for (int i = 0; i < clip->count; ++i)
            {
                const Target& target = clip->targets[i];
                ERR_FAIL_INDEX(target.index, rig->get_bone_count());
                rig->set_bone_pose(target.index, sample_target(*clip, target, cursor));
            }

            return;
        }

        uint64_t previous = 0;
        Skeleton3D* skeleton = nullptr;

        for (int i = 0; i < clip->count; ++i)
        {
            const Target& target = clip->targets[i];
            const auto pose = sample_target(*clip, target, cursor);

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
        int i = 0;
        constexpr int width = simd::width;
        if (layer->weight > 0 || layer->influence != 1)
        {
            for (; i + width <= layer->count; i += width)
            {
                Transform3D targets[width], ends[width], bases[width];
                for (int slot = 0; slot < width; ++slot)
                {
                    const JointRange& joint = layer->ranges[i + slot];
                    const Transform3D& base = layer->base[joint.index];
                    targets[slot] = layer->add_from ? aa::compose(base, joint.from) : joint.from;

                    if (layer->weight > 0)
                        ends[slot] = layer->add_to ? aa::compose(base, joint.to) : joint.to;

                    if (layer->influence != 1)
                        bases[slot] = base;
                }

                if (layer->weight > 0)
                    simd::pose_packet::crossfade(targets, ends, layer->weight);

                if (layer->influence != 1)
                    simd::pose_packet::crossfade(bases, targets, layer->influence);

                const auto* poses = layer->influence == 1 ? targets : bases;
                for (int slot = 0; slot < width; ++slot)
                    layer->output[i + slot] = { layer->ranges[i + slot].index, poses[slot] };
            }
        }

        for (; i < layer->count; ++i)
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
    static_assert(sizeof(Face) == 64 && sizeof(AvatarPose) == 28 && sizeof(AvatarCurve) == 20 && sizeof(JointRange) == 100 && sizeof(Layer) == 48);

    struct LayerTarget
    {
        uint64_t rig;
        Transform3D* full_pose;
        int count, is_pose, full_pose_active;
    };

    int apply_layer(const LayerTarget& target, Layer& layer)
    {
        if (layer.influence == 0)
            return target.full_pose_active;

        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(target.rig));
        if (!rig || rig->get_bone_count() != target.count)
            return -1;

        if (!target.is_pose && target.full_pose_active)
            layer.base = target.full_pose;

        blend(&layer);
        for (int i = 0; i < layer.count; ++i)
            rig->set_bone_pose(layer.output[i].index, layer.output[i].local);

        if (!target.is_pose)
            return target.full_pose_active;

        for (int i = 0; i < target.count; ++i)
            target.full_pose[i] = rig->get_bone_pose(i);

        return 1;
    }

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

    enum class FaceChannel : uint8_t
    {
        eyes = 15, lips = 16, gaze = 17, blush = 30, lines = 31, tears = 32, shimmer = 33,
        eye_expression = 34, left_eye = 35, right_eye = 36, yaw = 37, pitch = 38, brow = 39, mouth_expression = 40
    };

    struct FaceValue
    {
        float features[8];
        int eyes, mouth, brow, tear_mode;
        float tongue_sample;
        int has_tongue_sample;
    };

    struct FaceOverride
    {
        FaceChannel channel;
        FaceValue first;
        float last[8], weight;
    };

    struct FaceInput
    {
        bool manual, lips, eyes, brows, gaze;
    };

    struct FaceState
    {
        FaceValue pose;
        bool left, right, mouth, brows, gaze, blush, lines, tears;
        int active, publish;
    };

    static_assert(sizeof(FaceInput) == 5 && sizeof(FaceOverride) == 96 && sizeof(FaceState) == 72);

    void resolve_face(FaceState& state, const FaceInput& input, const FaceOverride* overrides, int count)
    {
        enum Feature { left, right, mouth, tongue, blush, lines, yaw, pitch };
        constexpr int tears = 1;
        constexpr int shimmer = 2;
        auto& pose = state.pose;
        state.left = state.right = input.manual || input.eyes;
        state.mouth = input.manual || input.lips;
        state.brows = input.manual || input.brows;
        state.gaze = input.manual || input.gaze;
        state.blush = state.lines = state.tears = input.manual;
        bool effects = false;

        for (int i = 0; i < count; ++i)
        {
            const auto& key = overrides[i];
            float features[8];
            blend_face(key.first.features, key.last, key.weight, features);
            switch (key.channel)
            {
                case FaceChannel::eyes:
                    pose.features[left] = features[left];
                    pose.features[right] = features[right];
                    pose.eyes = key.first.eyes;
                    state.left = state.right = true;
                    break;
                case FaceChannel::lips:
                    pose.features[tongue] = features[tongue];
                    pose.tongue_sample = key.first.tongue_sample;
                    pose.has_tongue_sample = key.first.has_tongue_sample;
                    [[fallthrough]];
                case FaceChannel::mouth_expression:
                    pose.features[mouth] = features[mouth];
                    pose.mouth = key.first.mouth;
                    state.mouth = true;
                    break;
                case FaceChannel::gaze:
                    pose.features[yaw] = features[yaw];
                    pose.features[pitch] = features[pitch];
                    state.gaze = true;
                    break;
                case FaceChannel::eye_expression:
                    pose.eyes = key.first.eyes;
                    state.left = state.right = true;
                    break;
                case FaceChannel::brow:
                    pose.brow = key.first.brow;
                    state.brows = true;
                    break;
                case FaceChannel::left_eye:
                    pose.features[left] = features[left];
                    state.left = true;
                    break;
                case FaceChannel::right_eye:
                    pose.features[right] = features[right];
                    state.right = true;
                    break;
                case FaceChannel::yaw:
                    pose.features[yaw] = features[yaw];
                    state.gaze = true;
                    break;
                case FaceChannel::pitch:
                    pose.features[pitch] = features[pitch];
                    state.gaze = true;
                    break;
                case FaceChannel::blush:
                    pose.features[blush] = features[blush];
                    state.blush = true;
                    break;
                case FaceChannel::lines:
                    pose.features[lines] = features[lines];
                    state.lines = true;
                    break;
                case FaceChannel::tears:
                    pose.tear_mode = (key.first.tear_mode & tears) | (pose.tear_mode & shimmer);
                    state.tears = true;
                    break;
                case FaceChannel::shimmer:
                    pose.tear_mode = (pose.tear_mode & tears) | (key.first.tear_mode & shimmer);
                    effects = true;
                    break;
            }
        }

        const bool active = state.left || state.right || state.mouth || state.brows || state.gaze || state.blush || state.lines || state.tears || effects;
        state.publish = active || state.active;
        state.active = active;
    }

    struct Key
    {
        double time;
        float amount;
    };

    struct Timeline
    {
        double seconds, tolerance;
    };

    struct Interval
    {
        int first, last;
        float weight, amount;
    };

    static_assert(sizeof(Key) == 16 && sizeof(Interval) == 16);

    Interval sample_keys(const Key* keys, int count, const Timeline& timeline, int first)
    {
        const double limit = timeline.seconds + timeline.tolerance;
        if (!count || keys[0].time > limit)
            return { -1, -1, 0, 0 };

        if (unsigned(first) >= unsigned(count) || !(keys[first].time <= limit))
            first = 0;

        int last = first + 1;
        if (last < count && keys[last].time <= limit)
        {
            first = last;
            last = count;
            while (first + 1 < last)
            {
                const int middle = first + (last - first) / 2;
                if (keys[middle].time <= limit)
                    first = middle;
                else
                    last = middle;
            }
        }

        const auto& start = keys[first];
        if (last == count)
            return { first, first, 0, start.amount };

        const auto& end = keys[last];
        const float weight = float(std::max(0.0, timeline.seconds - start.time) / (end.time - start.time));

        return { first, last, weight, start.amount + (end.amount - start.amount) * weight };
    }

    void select_keys(const Key* keys, int count, const Timeline& timeline, Interval* interval)
    {
        *interval = sample_keys(keys, count, timeline, 0);
    }

    struct SceneCurve
    {
        int offset, count;
        Interval sample;
    };

    static_assert(sizeof(SceneCurve) == 24);

    int sample_group(const Key* keys, SceneCurve* curves, int count, const Timeline& timeline)
    {
        bool active = false;
        for (int i = 0; i < count; ++i)
        {
            auto& curve = curves[i];
            auto& sample = curve.sample;
            sample = sample_keys(keys + curve.offset, curve.count, timeline, sample.first - curve.offset);
            if (sample.first < 0)
            {
                if (i)
                    sample = curves[0].sample;

                continue;
            }

            sample.first += curve.offset;
            sample.last += curve.offset;
            active = true;
        }

        return active;
    }

    struct Sightlines
    {
        uint64_t camera;
        Vector3* points;
        Vector3 fallback;
        int count, performers;
    };

    struct Performer
    {
        uint64_t rig;
        Transform3D world;
        const int* bones;
        int count;
    };

    void collect_points(Sightlines& view, const Performer& actor)
    {
        auto* camera = ObjectDB::get_instance<Camera3D>(ObjectID(view.camera));
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(actor.rig));
        if (!camera || !rig || actor.count < 2)
            return;

        const int start = view.count;
        for (int i = 0; i < actor.count; ++i)
        {
            const int bone = actor.bones[i];
            if (bone < 0)
                continue;

            const auto point = actor.world.xform(rig->get_bone_global_pose(bone).origin);
            if (camera->is_position_in_frustum(point))
                view.points[view.count++] = point;
        }

        if (view.count == start)
            return;

        const int neck = actor.bones[0];
        const int spine = actor.bones[1];
        const int first = neck >= 0 ? neck : spine;
        const int second = spine >= 0 ? spine : first;
        view.fallback += first < 0 ? view.points[start] : actor.world.xform((rig->get_bone_global_pose(first).origin + rig->get_bone_global_pose(second).origin) * .5f);
        ++view.performers;
    }

    struct CameraState
    {
        double frame, obstructed;
        float source, fraction;
    };

    struct CameraRequest
    {
        uint64_t sight, floor;
        double frame;
        Vector3 focus;
        int selected, cut;
        float source, scale;
    };

    static_assert(sizeof(CameraRequest) == 56 && sizeof(CameraState) == 24 && sizeof(Sightlines) == 40 && sizeof(Performer) == 72);

    struct Clearance
    {
        Camera3D& camera;
        RayCast3D& sight;
        RayCast3D& floor;
        const Sightlines& view;
        const Vector3 back;
        const float clip;
        const bool perspective;

        bool blocked(const Vector3& point, const Vector3& ray) const
        {
            sight.set_position(point);
            sight.set_target_position(ray);
            sight.force_raycast_update();

            return sight.is_colliding();
        }

        int count_blocked(const Vector3& eye, int stop_at) const
        {
            int count = 0;
            for (int i = 0; i < view.count; ++i)
            {
                const auto ray = eye - view.points[i];
                const float depth = back.dot(ray);
                if (depth <= clip || blocked(view.points[i], perspective ? ray : back * depth))
                {
                    ++count;
                    if (count == stop_at)
                        break;
                }
            }

            return count;
        }

        Vector3 lift(Vector3 eye, float clearance) const
        {
            constexpr float minimum_normal = .7f;
            const float reach = clearance / minimum_normal;
            floor.set_position(eye + Vector3(0, 2 * reach, 0));
            floor.set_target_position(Vector3(0, -3 * reach, 0));
            floor.force_raycast_update();
            if (floor.is_colliding())
            {
                const float normal = floor.get_collision_normal().y;
                if (normal >= minimum_normal)
                    eye.y = std::max(eye.y, floor.get_collision_point().y + clearance / normal);
            }

            return eye;
        }

        void clear_floor(const Vector3& authored, float clearance) const
        {
            const auto eye = camera.get_position();
            const auto raised = lift(eye, clearance);
            if (raised == eye)
                return;

            int fewest = count_blocked(raised, view.count);
            if (!fewest)
            {
                camera.set_position(raised);
                return;
            }

            auto sideways = camera.get_transform().basis.get_column(0);
            sideways.y = 0;
            sideways = sideways.normalized() * clearance;
            const Vector3 up(0, clearance, 0);
            auto best = raised;
            float distance = raised.distance_squared_to(authored);
            for (const auto& offset : { -sideways, sideways, up, up * 2.f })
            {
                const auto point = lift(raised + offset, clearance);
                const float squared = point.distance_squared_to(authored);
                const int stop_at = squared >= distance ? fewest : fewest + 1;
                if (stop_at == 0)
                    continue;

                const int count = count_blocked(point, stop_at);
                if (count >= stop_at)
                    continue;

                fewest = count;
                best = point;
                distance = squared;
            }

            camera.set_position(best);
        }

        void avoid(CameraState& state, const CameraRequest& shot, const Vector3& origin) const
        {
            const bool selected = shot.selected && back.dot(origin - shot.focus) > clip;
            if (!view.performers && (!selected || state.fraction >= 1))
            {
                state.frame = std::numeric_limits<double>::quiet_NaN();
                state.fraction = 1;
                return;
            }

            const auto focus = selected ? shot.focus : view.fallback / float(view.performers);
            const float depth = back.dot(origin - focus);
            if (depth <= clip)
            {
                state.frame = std::numeric_limits<double>::quiet_NaN();
                return;
            }

            const auto travel = perspective ? origin - focus : back * depth;
            const float clearance = std::max(clip * 2, shot.scale * .5f);
            const float minimum = std::min(1.f, clip * 2 / depth);
            const bool continuing = state.fraction < 1 && shot.frame >= state.frame && shot.source >= state.source && !shot.cut;
            float fraction = 1;
            if (continuing)
            {
                constexpr double fps = 30;
                constexpr double hold = .2 * fps;
                constexpr float recovery = .25f;
                const double release = std::max(state.frame, state.obstructed + hold);
                const float elapsed = float(std::max(0., shot.frame - release) / fps);
                fraction = std::max(minimum, 1 - (1 - state.fraction) * std::exp(-elapsed / recovery));
                if (Math::is_equal_approx(fraction, 1.f))
                    fraction = 1;
            }

            const float released = fraction;
            constexpr int passes = 3;
            for (int pass = 0; pass < passes; ++pass)
            {
                const auto eye = origin - travel * (1 - fraction);
                float allowed = fraction;
                for (int i = 0; i < view.count; ++i)
                {
                    const auto point = view.points[i];
                    const float eye_depth = back.dot(eye - point);
                    if (eye_depth <= clip)
                        continue;

                    const auto ray = perspective ? eye - point : back * eye_depth;
                    if (!blocked(point, ray))
                        continue;

                    auto normal = sight.get_collision_normal();
                    if (normal.dot(ray) > 0)
                        normal = -normal;

                    const float incidence = -normal.dot(travel);
                    const float gap = clearance - normal.dot(point + ray - sight.get_collision_point());
                    // Ignore planes that would require crossing the performer.
                    if (incidence * fraction > gap)
                        allowed = std::min(allowed, std::max(minimum, fraction - gap / incidence));
                }

                if (allowed >= fraction)
                    break;

                fraction = allowed;
            }

            if (!continuing || fraction < released)
                state.obstructed = shot.frame;

            state.frame = shot.frame;
            state.source = shot.source;
            state.fraction = fraction;
            if (fraction >= 1)
                return;

            camera.set_position(origin - travel * (1 - fraction));
            if (perspective)
            {
                constexpr float widening = 12;
                const float fov = camera.get_fov();
                const float compensated = Math::rad_to_deg(2.f * std::atan(std::tan(Math::deg_to_rad(fov) * .5f) / fraction));
                camera.set_fov(std::min(compensated, std::min(fov + widening, 179.f)));
            }
        }
    };

    void clear_camera(CameraState& state, const CameraRequest& shot, const Sightlines& view)
    {
        auto* camera = ObjectDB::get_instance<Camera3D>(ObjectID(view.camera));
        auto* sight = ObjectDB::get_instance<RayCast3D>(ObjectID(shot.sight));
        auto* floor = ObjectDB::get_instance<RayCast3D>(ObjectID(shot.floor));
        if (!camera || !sight || !floor)
            return;

        const auto authored = camera->get_position();
        const Clearance clearance{ *camera, *sight, *floor, view, camera->get_transform().basis.get_column(2), camera->get_near(), camera->get_projection() == Camera3D::PROJECTION_PERSPECTIVE };
        clearance.avoid(state, shot, authored);
        clearance.clear_floor(authored, std::max(clearance.clip * 2, shot.scale * .3f));
    }

    struct ScalarRange
    {
        float first, last, weight;
    };

    void sample_scalars(const ScalarRange* ranges, float* output, int count)
    {
        for (int i = 0; i < count; ++i)
        {
            const auto& range = ranges[i];
            output[i] = range.first + (range.last - range.first) * range.weight;
        }
    }

    struct AmbientLight
    {
        uint64_t pivot;
        Color tint;
        float intensity;
    };

    struct SkySettings
    {
        float brightness, rotation, bloom;
    };

    struct Celestial
    {
        uint64_t sky, light, density, flare;
        float azimuth, elevation, diameter, cover, strength, rotation, brightness, twinkle, lens_flare;
        bool night, shadows, update_disc, update_twinkle;
    };

    static_assert(sizeof(AmbientLight) == 32 && sizeof(SkySettings) == 12 && sizeof(Celestial) == 72);

    void ambient(uint64_t id, const AmbientLight* lights, int count, float default_energy)
    {
        auto* environment = ObjectDB::get_instance<Environment>(ObjectID(id));
        if (!environment)
            return;

        double red = 0, green = 0, blue = 0;
        for (int i = 0; i < count; ++i)
        {
            const auto& light = lights[i];
            auto* pivot = ObjectDB::get_instance<Node3D>(ObjectID(light.pivot));
            if (!pivot || !pivot->is_visible_in_tree())
                continue;

            const auto color = light.tint.srgb_to_linear();
            red += double(color.r) * light.intensity;
            green += double(color.g) * light.intensity;
            blue += double(color.b) * light.intensity;
        }

        constexpr double maximum = std::numeric_limits<float>::max();
        const auto energy = std::max({ 0., red, green, blue });
        const Color tint = energy > 0 ? Color(std::max(red, 0.) / energy, std::max(green, 0.) / energy, std::max(blue, 0.) / energy) : Color(1, 1, 1);
        environment->set_ambient_light_color(tint.linear_to_srgb());
        environment->set_ambient_light_energy(count ? float(std::min(energy, maximum)) : default_energy);
        const Vector3 intensity = count ? Vector3(tint.r, tint.g, tint.b) * float(std::min(energy / default_energy, maximum)) : Vector3(1, 1, 1);
        RenderingServer::get_singleton()->global_shader_parameter_set(SNAME("poser_ambient_light"), intensity);
    }

    void background(uint64_t id, const SkySettings& settings)
    {
        auto* environment = ObjectDB::get_instance<Environment>(ObjectID(id));
        if (!environment)
            return;

        constexpr float threshold = 1.12f;
        const bool has_sky = environment->get_sky().is_valid();
        environment->set_background(has_sky ? Environment::BG_SKY : Environment::BG_COLOR);
        environment->set_bg_energy_multiplier(has_sky ? settings.brightness : 1);
        environment->set_sky_rotation(Vector3(0, Math::deg_to_rad(settings.rotation), 0));
        environment->set_glow_enabled(settings.bloom > 0);
        environment->set_glow_intensity(settings.bloom);
        environment->set_glow_blend_mode(Environment::GLOW_BLEND_MODE_ADDITIVE);
        environment->set_glow_hdr_bleed_threshold(threshold);
    }

    float cloud_opacity(const Vector3& direction, const Celestial& settings)
    {
        if (settings.cover == 0)
            return 0;

        auto* image = ObjectDB::get_instance<Image>(ObjectID(settings.density));
        if (!image || image->is_empty())
            return 0;

        // Repeat the sky shader's bilinear density lookup at the centre of the disc.
        const int width = image->get_width();
        const int height = image->get_height();
        const float scale = .115f / (.13f + direction.y);
        const float x = direction.x * scale * width - .5f;
        const float y = direction.z * scale * height - .5f;
        const int left = int(Math::posmod(int(std::floor(x)), width));
        const int top = int(Math::posmod(int(std::floor(y)), height));
        const int right = (left + 1) % width;
        const int bottom = (top + 1) % height;
        const auto upper = Math::lerp(image->get_pixel(left, top).r, image->get_pixel(right, top).r, x - std::floor(x));
        const auto lower = Math::lerp(image->get_pixel(left, bottom).r, image->get_pixel(right, bottom).r, x - std::floor(x));
        const auto density = Math::lerp(upper, lower, y - std::floor(y));
        const float threshold = 1.02f - settings.cover * 1.28f;

        return Math::smoothstep(threshold - .055f, threshold + .19f, density) * Math::lerp(Math::smoothstep(0.f, .055f, direction.y), 1.f, settings.cover);
    }

    void celestial(const Celestial& settings)
    {
        auto* sky = ObjectDB::get_instance<ShaderMaterial>(ObjectID(settings.sky));
        auto* light = ObjectDB::get_instance<DirectionalLight3D>(ObjectID(settings.light));
        if (!sky || !light)
            return;

        const float azimuth = Math::deg_to_rad(settings.azimuth);
        const float elevation = Math::deg_to_rad(settings.elevation);
        const Vector3 horizontal(std::sin(azimuth), 0, -std::cos(azimuth));
        const Vector3 right(-horizontal.z, 0, horizontal.x);
        const Vector3 up(0, 1, 0);
        const Vector3 direction = horizontal * std::cos(elevation) + up * std::sin(elevation);
        const float radius = 2 * std::sin(Math::deg_to_rad(settings.diameter) * .25f);

        if (settings.update_disc)
        {
            sky->set_shader_parameter(SNAME("disc_direction"), direction);
            sky->set_shader_parameter(SNAME("disc_right"), right);
            sky->set_shader_parameter(SNAME("disc_radius"), radius);
            sky->set_shader_parameter(SNAME("cover"), settings.cover);
        }

        if (settings.update_twinkle)
            sky->set_shader_parameter(SNAME("twinkle"), settings.twinkle);

        const float clear = 1 - cloud_opacity(direction, settings);
        const Basis orientation = Basis(-right, right.cross(direction), direction).rotated(up, Math::deg_to_rad(settings.rotation));
        const Color tint = settings.night ? Color::hex(0xbed3ffff) : Color::hex(0xfff0dbff).lerp(Color::hex(0xffca9aff), 1 - Math::smoothstep(0.f, 30.f, settings.elevation));
        light->set_basis(orientation);
        light->set_color(tint);
        light->set_param(Light3D::PARAM_ENERGY, settings.strength * Math::lerp(.14f, 1.f, clear));
        light->set_visible(settings.strength > 0);
        light->set_shadow(settings.shadows);

        auto* flare = ObjectDB::get_instance<MeshInstance3D>(ObjectID(settings.flare));
        if (!flare)
            return;

        const float strength = clear * settings.lens_flare * std::min(settings.brightness, 1.f) * (settings.night ? .48f : 1.f);
        flare->set_visible(strength > 0);
        if (strength <= 0)
            return;

        Ref<ShaderMaterial> material = flare->get_material_override();
        material->set_shader_parameter(SNAME("source_direction"), orientation.get_column(2));
        material->set_shader_parameter(SNAME("source_radius"), radius);
        material->set_shader_parameter(SNAME("flare_tint"), tint);
        material->set_shader_parameter(SNAME("strength"), strength);
    }

    void advance_stars(double& phase, double delta)
    {
        phase += delta;
        RenderingServer::get_singleton()->global_shader_parameter_set(SNAME("poser_star_phase"), float(phase));
    }

    struct Lens
    {
        float fov, focus, blur;
    };

    void apply_lens(uint64_t id, uint64_t pivot, const Lens& lens)
    {
        auto* camera = ObjectDB::get_instance<Camera3D>(ObjectID(id));
        if (!camera)
            return;

        if (pivot)
        {
            auto* source = ObjectDB::get_instance<Node3D>(ObjectID(pivot));
            if (!source)
                return;

            camera->set_global_transform(source->get_global_transform().orthonormalized());
        }

        camera->set_projection(Camera3D::PROJECTION_PERSPECTIVE);
        camera->set_keep_aspect_mode(Camera3D::KEEP_HEIGHT);
        camera->set_fov(lens.fov);
        if (lens.blur == 0)
        {
            camera->set_attributes(Ref<CameraAttributes>());
            return;
        }

        constexpr float sharp_half_width = .05f;
        constexpr float transition = .25f;
        Ref<CameraAttributesPractical> attributes = camera->get_attributes();
        if (attributes.is_null())
        {
            attributes.instantiate();
            attributes->set_dof_blur_near_enabled(true);
            attributes->set_dof_blur_far_enabled(true);
        }

        attributes->set_dof_blur_near_distance(lens.focus * (1 - sharp_half_width));
        attributes->set_dof_blur_far_distance(lens.focus * (1 + sharp_half_width));
        attributes->set_dof_blur_near_transition(lens.focus * transition);
        attributes->set_dof_blur_far_transition(lens.focus * transition);
        attributes->set_dof_blur_amount(lens.blur);
        camera->set_attributes(attributes);
    }

    void restore_camera(uint64_t id, uint64_t editor, int clear_lens)
    {
        auto* camera = ObjectDB::get_instance<Camera3D>(ObjectID(id));
        if (!camera)
            return;

        if (clear_lens)
            camera->set_attributes(Ref<CameraAttributes>());

        if (auto* source = ObjectDB::get_instance<Camera3D>(ObjectID(editor)))
        {
            camera->set_global_transform(source->get_global_transform());
            camera->set_projection(source->get_projection());
            camera->set_fov(source->get_fov());
        }
    }

    struct Light
    {
        Color color;
        float intensity, range, fov;
        int shadows;
    };

    static_assert(sizeof(Light) == 32);

    void illuminate(uint64_t id, const Light& settings, int shadows_enabled)
    {
        auto* light = ObjectDB::get_instance<Light3D>(ObjectID(id));
        if (!light)
            return;

        light->set_color(settings.color);
        light->set_negative(settings.intensity < 0);
        light->set_param(Light3D::PARAM_ENERGY, std::abs(settings.intensity));
        const bool spot = Object::cast_to<SpotLight3D>(light) != nullptr;
        if (spot || Object::cast_to<OmniLight3D>(light))
            light->set_param(Light3D::PARAM_RANGE, settings.range);

        light->set_shadow(shadows_enabled && settings.shadows);
        if (spot)
            light->set_param(Light3D::PARAM_SPOT_ANGLE, settings.fov * .5f);
    }

    constexpr double time_tolerance = 1e-9;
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

    int contains(const Timing& clip, double seconds, int final)
    {
        const double remaining = clip.start + clip.length - seconds;
        return seconds + time_tolerance >= clip.start && (remaining > time_tolerance || (final && remaining >= -time_tolerance));
    }

    enum class MotionChannel : uint8_t
    {
        body = 1,
        lips = 2,
        expression = 4,
        gaze = 8
    };

    struct PerformanceState
    {
        double end;
        bool holding, running, pending_hold, needs_reset, before_body;
    };

    struct TrackEnd
    {
        double duration;
        int last_frame;
    };

    static_assert(sizeof(PerformanceState) == 16 && sizeof(TrackEnd) == 16);

    void performance_end(PerformanceState& state, const TrackEnd* tracks, int count)
    {
        state.end = 0;
        for (int i = 0; i < count; ++i)
            state.end = std::max(state.end, tracks[i].duration < 0 ? double(tracks[i].last_frame) : tracks[i].duration * frame_rate);
    }

    enum class PerformanceAction : int
    {
        bind = 0, seek = 1, finish = 2, physics = 3, running = 4, body = 5
    };

    int performance_step(PerformanceState& state, PerformanceAction action, double frame, int enabled)
    {
        switch (action)
        {
            case PerformanceAction::bind:
                state.holding = frame >= state.end;
                return 0;
            case PerformanceAction::seek:
                state.holding = frame >= state.end;
                state.needs_reset = !enabled && !state.holding;
                return enabled && !state.holding;
            case PerformanceAction::finish:
                if (frame < state.end)
                    return 0;

                state.holding = true;
                state.pending_hold = state.running;
                return state.pending_hold;
            case PerformanceAction::physics:
                return enabled && frame < state.end;
            case PerformanceAction::running:
                state.running = enabled != 0;
                state.pending_hold = false;
                return 0;
            case PerformanceAction::body:
            {
                const bool sample = frame >= 0 || enabled || !state.before_body;
                state.before_body = frame < 0;
                return sample;
            }
        }

        return -1;
    }

    struct MotionTrack
    {
        Timing timing;
        uint8_t channels;
    };

    struct MotionSample
    {
        int index = -1;
        float time = 0;
    };

    struct MotionSelection
    {
        MotionSample body, lips, expression, gaze;
        int restore;
    };

    struct MotionRequest
    {
        double time;
        int final_frame, previous;
    };

    static_assert(sizeof(MotionTrack) == 56 && sizeof(MotionSelection) == 36 && sizeof(MotionRequest) == 16);

    void select_motions(const MotionTrack* tracks, int count, const MotionRequest& request, MotionSelection& selection)
    {
        selection = {};
        for (int i = 0; i < count; ++i)
        {
            const auto& track = tracks[i];
            if (!track.channels || !contains(track.timing, request.time, request.final_frame))
                continue;

            auto choose = [&](MotionChannel channel, MotionSample& sample)
            {
                if ((track.channels & uint8_t(channel)) && (sample.index < 0 || track.timing.start >= tracks[sample.index].timing.start))
                    sample.index = i;
            };

            choose(MotionChannel::body, selection.body);
            choose(MotionChannel::lips, selection.lips);
            choose(MotionChannel::expression, selection.expression);
            choose(MotionChannel::gaze, selection.gaze);
        }

        selection.restore = request.previous == selection.body.index ? -1 : request.previous;
        for (auto* sample : { &selection.body, &selection.lips, &selection.expression, &selection.gaze })
            if (sample->index >= 0)
                sample->time = float(tracks[sample->index].timing.sample(request.time));
    }

    double sample_time(const Timing& clip, double seconds)
    {
        return clip.sample(seconds);
    }

    float source_frame(const Timing& clip, double seconds)
    {
        return seconds + time_tolerance < clip.start ? -1.f : float(clip.sample(seconds) * frame_rate);
    }

    struct Clock
    {
        double frame, boundary, origin, rate, latency, audio_speed, motion_end, end;
    };

    struct Tick
    {
        uint64_t player;
        double delta, speed, last, start, end;
        int loop;
    };

    struct Music
    {
        uint64_t player;
        double length, speed;
        int enabled;
    };

    enum class Event : int { advance, seek, resync, finish, music, resync_finish, resync_music };

    static_assert(sizeof(Timing) == 48 && sizeof(Tick) == 56 && sizeof(Music) == 32 && sizeof(Clock) == 64);

    void seek(Clock& clock, double frame, double last)
    {
        clock.frame = std::clamp(frame, 0., last);
    }

    struct ClipSpan
    {
        double start, length;
    };

    struct PlaybackLength
    {
        TrackEnd camera;
        double sequence, audio;
        int playing;
    };

    static_assert(sizeof(PlaybackLength) == 40 && sizeof(ClipSpan) == 16);

    double sequence_end(double duration, double last_key, const ClipSpan* clips, int count)
    {
        double end = std::max(duration, last_key);
        for (int i = 0; i < count; ++i)
            end = std::max(end, clips[i].start + clips[i].length);

        return end;
    }

    Event update_duration(Clock& clock, const PlaybackLength& input, const double* performers, int count)
    {
        double camera = input.camera.duration < 0 ? double(input.camera.last_frame) : input.camera.duration * frame_rate;
        clock.motion_end = std::max(camera, input.sequence * frame_rate);
        for (int i = 0; i < count; ++i)
            clock.motion_end = std::max(clock.motion_end, performers[i]);

        clock.end = std::max(input.audio * frame_rate, clock.motion_end);
        if (clock.frame > clock.end)
            seek(clock, clock.end, clock.end);

        return input.playing && clock.frame >= clock.end ? Event::finish : Event::advance;
    }

    double resume_frame(const Clock& clock, double start, double end)
    {
        return clock.frame >= end || clock.frame < start ? start : clock.frame;
    }

    int motion_active(const Clock& clock)
    {
        return clock.frame < clock.motion_end;
    }

    int sync_music(Clock& clock, const Music& music, const Timing* clip)
    {
        clock.boundary = std::numeric_limits<double>::infinity();
        auto* player = ObjectDB::get_instance<AudioStreamPlayer>(ObjectID(music.player));
        if (!player)
            return 0;

        player->stop();
        if (!music.enabled || player->get_stream().is_null())
            return 0;

        const double seconds = clock.frame / frame_rate;
        if (clip && seconds + time_tolerance < clip->start)
        {
            clock.boundary = clip->start;
            return 0;
        }

        double end = music.length;
        if (clip)
        {
            end = clip->start + clip->length;
            if (!clip->repeat)
                end = std::min(end, clip->start + (clip->out - clip->in) / clip->speed);
        }

        if (seconds + time_tolerance >= end)
            return 0;

        const double sample = clip ? clip->sample(seconds) : seconds;
        clock.audio_speed = clip ? clip->speed : 1.;
        clock.origin = seconds - sample / clock.audio_speed;
        clock.boundary = std::min(end, clock.origin + (clip ? clip->out : music.length) / clock.audio_speed);
        if (sample >= music.length)
            return 0;

        clock.latency = AudioServer::get_singleton()->get_output_latency();
        clock.rate = music.speed;
        player->set_pitch_scale(float(music.speed * clock.audio_speed));
        player->play(float(sample));
        return 1;
    }

    Event tick(Clock& clock, const Tick& step)
    {
        const double seconds = clock.frame / frame_rate;
        double next = seconds + step.delta * step.speed;
        bool resync = false;
        auto* player = next < clock.boundary ? ObjectDB::get_instance<AudioStreamPlayer>(ObjectID(step.player)) : nullptr;
        if (player && player->is_playing())
        {
            const double audible = clock.origin + player->get_playback_position() / clock.audio_speed + (AudioServer::get_singleton()->get_time_since_last_mix() - clock.latency) * step.speed;
            const double position = std::clamp(audible, 0., clock.boundary);
            next = seconds + step.delta * clock.rate;
            const double error = position - next;
            constexpr double resync_seconds = .5;
            resync = error > resync_seconds;
            if (resync)
            {
                next = position;
                clock.rate = step.speed;
            }
            else if (step.delta > 0)
            {
                constexpr double response_seconds = .10;
                const double response = 1 - std::exp(-step.delta / response_seconds);
                next += response * error;
                clock.rate = std::clamp(clock.rate + response * response * error / (4 * step.delta), 0., double(Engine::get_singleton()->get_max_physics_steps_per_frame()));
            }

            next = std::max(next, seconds);
        }

        const double frame = next * frame_rate;
        if (step.loop && step.end > step.start && (frame < step.start || frame >= step.end))
        {
            clock.frame = frame < step.start ? step.start : step.start + std::fmod(frame - step.end, step.end - step.start);
            return Event::seek;
        }

        clock.frame = std::min(frame, step.last);
        if (clock.frame >= step.last)
            return resync ? Event::resync_finish : Event::finish;
        if (clock.frame / frame_rate + time_tolerance >= clock.boundary)
            return resync ? Event::resync_music : Event::music;

        return resync ? Event::resync : Event::advance;
    }

    struct SequenceApi
    {
        decltype(&bind_prop) collision = bind_prop;
        decltype(&update_prop) update = update_prop;
        decltype(&sample_clip) motion = sample_clip;
        decltype(&blend) layer = blend;
        decltype(&expressions) face = expressions;
        decltype(&place) placements = place;
        decltype(&blend_face) features = blend_face;
        decltype(&select_keys) select = select_keys;
        decltype(&collect_points) collect = collect_points;
        decltype(&clear_camera) clear = clear_camera;
        decltype(&sample_scalars) scalars = sample_scalars;
        decltype(&illuminate) illuminate_light = illuminate;
        decltype(&contains) contains_time = contains;
        decltype(&sample_time) sample = sample_time;
        decltype(&source_frame) source = source_frame;
        decltype(&seek) position = seek;
        decltype(&sync_music) music = sync_music;
        decltype(&tick) advance = tick;
        decltype(&bind_target) bind = bind_target;
        decltype(&select_motions) motions = select_motions;
        decltype(&apply_lens) lens = apply_lens;
        decltype(&restore_camera) restore = restore_camera;
        decltype(&resolve_face) face_overrides = resolve_face;
        decltype(&performance_end) duration = performance_end;
        decltype(&performance_step) perform = performance_step;
        decltype(&ambient) ambient_light = ambient;
        decltype(&background) sky_settings = background;
        decltype(&celestial) celestial_light = celestial;
        decltype(&advance_stars) stars = advance_stars;
        decltype(&apply_layer) apply_joint_layer = apply_layer;
        decltype(&sample_group) group = sample_group;
        decltype(&sequence_end) authored_end = sequence_end;
        decltype(&update_duration) length = update_duration;
        decltype(&resume_frame) resume = resume_frame;
        decltype(&motion_active) active = motion_active;
    };
}

const void* aa::sequence_api()
{
    static const SequenceApi api;

    return &api;
}
