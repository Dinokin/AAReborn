    // The worker owns no Godot objects. Only triangles near this actor survive the world-space query.
    struct stage_query
    {
        std::vector<stage_face>& faces;
        AABB bounds;
        Transform3D local;

        void append(const Vector3& a, const Vector3& b, const Vector3& c) const
        {
            Vec3 first(float3(local.xform(a)));
            Vec3 second(float3(local.xform(b)));
            Vec3 third(float3(local.xform(c)));
            Vec3 normal = (second - first).Cross(third - first);
            if (normal.LengthSq() > 1e-16f)
                faces.push_back({first, second, third, normal.Normalized()});
        }

        void collect(const TriangleMesh& mesh, int index) const
        {
            const auto& branch = mesh.get_bvh()[index];
            if (!bounds.intersects(branch.aabb))
                return;

            if (branch.face_index >= 0)
            {
                const auto& triangle = mesh.get_triangles()[branch.face_index];
                const auto& points = mesh.get_vertices();
                append(points[triangle.indices[0]], points[triangle.indices[1]], points[triangle.indices[2]]);
                return;
            }

            collect(mesh, branch.left);
            collect(mesh, branch.right);
        }

        void read(Node3D* node, Shape3D* geometry) const
        {
            ::Ref<TriangleMesh> mesh;
            if (auto* visual = Object::cast_to<MeshInstance3D>(node))
            {
                const auto& source = visual->get_mesh();
                if (source.is_null() || !bounds.intersects(source->get_aabb()))
                    return;

                mesh = source->generate_triangle_mesh();
            }
            else
            {
                auto* shape = Object::cast_to<ConcavePolygonShape3D>(geometry);
                if (!shape)
                    return;

                // Poser rewrites animated faces in place. Only static props can reuse a tree.
                if (shape->has_meta(SNAME("_aa_prop")))
                {
                    const auto points = shape->get_faces();
                    for (int i = 0; i < points.size(); i += 3)
                    {
                        AABB box(points[i], Vector3());
                        box.expand_to(points[i + 1]);
                        box.expand_to(points[i + 2]);
                        if (bounds.intersects(box))
                            append(points[i], points[i + 1], points[i + 2]);
                    }
                    return;
                }

                if (shape->has_meta(SNAME("_aa_cloth_tree")))
                {
                    mesh = shape->get_meta(SNAME("_aa_cloth_tree"));
                }
                else
                {
                    mesh.instantiate();
                    mesh->create(shape->get_faces());
                    shape->set_meta(SNAME("_aa_cloth_tree"), mesh);
                }
            }

            if (mesh.is_valid() && mesh->is_valid())
                collect(**mesh, mesh->get_bvh().size() - 1);
        }
    };

    void read_stage(garment_state& state, const Transform3D& world, const Transform3D& frame, surface_pose& pose)
    {
        state.stage.clear();
        state.capsules.clear();
        auto* owner = ObjectDB::get_instance<Node3D>(ObjectID(state.stage_owner));
        if (!owner || !owner->is_inside_tree())
            return;

        const auto nodes = owner->get_tree()->get_nodes_in_group(SNAME("_aa_cloth_geometry"));
        if (nodes.is_empty())
            return;

        auto* viewport = owner->get_viewport();
        auto space = owner->get_world_3d();
        Transform3D to_cloth = frame * world.affine_inverse();
        constexpr float margin = .35f;
        AABB bounds(vector3(pose.translation), Vector3());
        for (const auto& shape : pose.contacts)
        {
            bounds.expand_to(vector3(shape.start));
            bounds.expand_to(vector3(shape.end));
        }
        bounds.grow_by(margin);
        for (auto* item : nodes)
        {
            auto* node = Object::cast_to<Node3D>(item);
            if (!node || !node->is_visible_in_tree() || (node->get_viewport() != viewport && node->get_world_3d() != space))
                continue;

            Transform3D local = to_cloth * node->get_global_transform();
            if (local.basis.determinant() == 0)
                continue;

            ::Ref<Shape3D> geometry;
            if (auto* collider = Object::cast_to<CollisionShape3D>(node))
            {
                if (collider->is_disabled())
                    continue;

                geometry = collider->get_shape();
                if (auto* shape = Object::cast_to<CapsuleShape3D>(geometry.ptr()))
                {
                    // The wearer's own legs already have fitted colliders in the solver.
                    if (owner->is_ancestor_of(node))
                        continue;

                    float radius = shape->get_radius();
                    Vec3 axis(float3(local.basis.get_column(1) * (shape->get_height() - 2 * radius)));
                    float scale = std::max(local.basis.get_column(0).length(), local.basis.get_column(2).length());
                    state.capsules.push_back({Vec3(float3(local.origin)) - axis * .5f, axis, axis / std::max(1e-10f, axis.LengthSq()), radius * scale});
                    continue;
                }
            }

            stage_query {state.stage, local.affine_inverse().xform(bounds), local}.read(node, geometry.ptr());
        }

        if (!state.capsules.empty())
            pose.capsules = &state.capsules;

        pose.stage = state.stage.data();
        pose.stage_count = state.stage.size();
    }
