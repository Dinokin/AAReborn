#include "sequence.h"
#include "encounter.h"
#include "rig.h"
#include "transform_simd.h"
#include "pose_simd.h"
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

namespace aa
{
    struct sequence_poses
    {
        std::vector<Transform3D> base, underlying, full;
        bool distinct_full = false;
    };
}

namespace
{
    struct Bind
    {
        int32_t bone;
        Transform3D inverse;
    };

    struct Palette
    {
        ObjectID skeleton, skin;
        std::vector<Bind> binds;
        std::vector<Transform3D> bones;
        std::vector<uint8_t> changed;
        std::vector<int> active;

        Palette(Skeleton3D& rig, const Skin& resource) :
            skeleton(rig.get_instance_id()), skin(resource.get_instance_id()),
            binds(resource.get_bind_count()), bones(binds.size()), changed(binds.size())
        {
        }

        void update()
        {
            auto* rig = ObjectDB::get_instance<Skeleton3D>(skeleton);
            for (int index : active)
            {
                const Bind& bind = binds[index];
                const Transform3D pose = rig && bind.bone >= 0 ? aa::compose(rig->get_bone_global_pose(bind.bone), bind.inverse) : Transform3D();
                changed[index] = pose != bones[index];
                if (changed[index])
                    bones[index] = pose;
            }
        }
    };

    struct Surface
    {
        Transform3D transform;
        const Transform3D* bones;
        const Vector3* vertices;
        const int32_t* joints;
        const float* weights;
        int32_t bone_count, vertex_count, stride;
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

    struct PropSurface
    {
        ObjectID instance;
        int palette = -1;
        std::vector<int> influences;
        Transform3D previous;
        Vector<Vector3> vertices;
        Vector<int> indices, joints;
        Vector<float> weights;
        std::vector<Vector3> posed;
        int stride = 0;
        int offset = 0;
        bool initialized = false;

        bool bind(MeshInstance3D& node, const Array& arrays, Skeleton3D* rig, std::vector<Palette>& palettes)
        {
            instance = node.get_instance_id();
            vertices = arrays[Mesh::ARRAY_VERTEX];
            indices = arrays[Mesh::ARRAY_INDEX];
            if (count() % 3)
                return false;

            for (int index : std::as_const(indices))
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
            palette = 0;
            while (palette < int(palettes.size()) && (palettes[palette].skin != skin->get_instance_id() || palettes[palette].skeleton != rig->get_instance_id()))
                ++palette;

            if (palette == int(palettes.size()))
                palettes.emplace_back(*rig, *skin.ptr());

            auto& shared = palettes[palette];
            std::vector<uint8_t> used(shared.binds.size());
            const auto* indices_read = joints.ptr();
            const auto* weights_read = weights.ptr();
            for (int i = 0; i < joints.size(); ++i)
            {
                const int joint = indices_read[i];
                if (weights_read[i] != 0 && unsigned(joint) < used.size())
                    used[joint] = true;
            }

            for (int i = 0; i < int(used.size()); ++i)
            {
                if (!used[i])
                    continue;

                influences.push_back(i);
                // Before the first update the change mask marks binds already resolved by another surface.
                if (shared.changed[i])
                    continue;

                shared.changed[i] = true;
                shared.active.push_back(i);
                const auto name = skin->get_bind_name(i);
                shared.binds[i] = { name == StringName() ? skin->get_bind_bone(i) : rig->find_bone(name), skin->get_bind_pose(i) };
            }

            return true;
        }

        int count() const
        {
            return indices.is_empty() ? vertices.size() : indices.size();
        }

