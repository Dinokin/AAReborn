class AAPropCollision : public RefCounted
{
        GDCLASS(AAPropCollision, RefCounted);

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

            Palette(Skeleton3D& rig, const Skin& resource) : skeleton(rig.get_instance_id()), skin(resource.get_instance_id()), binds(resource.get_bind_count()), bones(binds.size()), changed(binds.size()) {}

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

        static Vector3 skin(const Surface& surface, int vertex)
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

                if (weight != 0 && static_cast<unsigned>(joint) < static_cast<unsigned>(surface.bone_count))
                    position += surface.bones[joint].xform(original) * weight;
            }

            return position;
        }

        static void transform_vertices(const Surface& surface, Vector3* output)
        {
            using namespace simd;
            auto vertex = 0;

            for (; vertex <= surface.vertex_count - static_cast<int>(width); vertex += width)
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

                for (auto row = 0; row < 3; ++row)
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
                {
                    if (static_cast<unsigned>(index) >= static_cast<unsigned>(vertices.size()))
                        return false;
                }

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
                while (palette < static_cast<int>(palettes.size()) && (palettes[palette].skin != skin->get_instance_id() || palettes[palette].skeleton != rig->get_instance_id()))
                    ++palette;

                if (palette == static_cast<int>(palettes.size()))
                    palettes.emplace_back(*rig, *skin.ptr());

                auto& shared = palettes[palette];
                std::vector<uint8_t> used(shared.binds.size());
                const auto* indices_read = joints.ptr();
                const auto* weights_read = weights.ptr();
                for (auto i = 0; i < joints.size(); ++i)
                {
                    const int joint = indices_read[i];
                    if (weights_read[i] != 0 && static_cast<unsigned>(joint) < used.size())
                        used[joint] = true;
                }

                for (auto i = 0; i < static_cast<int>(used.size()); ++i)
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
                    shared.binds[i] = {name == StringName() ? skin->get_bind_bone(i) : rig->find_bone(name), skin->get_bind_pose(i)};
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
                    auto changed = false;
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
                Surface surface {transform, shared ? shared->bones.data() : nullptr, vertices.ptr(), joints.ptr(), weights.ptr(), shared ? static_cast<int>(shared->bones.size()) : 0, static_cast<int>(vertices.size()), stride};
                Vector3* output = triangles.ptrw() + offset;
                transform_vertices(surface, indices.is_empty() ? output : posed.data());
                for (auto i = 0; i < indices.size(); ++i)
                    output[i] = posed[indices[i]];

                return true;
            }
        };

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

            auto* instance = cast_to<MeshInstance3D>(&node);
            if (instance && instance->get_mesh().is_valid())
            {
                auto mesh = instance->get_mesh();
                if (moving)
                {
                    auto* rig = cast_to<Skeleton3D>(instance->get_node_or_null(instance->get_skeleton_path()));
                    for (auto i = 0; i < mesh->get_surface_count(); ++i)
                    {
                        if (cast_to<ArrayMesh>(mesh.ptr()) && mesh->surface_get_primitive_type(i) != Mesh::PRIMITIVE_TRIANGLES)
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
                    {
                        for (const auto& vertex : face.vertex)
                            output[count++] = relative.xform(vertex);
                    }
                }
            }

            for (auto i = 0; i < node.get_child_count(); ++i)
            {
                auto* child = cast_to<Node3D>(node.get_child(i));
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

            auto changed = false;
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
        for (auto i = 0; i < count; ++i)
        {
            if (auto* prop = ObjectDB::get_instance<AAPropCollision>(ObjectID(bindings[i])))
                prop->update();
        }
    }
}
