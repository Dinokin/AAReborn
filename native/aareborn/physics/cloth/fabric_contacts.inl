// DEVIATION: a hip ray extended one hit to an infinite floor. Resolve the actual
// finite prop triangles and separated layers of the same garment instead.
struct fabric_contacts
{
    using particles = JPH::Array<cloth_solver::particle>;
    static constexpr auto thickness = .004f;
    static constexpr auto search = .01f;
    // Partition order determines contact order and must be independent of SIMD width.
    static constexpr uint partition_size = 8;
    static constexpr uint leaf_size = 2 * partition_size;

    struct point_batch
    {
        #if defined(JPH_USE_NEON)
        Vec4 x {}, y {}, z {}; JPH_INLINE UVec4 contained(const AABox& bounds) const
        {
            auto in_x = UVec4::sAnd(Vec4::sGreaterOrEqual(x, bounds.mMin.SplatX()), Vec4::sLessOrEqual(x, bounds.mMax.SplatX()));
            auto in_y = UVec4::sAnd(Vec4::sGreaterOrEqual(y, bounds.mMin.SplatY()), Vec4::sLessOrEqual(y, bounds.mMax.SplatY()));
            auto in_z = UVec4::sAnd(Vec4::sGreaterOrEqual(z, bounds.mMin.SplatZ()), Vec4::sLessOrEqual(z, bounds.mMax.SplatZ()));

            return UVec4::sAnd(UVec4::sAnd(in_x, in_y), in_z);
        }
        #else
        alignas(simd::lane) float x[simd::width] {}, y[simd::width] {}, z[simd::width] {};

        static JPH_INLINE simd::lane inside(simd::lane points, float low, float high)
        {
            return _mm256_and_ps(simd::greater_equal(points, simd::splat(low)), simd::less_equal(points, simd::splat(high)));
        }

        JPH_INLINE uint contained(const AABox& bounds) const
        {
            auto in_x = inside(simd::load_values(x), bounds.mMin.GetX(), bounds.mMax.GetX());
            auto in_y = inside(simd::load_values(y), bounds.mMin.GetY(), bounds.mMax.GetY());
            auto in_z = inside(simd::load_values(z), bounds.mMin.GetZ(), bounds.mMax.GetZ());

            return _mm256_movemask_ps(_mm256_and_ps(_mm256_and_ps(in_x, in_y), in_z));
        }
        #endif
    };

    using point_leaf = std::array<point_batch, leaf_size / simd::width>;

    static JPH_INLINE uint contained_points(const point_leaf& leaf, const AABox& bounds)
    {
        #if defined(JPH_USE_NEON)
        // Assign each point its own bit before reducing the whole leaf once.
        static_assert(leaf_size == 16); auto lower = vuzp1q_u16(vreinterpretq_u16_u32(leaf[0].contained(bounds).mValue), vreinterpretq_u16_u32(leaf[1].contained(bounds).mValue)); auto upper = vuzp1q_u16(vreinterpretq_u16_u32(leaf[2].contained(bounds).mValue), vreinterpretq_u16_u32(leaf[3].contained(bounds).mValue)); const uint16x8_t bits = {1, 2, 4, 8, 16, 32, 64, 128}; return vaddvq_u16(vorrq_u16(vandq_u16(lower, bits), vandq_u16(upper, vshlq_n_u16(bits, 8))));
        #else
        static_assert(leaf_size == 2 * simd::width);

        return leaf[0].contained(bounds) | (leaf[1].contained(bounds) << simd::width);
        #endif
    }

    struct branch
    {
        AABox bounds;
        uint begin, count, end, leaf;

        JPH_INLINE bool overlaps(const AABox& query) const
        {
            #if defined(JPH_USE_NEON)
            // Traversal only needs a yes/no result, so discard W and reduce without packing a mask.
            auto separated = UVec4::sOr(Vec3::sGreater(bounds.mMin, query.mMax), Vec3::sLess(bounds.mMax, query.mMin)); return vmaxvq_u32(vsetq_lane_u32(0, separated.mValue, 3)) == 0;
            #else
            return bounds.Overlaps(query);
            #endif
        }
    };

    struct fold
    {
        uint point, a, b, c;
        Vec3 normal;
        float u, v, w;
    };

    struct obstacle
    {
        uint point, face;
        float start_gap;
        Vec3 start;
    };