        bool write(const Transform3D& local, Vector<Vector3>& triangles, const std::vector<Palette>& palettes)
        {
            auto* mesh = ObjectDB::get_instance<MeshInstance3D>(instance);
            if (!mesh || !count())
                return false;

            const auto transform = aa::compose(local, mesh->get_global_transform());
            const auto* shared = palette >= 0 ? &palettes[palette] : nullptr;
            if (initialized && previous == transform)
            {
                bool changed = false;
                for (int index : influences)
                {
                    if (shared->changed[index])
                    {
                        changed = true;
                        break;
                    }
                }

                if (!changed)
                    return false;
            }

            previous = transform;
            initialized = true;
            Surface surface{ transform, shared ? shared->bones.data() : nullptr, vertices.ptr(), joints.ptr(), weights.ptr(),
                shared ? int(shared->bones.size()) : 0, int(vertices.size()), stride };
            Vector3* output = triangles.ptrw() + offset;
            transform_vertices(surface, indices.is_empty() ? output : posed.data());
            for (int i = 0; i < indices.size(); ++i)
                output[i] = posed[indices[i]];

            return true;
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
    std::vector<Palette> palettes;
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
                    surface.offset = count;
                    if (!surface.bind(*instance, mesh->surface_get_arrays(i), rig, palettes) || surface.count() > INT32_MAX - count)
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
        for (auto& palette : palettes)
            palette.update();

        bool changed = false;
        for (auto& surface : surfaces)
            changed |= surface.write(local, triangles, palettes);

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

    void update_props(const uint64_t* bindings, int count)
    {
        for (int i = 0; i < count; ++i)
            if (auto* prop = ObjectDB::get_instance<AAPropCollision>(ObjectID(bindings[i])))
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

    enum class BindResult : int { success, invalid_height, incompatible };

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
        for (int i = 0; i < source.count; ++i)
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
        for (int i = 0; i < ancestors.target_count; ++i)
        {
            auto& source = sources[i];
            if ((id || source.human) && (!rig || unsigned(targets[i].index) >= unsigned(rig->get_bone_count())))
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
                if (node->get_transform() != pose)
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
        int32_t count;
        float weight, influence;
        int32_t add_from, add_to;
    };

    void blend(AACharacterRig& rig, const Layer* layer)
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
                    rig.set_bone_pose(layer->ranges[i + slot].index, poses[slot]);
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

            rig.set_bone_pose(joint.index, layer->influence == 1 ? target : base.interpolate_with(target, layer->influence));
        }
    }

    static_assert(sizeof(Target) == 232 && sizeof(Clip) == 48);
    static_assert(sizeof(Face) == 64 && sizeof(AvatarPose) == 28 && sizeof(AvatarCurve) == 20 && sizeof(JointRange) == 100 && sizeof(Layer) == 40);

    enum class Snapshot : int { bind, save, restore, read_underlying, read_full, release };

    int snapshot(uint64_t id, Snapshot action, int count, Transform3D* output)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
        if (action == Snapshot::release)
        {
            if (rig)
                rig->sequence.reset();

            return 1;
        }

        if (!rig || rig->get_bone_count() != count)
            return 0;

        if (action == Snapshot::bind)
        {
            rig->sequence = std::make_shared<aa::sequence_poses>();
            rig->sequence->base.resize(count);
        }

        if (!rig->sequence || int(rig->sequence->base.size()) != count)
            return 0;

        auto& poses = *rig->sequence;
        switch (action)
        {
            case Snapshot::bind:
            case Snapshot::save:
                for (int i = 0; i < count; ++i)
                    poses.base[i] = rig->get_bone_pose(i);
                break;
            case Snapshot::restore:
                for (int i = 0; i < count; ++i)
                    rig->set_bone_pose(i, poses.base[i]);
                break;
            case Snapshot::read_underlying:
            case Snapshot::read_full:
            {
                const auto& source = action == Snapshot::read_full && poses.distinct_full ? poses.full : poses.underlying;
                if (int(source.size()) != count)
                    return 0;

                std::copy(source.begin(), source.end(), output);
                break;
            }
            default:
                return 0;
        }

        return 1;
    }

    struct LayerTarget
    {
        aa::HeadBinding head;
        const aa::HeadPiece* pieces;
        const JointRange* ranges;
        uint64_t rig;
        int piece_count, bone_count;
    };

    struct ActiveLayer
    {
        int first, count, is_pose;
        float weight, influence;
        int add_from, add_to;
    };

    static_assert(sizeof(LayerTarget) == 96 && sizeof(ActiveLayer) == 28);

    int apply_layers(const LayerTarget& target, const ActiveLayer* layers, int count)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(target.rig));
        if (!rig || rig->get_bone_count() != target.bone_count || !rig->sequence)
            return -1;

