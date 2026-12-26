#include "sequence.h"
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
        int written = 0;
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
        for (int index = 0; index < count; ++index)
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

            for (int i = 0; i < clip->count; ++i)
            {
                const Target& target = clip->targets[i];
                ERR_FAIL_INDEX(target.index, rig->get_bone_count());
                rig->set_bone_pose(target.index, sample_target(*clip, target, cursor));
            }

            return;
        }

        ObjectCursor objects;
        for (int i = 0; i < clip->count; ++i)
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
            for (int i = 0; i < endpoint.count; ++i)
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
        for (int i = 0; i < endpoint.count; ++i)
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

    static_assert(sizeof(Timing) == 48);

    float source_frame(const Timing& clip, double seconds)
    {
        return seconds + time_tolerance < clip.start ? -1.f : float(clip.sample(seconds) * frame_rate);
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
    static const SequenceApi api;

    return &api;
}