    struct limb_contact
    {
        uint point, capsule;
    };

    bool long_panel = false;
    std::vector<branch> tree;
    std::vector<point_leaf> leaves;
    std::vector<uint> order;
    std::vector<uint> order_index;
    std::vector<Vec3> rest;
    static constexpr unsigned slices = aa::job_queue::parallel_threshold;

    struct alignas(64) fold_range : aa::worker_job
    {
        const fabric_contacts* fabric;
        const fabric_contacts::particles* vertices;
        const surface_settings* mesh;
        unsigned begin, end;
        std::vector<fold> contacts;

        static void search_faces(worker_job* job)
        {
            auto& range = *static_cast<fold_range*>(job);
            range.fabric->find_folds(range);
        }
    };

    std::array<fold_range, slices> ranges {};
    std::vector<obstacle> obstacles;
    std::vector<limb_contact> limbs;

    explicit fabric_contacts(const surface_pattern& pattern)
    {
        order.reserve(pattern.count);
        rest.reserve(pattern.count);
        for (auto i = 0; i < pattern.count; ++i)
        {
            order.push_back(i);
            rest.emplace_back(pattern.particles[i].rest);
        }
        tree.reserve(4 * order.size() / leaf_size + 1);
        partition(0, pattern.count);

        order_index.resize(pattern.count);
        for (uint i = 0; i < order.size(); ++i)
            order_index[order[i]] = i;

        leaves.resize(tree.size() / 2 + 1);
        uint leaf = 0;
        for (auto& node : tree)
        {
            if (node.count <= leaf_size)
                node.leaf = leaf++;
        }
    }

    void partition(uint begin, uint count)
    {
        auto index = tree.size();
        tree.push_back({{}, begin, count, 0, 0});
        if (count > partition_size)
        {
            AABox bounds;
            for (uint i = begin; i < begin + count; ++i)
                bounds.Encapsulate(rest[order[i]]);

            auto axis = bounds.GetSize().GetHighestComponentIndex();
            auto first = order.begin() + begin;
            auto middle = count / 2;
            std::nth_element(first, first + middle, first + count, [&](uint a, uint b)
            {
                return rest[a][axis] < rest[b][axis];
            });

            // Retain the last partition for contact order, but test both halves together.
            if (count > leaf_size)
            {
                partition(begin, middle);
                partition(begin + middle, count - middle);
            }
        }

        tree[index].end = static_cast<uint>(tree.size());
    }

    void refit(const particles& vertices)
    {
        for (size_t i = tree.size(); i-- > 0;)
        {
            auto& node = tree[i];
            if (node.count > leaf_size)
            {
                const auto& left = tree[i + 1];
                node.bounds = left.bounds;
                node.bounds.Encapsulate(tree[left.end].bounds);
            }
            else
            {
                auto& leaf = leaves[node.leaf];
                node.bounds = AABox();
                for (uint j = 0; j < node.count; ++j)
                {
                    Vec3 point = vertices[order[node.begin + j]].mPosition;
                    node.bounds.Encapsulate(point);
                    auto& batch = leaf[j / simd::width];
                    batch.x[j % simd::width] = point.GetX();
                    batch.y[j % simd::width] = point.GetY();
                    batch.z[j % simd::width] = point.GetZ();
                }
            }
        }
    }

    static JPH_INLINE uint point_bit(uint offset)
    {
        // Unsigned subtraction also rejects indices before this leaf.
        return static_cast<uint>(offset < leaf_size) << (offset % leaf_size);
    }

    template <class Visitor>
    void visit(const particles& vertices, AABox bounds, Visitor test, const uint* face_vertices = nullptr) const
    {
        uint face_a = 0, face_b = 0, face_c = 0;

        if (face_vertices)
        {
            face_a = order_index[face_vertices[0]];
            face_b = order_index[face_vertices[1]];
            face_c = order_index[face_vertices[2]];
        }

        const auto* nodes = tree.data();
        const auto count = static_cast<uint>(tree.size());
        // A face query contains its own vertices, so it always intersects the root.
        for (uint i = face_vertices && count > 1 ? 1 : 0; i < count;)
        {
            const auto& node = nodes[i];
            if (!node.overlaps(bounds))
            {
                i = node.end;
                continue;
            }
            ++i;
            if (node.count > leaf_size)
                continue;

            uint hits = contained_points(leaves[node.leaf], bounds) & ((1u << node.count) - 1);

            if (face_vertices)
                hits &= ~(point_bit(face_a - node.begin) | point_bit(face_b - node.begin) | point_bit(face_c - node.begin));

            // Contact corrections depend on the original leaf order.
            while (hits)
            {
                auto id = order[node.begin + CountTrailingZeros(hits)];
                test(id, vertices[id].mPosition);
                hits &= hits - 1;
            }
        }
    }