        auto& poses = *rig->sequence;
        poses.underlying.resize(target.bone_count);
        for (int i = 0; i < target.bone_count; ++i)
            poses.underlying[i] = rig->get_bone_pose(i);

        bool full = false;
        bool changed = false;
        bool pending = false;
        poses.distinct_full = false;
        auto capture_full = [&]()
        {
            poses.full.resize(target.bone_count);
            for (int i = 0; i < target.bone_count; ++i)
                poses.full[i] = rig->get_bone_pose(i);

            poses.distinct_full = true;
            pending = false;
            changed = false;
        };

        for (int slot = 0; slot < count; ++slot)
        {
            const auto& active = layers[slot];
            if (active.count)
            {
                if (!active.is_pose && pending)
                    capture_full();

                const auto& basis = !active.is_pose && poses.distinct_full ? poses.full : poses.underlying;
                const Layer layer{target.ranges + active.first, basis.data(), active.count, active.weight, active.influence, active.add_from, active.add_to};
                blend(*rig, &layer);
                changed = true;
            }

            if (active.is_pose)
            {
                pending |= changed;
                full = true;
            }
        }

        if (pending)
            capture_full();

        if (target.piece_count)
            aa::move_head(target.head, target.pieces, target.piece_count, 0);

        return full;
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
        int32_t rotating, visible;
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
            const Transform3D transform(rotation * stretch, placement.position.sample());
            if (node->get_transform() != transform)
                node->set_transform(transform);

            node->set_visible(placement.visible != 0);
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
        face = 4, eyes = 15, lips = 16, gaze = 17, blush = 30, lines = 31, tears = 32, shimmer = 33,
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
                case FaceChannel::face:
                    std::copy_n(features, 8, pose.features);
                    break;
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
            first = last++;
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

    void sample_group(const Key* keys, SceneCurve* curves, int count, const Timeline& timeline)
    {
        for (int i = 0; i < count; ++i)
        {
            auto& curve = curves[i];
            curve.sample = sample_keys(keys + curve.offset, curve.count, timeline, curve.sample.first);
        }
    }

    using Performer = aa::camera_performer;

    struct Sightlines
    {
        uint64_t camera;
        Vector3* points;
        Vector3 fallback;
        int count, performers;
        const Performer* actors;
        int actor_count;
    };

    void collect_points(Sightlines& view, const Performer& actor, Camera3D& camera, Vector<Plane>& planes)
    {
        if (!actor.clearance)
            return;

        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(actor.rig));
        auto* node = ObjectDB::get_instance<Node3D>(ObjectID(actor.node));
        if (!rig || !node)
            return;

        const auto& world = node->get_global_transform();
        const int start = view.count;
        for (const int bone : actor.bones)
        {
            if (bone < 0)
                continue;

            const auto point = world.xform(rig->get_bone_global_pose(bone).origin);
            if (planes.is_empty())
                planes = camera.get_frustum();

            bool inside = true;
            for (int i = 0; i < planes.size(); ++i)
            {
                if (planes[i].is_point_over(point))
                {
                    inside = false;
                    break;
                }
            }

            if (inside)
                view.points[view.count++] = point;
        }

        if (view.count == start)
            return;

        const int neck = actor.bones[0];
        const int spine = actor.bones[1];
        const int first = neck >= 0 ? neck : spine;
        const int second = spine >= 0 ? spine : first;
        view.fallback += first < 0 ? view.points[start] : world.xform((rig->get_bone_global_pose(first).origin + rig->get_bone_global_pose(second).origin) * .5f);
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

    static_assert(sizeof(CameraRequest) == 56 && sizeof(CameraState) == 24 && sizeof(Sightlines) == 56 && sizeof(Performer) == 88);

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
            if (sight.get_position() != point)
                sight.set_position(point);

            if (sight.get_target_position() != ray)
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
            const auto start = eye + Vector3(0, 2 * reach, 0);
            const Vector3 ray(0, -3 * reach, 0);
            if (floor.get_position() != start)
                floor.set_position(start);

            if (floor.get_target_position() != ray)
                floor.set_target_position(ray);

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