    void find_folds(fold_range& range) const
    {
        range.contacts.clear();
        const auto& vertices = *range.vertices;
        const float neighborhood = long_panel ? .015f : .025f;
        for (unsigned index = range.begin; index < range.end; ++index)
        {
            const auto* ids = range.mesh->mFaces[index].mVertex;
            Vec3 a = vertices[ids[0]].mPosition;
            Vec3 b = vertices[ids[1]].mPosition;
            Vec3 c = vertices[ids[2]].mPosition;
            AABox box = AABox::sFromTwoPoints(a, b);
            box.Encapsulate(c);
            box.ExpandBy(Vec3::sReplicate(search));
            visit(vertices, box, [&](uint id, Vec3Arg point)
            {
                uint feature;
                Vec3 delta = -ClosestPoint::GetClosestPointOnTriangle(a - point, b - point, c - point, feature);
                float distance_squared = delta.LengthSq();
                if (distance_squared >= Square(search))
                    return;

                float u, v, w;
                Vec3 closest = point - delta;
                if (!ClosestPoint::GetBaryCentricCoordinates(a - closest, b - closest, c - closest, u, v, w))
                    return;

                // Preserve sewn neighbors and narrow pleats already touching in the source.
                Vec3 offset = rest[id] - rest[ids[0]] * u - rest[ids[1]] * v - rest[ids[2]] * w;
                if (offset.LengthSq() < Square(neighborhood))
                    return;

                Vec3 normal = distance_squared <= FLT_MIN ? (b - a).Cross(c - a).NormalizedOr(Vec3::sZero()) : delta / std::sqrt(distance_squared);
                range.contacts.push_back({id, ids[0], ids[1], ids[2], normal, u, v, w});
            }, ids);
        }
    }

    void prepare(const particles& vertices, const surface_settings& mesh, const surface_pose& pose)
    {
        refit(vertices);
        obstacles.clear();
        limbs.clear();
        if (pose.capsules)
        {
            constexpr auto limb_reach = .08f;
            for (uint i = 0; i < pose.capsules->size(); ++i)
            {
                const auto& limb = (*pose.capsules)[i];
                AABox box = AABox::sFromTwoPoints(limb.start, limb.start + limb.axis);
                box.ExpandBy(Vec3::sReplicate(limb.radius + limb_reach));
                visit(vertices, box, [&](uint id, Vec3Arg)
                {
                    if (vertices[id].mInvMass)
                        limbs.push_back({id, i});
                });
            }
        }

        const unsigned count = vertices.size() < aa::job_queue::parallel_particles ? 1 : slices;
        std::array<fold_range*, slices> batch;
        for (unsigned i = 0; i < count; ++i)
        {
            auto& range = ranges[i];
            range.fabric = this;
            range.vertices = &vertices;
            range.mesh = &mesh;
            range.begin = static_cast<unsigned>(mesh.mFaces.size() * i / count);
            range.end = static_cast<unsigned>(mesh.mFaces.size() * (i + 1) / count);
            batch[i] = &range;
        }

        if (count == 1)
            find_folds(ranges.front());
        else
            aa::jobs->run_batch<true>(batch, fold_range::search_faces);

        for (uint index = 0; index < pose.stage_count; ++index)
        {
            const auto& face = pose.stage[index];
            AABox box = AABox::sFromTwoPoints(face.a, face.b);
            box.Encapsulate(face.c);
            constexpr auto reach = .05f;
            box.ExpandBy(Vec3::sReplicate(reach));
            visit(vertices, box, [&](uint id, Vec3Arg point)
            {
                if (!vertices[id].mInvMass)
                    return;

                float gap = (point - face.a).Dot(face.normal);
                if (std::abs(gap) <= reach && face.covers(point, reach))
                    obstacles.push_back({id, index, gap, point});
            });
        }
    }

    void resolve_folds(particles& vertices, const std::vector<fold>& folds) const
    {
        const float layer_gap = long_panel ? .005f : .0025f;
        for (const auto& contact : folds)
        {
            auto& point = vertices[contact.point];
            auto& a = vertices[contact.a];
            auto& b = vertices[contact.b];
            auto& c = vertices[contact.c];
            Vec3 delta = point.mPosition - a.mPosition * contact.u - b.mPosition * contact.v - c.mPosition * contact.w;
            float distance = delta.Dot(contact.normal);
            if (distance >= layer_gap || (delta - contact.normal * distance).LengthSq() > Square(search))
                continue;

            float mass = point.mInvMass + a.mInvMass * Square(contact.u) + b.mInvMass * Square(contact.v) + c.mInvMass * Square(contact.w);
            if (!mass)
                continue;

            Vec3 correction = contact.normal * ((layer_gap - distance) / mass);
            point.mPosition += correction * point.mInvMass;
            a.mPosition -= correction * (a.mInvMass * contact.u);
            b.mPosition -= correction * (b.mInvMass * contact.v);
            c.mPosition -= correction * (c.mInvMass * contact.w);

            Vec3 relative = point.mVelocity - a.mVelocity * contact.u - b.mVelocity * contact.v - c.mVelocity * contact.w;
            float approach = relative.Dot(contact.normal);
            if (approach >= 0)
                continue;

            Vec3 impulse = contact.normal * (approach / mass);
            point.mVelocity -= impulse * point.mInvMass;
            a.mVelocity += impulse * (a.mInvMass * contact.u);
            b.mVelocity += impulse * (b.mInvMass * contact.v);
            c.mVelocity += impulse * (c.mInvMass * contact.w);
        }
    }

    static void resolve_surface(cloth_solver::particle& vertex, Vec3Arg normal, float depth)
    {
        constexpr auto friction = .65f;
        vertex.mPosition += normal * depth;
        float speed = vertex.mVelocity.Dot(normal);
        if (speed >= 0)
            return;

        vertex.mVelocity -= normal * speed;
        float slip = vertex.mVelocity.Length();
        if (slip > 0)
            vertex.mVelocity *= std::max(0.f, 1.f + friction * speed / slip);
    }

    void solve(particles& vertices, const surface_pose& pose) const
    {
        // Corrections are order dependent. Consume the disjoint face ranges in source order.
        for (const auto& range : ranges)
            resolve_folds(vertices, range.contacts);

        for (const auto& contact : limbs)
        {
            auto& vertex = vertices[contact.point];
            const auto& limb = (*pose.capsules)[contact.capsule];
            float along = std::clamp((vertex.mPosition - limb.start).Dot(limb.projection), 0.f, 1.f);
            Vec3 center = limb.start + limb.axis * along;
            Vec3 radial = vertex.mPosition - center;
            float radius = limb.radius + thickness;
            float distance_squared = radial.LengthSq();
            if (distance_squared >= radius * radius)
                continue;

            Vec3 normal = distance_squared <= FLT_MIN ? Vec3::sAxisX() : radial / std::sqrt(distance_squared);
            vertex.mPosition = center + normal * radius;
            vertex.mVelocity -= normal * std::min(0.f, normal.Dot(vertex.mVelocity));
        }

        for (const auto& contact : obstacles)
        {
            auto& vertex = vertices[contact.point];
            const auto& face = pose.stage[contact.face];
            Vec3 point = vertex.mPosition;
            Vec3 normal = contact.start_gap < 0 ? -face.normal : face.normal;
            float gap = (point - face.a).Dot(normal);
            if (gap >= thickness)
                continue;

            // Test the crossing point, not the end of the step, when sliding past a rim.
            Vec3 probe = point;
            if (gap < 0)
            {
                float distance = std::abs(contact.start_gap);
                probe = interpolate(contact.start, point, distance / (distance - gap));
            }

            uint feature;
            Vec3 nearest = ClosestPoint::GetClosestPointOnTriangle(face.a - probe, face.b - probe, face.c - probe, feature);
            if (nearest.LengthSq() > Square(thickness) || (gap < 0 && feature != 7))
                continue;

            if (feature != 7 && gap >= 0)
            {
                gap = nearest.Length();
                normal = -nearest.NormalizedOr(normal);
            }

            resolve_surface(vertex, normal, thickness - gap);
        }
    }
};