    void clear_camera(CameraState& state, const CameraRequest& shot, Sightlines& view)
    {
        auto* camera = ObjectDB::get_instance<Camera3D>(ObjectID(view.camera));
        auto* sight = ObjectDB::get_instance<RayCast3D>(ObjectID(shot.sight));
        auto* floor = ObjectDB::get_instance<RayCast3D>(ObjectID(shot.floor));
        if (!camera || !sight || !floor)
            return;

        Vector<Plane> planes;
        for (int i = 0; i < view.actor_count; ++i)
            collect_points(view, view.actors[i], *camera, planes);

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

    struct MotionTrack
    {
        Timing timing;
        uint8_t channels;
        int encounter;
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
        double time, scene_time;
        int final_frame, previous;
        uint64_t rig;
        int bone_count;
    };

    static_assert(sizeof(MotionTrack) == 56 && sizeof(MotionSelection) == 36 && sizeof(MotionRequest) == 40);

    int select_motions(const MotionTrack* tracks, int count, const MotionRequest& request, MotionSelection& selection)
    {
        if (request.rig && !snapshot(request.rig, Snapshot::restore, request.bone_count, nullptr))
            return 0;

        selection = {};
        const bool final_frame = request.final_frame && request.time == request.scene_time;
        for (int i = 0; i < count; ++i)
        {
            const auto& track = tracks[i];
            if (!track.channels || !contains(track.timing, request.time, final_frame))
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
        MotionSample* channels[] = { &selection.body, &selection.lips, &selection.expression, &selection.gaze };
        for (auto* sample : channels)
        {
            if (sample->index < 0)
                continue;

            auto** previous = channels;
            while (*previous != sample && (*previous)->index != sample->index)
                ++previous;

            if (*previous != sample)
            {
                sample->time = (*previous)->time;
                continue;
            }

            const auto& track = tracks[sample->index];
            // Freezing one role changes its selection, but a paired encounter follows the scene clock.
            if (track.encounter && request.time != request.scene_time)
                sample->time = contains(track.timing, request.scene_time, request.final_frame) ? float(track.timing.sample(request.scene_time)) : std::numeric_limits<float>::quiet_NaN();
            else
                sample->time = float(track.timing.sample(request.time));
        }

        return 1;
    }

    float source_frame(const Timing& clip, double seconds)
    {
        return seconds + time_tolerance < clip.start ? -1.f : float(clip.sample(seconds) * frame_rate);
    }

    double source_time(const Timing& clip, double seconds)
    {
        return clip.sample(seconds);
    }

    struct PerformerTracks
    {
        Timing body, lips, expression, gaze;
    };

    struct PerformerFrames
    {
        float body, lips, expression, gaze;
    };

    static_assert(sizeof(Timing) == 48 && sizeof(PerformerTracks) == 192 && sizeof(PerformerFrames) == 16);

    void sample_frames(const PerformerTracks& tracks, double frame, PerformerFrames& result)
    {
        const double seconds = frame / frame_rate;
        auto sample = [&](const Timing& timing)
        {
            return timing.speed > 0 ? source_frame(timing, seconds) : float(frame);
        };

        result.body = sample(tracks.body);
        result.lips = sample(tracks.lips);
        result.expression = sample(tracks.expression);
        result.gaze = sample(tracks.gaze);
    }

    struct SequenceApi
    {
        decltype(&bind_prop) collision = bind_prop;
        decltype(&update_props) update = update_props;
        decltype(&sample_clip) motion = sample_clip;
        decltype(&expressions) face = expressions;
        decltype(&place) placements = place;
        decltype(&select_keys) select = select_keys;
        decltype(&clear_camera) clear = clear_camera;
        decltype(&sample_scalars) scalars = sample_scalars;
        decltype(&source_frame) source = source_frame;
        decltype(&source_time) time = source_time;
        decltype(&sample_frames) frames = sample_frames;
        decltype(&bind_targets) bind = bind_targets;
        decltype(&select_motions) motions = select_motions;
        decltype(&resolve_face) face_overrides = resolve_face;
        decltype(&apply_layers) apply_joint_layers = apply_layers;
        decltype(&sample_group) group = sample_group;
        decltype(&snapshot) poses = snapshot;
    };
}

const void* aa::sequence_api()
{
    static const SequenceApi api;

    return &api;
}
