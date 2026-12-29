using surface_settings = SoftBodySharedSettings;

namespace
{
    constexpr ObjectLayer garment_layer = 0;
    constexpr double max_step = 1.0 / 240;
    constexpr auto contacts_per_leg = 5;
    constexpr auto thigh_start = .24f;
    constexpr auto thigh_end = .82f;

    #include "surface_settings.inl"

    struct capsule
    {
        Float3 start;
        Float3 end;
        float start_radius;
        float end_radius;
    };

    struct stage_face
    {
        Vec3 a, b, c, normal;

        bool covers(Vec3Arg point, float margin) const
        {
            uint feature;
            Vec3 closest = ClosestPoint::GetClosestPointOnTriangle(a - point, b - point, c - point, feature);

            return closest.LengthSq() <= Square(margin);
        }
    };

    struct stage_capsule
    {
        Vec3 start, axis, projection;
        float radius;
    };

    struct surface_pose
    {
        Float3 translation;
        Float4 rotation;
        capsule contacts[collider_count];
        Float3 wind {};
        const stage_face* stage = nullptr;
        size_t stage_count = 0;
        const std::vector<stage_capsule>* capsules = nullptr;

        surface_pose between(const surface_pose& from, float weight) const
        {
            // Stage storage belongs to the current submission only.
            surface_pose pose = *this;
            interpolate(Vec3(from.translation), Vec3(translation), weight).StoreFloat3(&pose.translation);
            Quat(from.rotation).SLERP(Quat(rotation), weight).StoreFloat4(&pose.rotation);
            for (auto i = 0; i < collider_count; ++i)
            {
                interpolate(Vec3(from.contacts[i].start), Vec3(contacts[i].start), weight).StoreFloat3(&pose.contacts[i].start);
                interpolate(Vec3(from.contacts[i].end), Vec3(contacts[i].end), weight).StoreFloat3(&pose.contacts[i].end);
            }

            return pose;
        }
    };

    template <uint Buckets>
    struct layers final : BroadPhaseLayerInterface, ObjectVsBroadPhaseLayerFilter, ObjectLayerPairFilter
    {
        uint GetNumBroadPhaseLayers() const override
        {
            return Buckets;
        }

        BroadPhaseLayer GetBroadPhaseLayer(ObjectLayer layer) const override
        {
            return BroadPhaseLayer(static_cast<uint8>(layer % Buckets));
        }

        #if defined(JPH_EXTERNAL_PROFILE) || defined(JPH_PROFILE_ENABLED)
        const char* GetBroadPhaseLayerName(BroadPhaseLayer) const override
        {
            return Buckets == 1 ? "Garment" : "Secondary";
        }
        #endif

        bool ShouldCollide(ObjectLayer layer, BroadPhaseLayer bucket) const override
        {
            return GetBroadPhaseLayer(layer) == bucket;
        }

        bool ShouldCollide(ObjectLayer cloth, ObjectLayer collider) const override
        {
            return cloth == collider;
        }
    };

    // CustomUpdate queries the entire broad phase. Keep each surface and its scratch
    // storage independent so any campus worker can advance it without shared writes.
    struct surface_world
    {
        PhysicsSystem physics;
        TempAllocatorImpl scratch {sizeof(Mat44)};

        surface_world()
        {
            static layers<1> layers;
            constexpr uint minimum_rigid_cache = 4;
            physics.Init(collider_count, 1, minimum_rigid_cache, minimum_rigid_cache, layers, layers, layers);
        }
    };

    #include "deformation.inl"

    #include "fabric_contacts.inl"
    #include "seat_contact.inl"

    struct garment_simulation
    {
        std::vector<surface_draw> draws;
        static constexpr auto fabric_damping = 8.f;
        static constexpr auto recovery_damping = 18.f;
        static constexpr auto recovery_seconds = .6f;
        static constexpr auto wind_fade_seconds = .15f;
        Vec3 last_wind_acceleration = Vec3::sZero();
        float calm_seconds = recovery_seconds;
        Vec3 lower = Vec3::sZero();
        Vec3 upper = Vec3::sZero();
        Vec3 previous_lower = Vec3::sZero();
        Vec3 previous_upper = Vec3::sZero();
        std::optional<surface_world> world;
        cloth_solver::surface_step solver;
        Body* body;
        std::array<BodyID, collider_count> contacts;
        surface_pose previous;
        int render_count;
        bool initial = true;
        bool folded;
        bool pivoting;
        surface_drape fit;
        std::optional<seat_contact> seat;
        fabric_contacts fabric;
        JPH::Ref<surface_settings> staged;
        float radial_stiffness;
        std::vector<Float3> radial_directions;
        std::vector<int> hem_vertices;
        static constexpr auto fabric_radius = .008f;
        // DEVIATION: original particle clearance also applied to long panels. Allow for edges spanning a bent knee between samples.
        static constexpr auto contact_band = 2 * fabric_radius;

        garment_simulation(const surface_pattern& pattern, const surface_pose& pose) : previous(pose), render_count(pattern.count), folded(pattern.waist_only), fabric(pattern)
        {
            configure(pattern, pose);
        }

        void configure(const surface_pattern& pattern, const surface_pose& pose)
        {
            fit = pattern.drape;
            constexpr auto dress_stiffness = 42.f;
            auto supported = false;
            if (pose.stage_count || fit == surface_drape::seated)
            {
                seat.emplace(pose);
                supported = seat->on_stage(pose);
                if (!supported && fit != surface_drape::seated)
                    seat.reset();
            }

            const float depth = seat && !supported ? 0.f : panel_depth(pattern);
            const float blend = panel_blend(depth);
            radial_stiffness = dress_stiffness * blend;
            pivoting = fit == surface_drape::pivot && !pattern.waist_only && !seat && blend == 0;
            if (fit != surface_drape::normal && !seat && !folded && blend == 0)
            {
                constexpr auto hem_start = .8f;
                const float cutoff = -depth * hem_start;
                for (auto i = 0; i < pattern.count; ++i)
                {
                    if (pattern.particles[i].freedom > 0 && fabric.rest[i].GetY() < cutoff)
                        hem_vertices.push_back(i);
                }
            }

            if (blend > 0)
            {
                radial_directions.resize(pattern.count);
                for (auto i = 0; i < pattern.count; ++i)
                {
                    const auto& rest = pattern.particles[i].rest;
                    Vec3(rest.x, 0, rest.z).NormalizedOr(Vec3::sZero()).StoreFloat3(&radial_directions[i]);
                }
            }

            JPH::Ref<surface_settings> settings;
            if (seat)
            {
                // Stage contact changes the rest pose before constraints are generated.
                settings = build_surface(pattern, fit == surface_drape::seated && !supported);
                seat->drape(*settings, pose);
                constrain_surface(*settings, pattern, supported ? 0.f : blend);
                if (supported)
                {
                    staged = settings;
                    seat.reset();
                }
            }
            else if (pattern.prepared)
            {
                settings = pattern.prepared;
            }
            else
            {
                settings = free_surface(pattern, blend);
            }

            create_bodies(settings, pose);
            prepare(solver, *static_cast<SoftBodyMotionProperties*>(body->GetMotionProperties()));
        }

        const surface_settings& topology() const
        {
            return *static_cast<const SoftBodyMotionProperties*>(body->GetMotionProperties())->GetSettings();
        }

        void set_stride(bool running)
        {
            // Keep the moving particles and change only the material in the active solver packets.
            using namespace simd;
            static const auto stride = material(false, stride_stiffness);
            static const auto normal = material(false, 0);
            const auto& next = running ? stride : normal;
            const auto& prior = running ? normal : stride;
            for (auto& edge : solver.edges)
            {
                lane stretch = equal(load_values(edge.compliance), splat(prior.mCompliance));
                store_values(edge.compliance, select(stretch, splat(next.mCompliance), splat(next.mShearCompliance)));
            }

            const auto& rest = fabric.rest;
            for (auto& bend : solver.packets)
            {
                for (unsigned i = 0; i < width; ++i)
                    bend.compliance[i] = next.mBendCompliance * bend_scale(rest[bend.vertex[0][i]], rest[bend.vertex[1][i]], rest[bend.vertex[2][i]], rest[bend.vertex[3][i]]);
            }
        }

        void redrape(surface_drape next, const surface_pose& pose)
        {
            if (!seat && !staged && next != surface_drape::seated)
            {
                const bool short_panel = !folded && radial_stiffness == 0;
                const bool stride_changed = short_panel && (fit == surface_drape::stride) != (next == surface_drape::stride);
                if (!stride_changed || !solver.packets.empty())
                {
                    if (stride_changed)
                        set_stride(next == surface_drape::stride);

                    pivoting = short_panel && next == surface_drape::pivot;
                    fit = next;

                    return;
                }
            }

            // Recover the reduced pattern from the bound sheet. The renderer and contact tree keep the same indices.
            const auto& mesh = topology();
            std::vector<surface_particle> particles(render_count);
            const float travel = seat ? seated_travel : free_travel;
            for (const auto& skin : mesh.mSkinnedConstraints)
            {
                auto& particle = particles[skin.mVertex];
                fabric.rest[skin.mVertex].StoreFloat3(&particle.rest);
                particle.freedom = skin.mMaxDistance / travel;
            }

            std::vector<uint32> indices;
            indices.reserve(mesh.mFaces.size() * 3);
            for (const auto& face : mesh.mFaces)
                indices.insert(indices.end(), face.mVertex, face.mVertex + 3);

            restart(pose);
            seat.reset();
            staged = nullptr;
            solver = {};
            hem_vertices.clear();
            configure({particles.data(), indices.data(), render_count, static_cast<int>(indices.size()), folded, next}, pose);
        }

        void restart(const surface_pose& pose)
        {
            destroy_bodies();
            previous = pose;
            initial = true;
            last_wind_acceleration = Vec3::sZero();
            calm_seconds = recovery_seconds;
        }

        void recreate(const surface_pose& pose)
        {
            RefConst<surface_settings> settings = &topology();
            restart(pose);
            create_bodies(settings, pose);
            if (seat)
                seat.emplace(pose);
        }

        void create_bodies(const surface_settings* surface, const surface_pose& pose)
        {
            auto& bodies = world.emplace().physics.GetBodyInterfaceNoLock();
            SoftBodyCreationSettings settings(surface, RVec3::sZero(), Quat::sIdentity(), garment_layer);
            settings.mUpdatePosition = false;
            settings.mAllowSleeping = false;
            settings.mNumIterations = 3;
            settings.mLinearDamping = fabric_damping;
            settings.mMaxLinearVelocity = 18.0f;
            settings.mFriction = 0.15f;
            settings.mVertexRadius = radial_stiffness > 0 && !staged ? contact_band : fabric_radius;

            body = bodies.CreateSoftBodyWithoutID(settings);
            for (auto i = 0; i < collider_count; ++i)
            {
                const capsule& contact = pose.contacts[i];
                float half_height = std::max(0.00001f, (Vec3(contact.end) - Vec3(contact.start)).Length() * 0.5f);
                TaperedCapsuleShapeSettings shape(half_height, contact.end_radius, contact.start_radius);
                BodyCreationSettings capsule(shape.Create().Get(), RVec3::sZero(), Quat::sIdentity(), EMotionType::Kinematic, garment_layer);
                contacts[i] = bodies.CreateAndAddBody(capsule, EActivation::DontActivate);
            }
        }

        ~garment_simulation()
        {
            destroy_bodies();
        }

        void destroy_bodies()
        {
            auto& bodies = world->physics.GetBodyInterfaceNoLock();
            for (auto i = 0; i < collider_count; ++i)
            {
                BodyID id = contacts[i];
                bodies.RemoveBody(id);
                bodies.DestroyBody(id);
            }
            bodies.DestroyBodyWithoutID(body);
        }

        void limit_stretch(SoftBodyMotionProperties& motion)
        {
            // Jolt resolves collisions last. Opposing thigh contacts can pull neighboring vertices apart.
            constexpr auto max_stretch = 1.12f;
            constexpr auto passes = 3;
            auto& vertices = motion.GetVertices();
            for (auto pass = 0; pass < passes; ++pass)
            {
                auto changed = false;
                auto limit_edge = [&](uint first, uint second, float limit)
                {
                    auto& a = vertices[first];
                    auto& b = vertices[second];
                    auto delta = b.mPosition - a.mPosition;
                    float distance_squared = delta.LengthSq();
                    float weight = a.mInvMass + b.mInvMass;
                    if (distance_squared <= limit * limit || !weight)
                        return;

                    auto correction = delta * ((1 - limit / std::sqrt(distance_squared)) / weight);
                    a.mPosition += correction * a.mInvMass;
                    b.mPosition -= correction * b.mInvMass;
                    changed = true;
                };

                if (solver.edges.empty())
                {
                    for (const auto& edge : motion.GetSettings()->mEdgeConstraints)
                        limit_edge(edge.mVertex[0], edge.mVertex[1], edge.mRestLength * max_stretch);
                }
                else
                {
                    using namespace cloth_solver;
                    for (const auto& batch : solver.edges)
                    {
                        auto a = gather(vertices.data(), batch.vertex[0]);
                        auto b = gather(vertices.data(), batch.vertex[1]);
                        auto delta = subtract(b.xyz, a.xyz);
                        auto limits = product_of(load_values(batch.rest), splat(max_stretch));
                        auto stretched = greater(dot(delta, delta), product_of(limits, limits));
                        #if defined(JPH_USE_NEON)
                        if (!any_lane(stretched))
                            continue; unsigned mask = UVec4(vreinterpretq_u32_f32(stretched)).GetTrues();
                        #else
                        unsigned mask = _mm256_movemask_ps(stretched);
                        #endif
                        for (; mask; mask &= mask - 1)
                        {
                            unsigned i = CountTrailingZeros(mask);
                            // A shared vertex inside a packet can only be a repeated padding lane.
                            if (i && batch.vertex[0][i] == batch.vertex[0][i - 1])
                                break;

                            limit_edge(batch.vertex[0][i], batch.vertex[1][i], batch.rest[i] * max_stretch);
                        }
                    }
                }

                if (!changed)
                    break;
            }
        }

        void place_contact(int i, Vec3Arg start, Vec3Arg end)
        {
            Quat rotation = Quat::sFromTo(Vec3::sAxisY(), (end - start).NormalizedOr(Vec3::sAxisY()));
            world->physics.GetBodyInterfaceNoLock().SetPositionAndRotationWhenChanged(contacts[i], (start + end) * 0.5f, rotation, EActivation::DontActivate);
        }

        void drape_floor(SoftBodyMotionProperties& motion, const surface_pose& pose)
        {
            // DEVIATION: a low starting pose can put the hem below the floor before the first collision query.
            constexpr auto level_normal = .999f;
            const Vec3 waist(pose.translation);
            const float ankle = std::min(pose.contacts[contacts_per_leg - 1].start.y, pose.contacts[2 * contacts_per_leg - 1].start.y);
            for (size_t i = 0; i < pose.stage_count; ++i)
            {
                const auto& face = pose.stage[i];
                if (std::abs(face.normal.GetY()) < level_normal || face.a.GetY() > ankle || face.a.GetY() >= waist.GetY())
                    continue;

                for (auto& vertex : motion.GetVertices())
                {
                    Vec3 point = vertex.mPosition;
                    float rise = (face.a - point).Dot(face.normal) / face.normal.GetY() + fabric_contacts::thickness;
                    if (!vertex.mInvMass || rise <= 0)
                        continue;

                    Vec3 axis = point - waist;
                    axis.SetY(0);
                    Vec3 spread = point + Vec3::sAxisY() * rise + axis.NormalizedOr(Vec3::sZero()) * rise;
                    if (face.covers(spread, fabric_contacts::thickness * 2))
                        vertex.mPosition = spread;
                }
            }
        }

        void drape(SoftBodyMotionProperties& motion, const surface_pose& pose)
        {
            // DEVIATION: the original sweep rotated the whole leg around the hip. Start both segments inside long dresses so a bent knee cannot trap the panel.
            constexpr auto shin_start = 2;
            constexpr auto shin_end = 3;
            const bool long_panel = radial_stiffness > 0;
            Vec3 down = Quat(pose.rotation) * -Vec3::sAxisY();
            if (long_panel)
            {
                // DEVIATION: rotating the hem with the pelvis left dresses raised even at rest. Hang the lower panel vertically.
                constexpr auto hip_depth = .28f;
                Quat level = Quat::sFromTo(down, -Vec3::sAxisY());
                Vec3 hip(pose.translation);
                for (auto& vertex : motion.GetVertices())
                {
                    if (!vertex.mInvMass)
                        continue;

                    Vec3 offset = vertex.mPosition - hip;
                    float depth = offset.Dot(down);
                    vertex.mPosition = interpolate(vertex.mPosition, hip + level * offset, std::clamp(depth / hip_depth, 0.f, 1.f));
                }
                down = -Vec3::sAxisY();
            }

            Quat thighs[2], shins[2];
            Vec3 hips[2];
            constexpr auto minimum_bend = .5f;
            constexpr auto minimum_panel_bend = .22f;
            constexpr auto thigh_step = .07f;
            constexpr auto full_leg_step = .018f;
            float bend = 0;
            for (auto leg = 0; leg < 2; ++leg)
            {
                const auto* shapes = pose.contacts + leg * contacts_per_leg;
                const auto& thigh = shapes[0];
                Vec3 axis = Vec3(thigh.end) - Vec3(thigh.start);
                hips[leg] = Vec3(thigh.start) - axis * (thigh_start / (thigh_end - thigh_start));
                thighs[leg] = Quat::sFromTo(axis.NormalizedOr(down), down);
                float cosine = std::abs(thighs[leg].GetW());
                if (long_panel)
                {
                    Vec3 shin = Vec3(shapes[shin_end].end) - Vec3(shapes[shin_start].start);
                    shins[leg] = Quat::sFromTo(shin.NormalizedOr(down), down);
                    cosine = std::min(cosine, std::abs(shins[leg].GetW()));
                }

                bend = std::max(bend, 2.f * std::acos(std::min(1.f, cosine)));
            }
            if (bend < (long_panel ? minimum_panel_bend : minimum_bend))
                return;

            const auto& pelvis = pose.contacts[collider_count - 1];
            place_contact(collider_count - 1, Vec3(pelvis.start), Vec3(pelvis.end));
            constexpr auto sweep_interval = 4;
            auto steps = static_cast<int>(std::ceil(bend / (long_panel ? full_leg_step : thigh_step)));
            for (auto step = 1; step <= steps; ++step)
            {
                float fraction = static_cast<float>(step) / steps;
                for (auto leg = 0; leg < 2; ++leg)
                {
                    Quat turn = thighs[leg].SLERP(Quat::sIdentity(), fraction);
                    int first = leg * contacts_per_leg;
                    Vec3 pivot = hips[leg];
                    Vec3 origin = hips[leg];
                    for (auto i = 0; i < contacts_per_leg; ++i)
                    {
                        const auto& shape = pose.contacts[first + i];
                        if (long_panel && i == shin_start)
                        {
                            Vec3 knee(shape.start);
                            origin = pivot + turn * (knee - pivot);
                            pivot = knee;
                            turn = shins[leg].SLERP(Quat::sIdentity(), fraction);
                        }

                        place_contact(first + i, origin + turn * (Vec3(shape.start) - pivot), origin + turn * (Vec3(shape.end) - pivot));
                    }
                }

                if (long_panel && (step - 1) % sweep_interval == 0)
                    fabric.prepare(motion.GetVertices(), topology(), pose);

                solver.advance(motion, max_step, *body, world->physics);
                limit_stretch(motion);
                if (long_panel)
                    fabric.solve(motion.GetVertices(), pose);
            }
            for (auto& vertex : motion.GetVertices())
                vertex.mVelocity = Vec3::sZero();
        }

        void release_folds(const surface_pose& pose, SoftBodyMotionProperties& motion)
        {
            constexpr auto upright = .7f;
            constexpr auto cut_cosine = .7f;
            auto cut = false;
            for (auto leg = 0; leg < 2; ++leg)
            {
                const auto& thigh = pose.contacts[leg * contacts_per_leg];
                Vec3 axis = Vec3(thigh.start) - Vec3(thigh.end);
                if (axis.GetY() < upright * axis.Length())
                    return;

                const auto& last = previous.contacts[leg * contacts_per_leg];
                Vec3 before = Vec3(last.start) - Vec3(last.end);
                if (before.Dot(axis) < cut_cosine * before.Length() * axis.Length())
                    cut = true;
            }

            // Each sheet owns its settings. Restore the material lengths when the actor
            // stands up. Only an abrupt pose cut requires re-seeding the particles.
            for (auto i = 0; i < render_count; ++i)
                fabric.rest[i].StoreFloat3(&staged->mVertices[i].mPosition);
            staged->CalculateEdgeLengths();
            staged->CalculateBendConstraintConstants();
            staged = nullptr;
            if (radial_stiffness > 0)
                motion.SetVertexRadius(contact_band);

            solver = {};
            prepare(solver, motion);
            if (cut)
            {
                previous = pose;
                initial = true;
            }
        }

        int contact_steps(const surface_pose& pose, double delta) const
        {
            if (delta <= 0)
                return 0;

            // DEVIATION: fixed substeps let fast limbs cross the contact band. Bound extra work during abrupt pose changes.
            constexpr auto maximum_multiplier = 3;
            const auto steps = static_cast<int>(std::ceil(static_cast<float>(delta / max_step)));
            float travel_squared = 0;
            for (auto i = 0; i < collider_count; ++i)
            {
                const auto& from = previous.contacts[i];
                const auto& to = pose.contacts[i];
                travel_squared = std::max(travel_squared, (Vec3(to.start) - Vec3(from.start)).LengthSq());
                travel_squared = std::max(travel_squared, (Vec3(to.end) - Vec3(from.end)).LengthSq());
            }

            if (travel_squared <= Square(steps * contact_band))
                return steps;

            return static_cast<int>(std::ceil(std::min(std::sqrt(travel_squared) / contact_band, static_cast<float>(steps * maximum_multiplier))));
        }

        void advance(const surface_pose& pose, double delta, Float3* output, const Float3* history)
        {
            auto& physics = world->physics;
            constexpr auto gravity = 9.81f;
            constexpr auto fabric_response = .55f;
            Vec3 acceleration = Vec3(pose.wind) * (fabric_response * gravity);
            if (!acceleration.IsNearZero())
            {
                last_wind_acceleration = acceleration;
                calm_seconds = 0;
            }
            else if (initial)
            {
                calm_seconds = recovery_seconds;
            }
            else if (calm_seconds < recovery_seconds)
            {
                calm_seconds += static_cast<float>(delta);
                if (calm_seconds < wind_fade_seconds)
                {
                    float t = calm_seconds / wind_fade_seconds;
                    acceleration = last_wind_acceleration * (1 - t * t * (3 - 2 * t));
                }
            }

            physics.SetGravity(Vec3(0, -gravity, 0) + acceleration);
            auto& motion = *static_cast<SoftBodyMotionProperties*>(body->GetMotionProperties());
            if (staged)
                release_folds(pose, motion);

            constexpr auto panel_damping = 15.f;
            fabric.long_panel = radial_stiffness > 0 && !staged;
            const float damping = fabric.long_panel ? panel_damping : fabric_damping;
            motion.SetLinearDamping(calm_seconds > 0 && calm_seconds < recovery_seconds ? recovery_damping : damping);
            Mat44 target = Mat44::sRotationTranslation(Quat(pose.rotation), Vec3(pose.translation));
            constexpr auto fabric_response_time = .032f;
            float retention = initial ? 0.f : std::exp(-static_cast<float>(delta) / fabric_response_time);
            if (initial)
            {
                motion.SkinVertices(Mat44::sIdentity(), &target, 1, true, world->scratch);
                if (seat || staged)
                {
                    if (seat)
                    {
                        seat->engage(motion.GetVertices(), pose);
                        seat->resolve(motion.GetVertices());
                    }
                    if (staged)
                        seat_contact(pose).place_above(motion.GetVertices(), pose);

                    fabric.prepare(motion.GetVertices(), topology(), pose);
                    for (auto i = 0; i < collider_count; ++i)
                        place_contact(i, Vec3(pose.contacts[i].start), Vec3(pose.contacts[i].end));

                    constexpr auto settle_steps = 16;
                    for (auto step = 0; step < settle_steps; ++step)
                    {
                        constexpr auto refresh_interval = 4;
                        if (step && step % refresh_interval == 0)
                            fabric.prepare(motion.GetVertices(), topology(), pose);

                        solver.advance(motion, max_step, *body, physics);
                        limit_stretch(motion);
                        fabric.solve(motion.GetVertices(), pose);
                        if (seat)
                            seat->resolve(motion.GetVertices());
                    }

                    for (auto& vertex : motion.GetVertices())
                        vertex.mVelocity = Vec3::sZero();
                }
                else
                {
                    drape(motion, pose);
                    drape_floor(motion, pose);
                }
                initial = false;
            }

            if (seat)
            {
                seat->engage(motion.GetVertices(), pose);
                seat->resolve(motion.GetVertices());
            }

            int steps = contact_steps(pose, delta);
            float duration = steps > 0 ? static_cast<float>(delta / steps) : 0;
            const auto target_rotation = target.GetQuaternion();
            cloth_solver::panel_motion panel;
            if ((fabric.long_panel || pivoting) && steps)
            {
                // DEVIATION: the waistband dragged through the hem on rapid pivots. Share horizontal motion and yaw, leaving pitch and roll free.
                constexpr auto translation_share = .7f;
                // Short pleats need to follow the vertical lunge and turn or the thigh can trap the hem above the hip.
                constexpr auto dress_yaw = .55f;
                constexpr auto pivot_yaw = .88f;
                panel.carry = true;
                panel.directions = fabric.long_panel ? radial_directions.data() : nullptr;
                panel.impulse = duration * radial_stiffness;
                panel.shift = (target.GetTranslation() - Vec3(previous.translation)) * (translation_share / steps);
                if (fabric.long_panel)
                    panel.shift.SetY(0);

                Quat turn = target_rotation * Quat(previous.rotation).Conjugated();
                float yaw = 2.f * std::atan2(turn.GetY() * (turn.GetW() < 0 ? -1.f : 1.f), std::abs(turn.GetW()));
                panel.twist = Quat::sRotation(Vec3::sAxisY(), yaw * (pivoting ? pivot_yaw : dress_yaw) / steps);
            }

            fabric.prepare(motion.GetVertices(), topology(), pose);
            const bool pull_hem = fit == surface_drape::hanging && !hem_vertices.empty() && calm_seconds >= recovery_seconds;
            constexpr auto contact_interval = 3;
            auto has_contact_planes = false;
            for (auto step = 1; step <= steps; ++step)
            {
                float fraction = static_cast<float>(step) / steps;
                for (auto i = 0; i < collider_count; ++i)
                {
                    const capsule& from = previous.contacts[i];
                    const capsule& to = pose.contacts[i];
                    Vec3 start = interpolate(Vec3(from.start), Vec3(to.start), fraction);
                    Vec3 end = interpolate(Vec3(from.end), Vec3(to.end), fraction);

                    place_contact(i, start, end);
                }
                Quat rotation = Quat(previous.rotation).SLERP(target_rotation, fraction);
                Mat44 anchor = Mat44::sRotationTranslation(rotation, interpolate(Vec3(previous.translation), target.GetTranslation(), fraction));

                if (panel.directions && step > 1 && (step - 1) % contact_interval == 0)
                {
                    // Refit only when a moving fold can outrun the contact search.
                    const float speed_limit_squared = Square(fabric_contacts::search / (duration * contact_interval));
                    for (const auto& vertex : motion.GetVertices())
                    {
                        if (vertex.mVelocity.LengthSq() > speed_limit_squared)
                        {
                            fabric.prepare(motion.GetVertices(), topology(), pose);
                            break;
                        }
                    }
                }

                cloth_solver::anchor_vertices(motion, anchor, panel);

                if (pull_hem)
                {
                    // DEVIATION: the original tilted the hem with the pelvis. Pull only raised pleats toward their hanging depth before contacts.
                    constexpr auto slack = .008f;
                    constexpr auto stiffness = 1200.f;
                    constexpr float max_pull = 4.f * gravity;
                    const float waist = anchor.GetTranslation().GetY() + slack;
                    auto& vertices = motion.GetVertices();
                    for (int i : hem_vertices)
                    {
                        auto& vertex = vertices[i];
                        const float lift = vertex.mPosition.GetY() - waist - fabric.rest[i].GetY();
                        if (lift > 0)
                            vertex.mVelocity -= Vec3::sAxisY() * (duration * std::min(max_pull, stiffness * lift));
                    }
                }

                has_contact_planes = solver.advance(motion, duration, *body, physics);
                fabric.solve(motion.GetVertices(), pose);
                if (seat)
                    seat->resolve(motion.GetVertices());
            }
            if (delta > 0)
                previous = pose;

            if (steps)
                limit_stretch(motion);

            fabric.solve(motion.GetVertices(), pose);
            if (seat)
                seat->resolve(motion.GetVertices());

            Mat44 inverse = target.InversedRotationTranslation();
            // Settle loose raised pleats toward the curved back of the pelvis without pulling on the front panel.
            constexpr auto fold_relaxation = .9f;
            float settle = folded ? std::max(0.f, -target.GetAxisZ().GetY()) * fold_relaxation : 0;
            Vec3 pelvis_start, pelvis_axis, projection;
            float hem_scale = 0;
            float radius = 0;
            if (settle > 0)
            {
                const auto& pelvis = pose.contacts[collider_count - 1];
                pelvis_start = inverse * Vec3(pelvis.start);
                pelvis_axis = inverse * Vec3(pelvis.end) - pelvis_start;
                projection = pelvis_axis / std::max(1e-10f, pelvis_axis.LengthSq());
                radius = pelvis.start_radius + fabric_radius;
                constexpr float full_weight_depth = 2.f / 3.f;
                hem_scale = 1.f / (full_weight_depth * std::min(-radius, pelvis_start.GetY()));
            }

            auto& vertices = motion.GetVertices();
            auto minimum = Vec3::sReplicate(FLT_MAX);
            auto maximum = Vec3::sReplicate(-FLT_MAX);
            for (auto i = 0; i < render_count; ++i)
            {
                Vec3 position = inverse * vertices[i].mPosition;
                // Smooth contact reversals in waist space without delaying the animated waistband.
                if (vertices[i].mInvMass)
                {
                    if (settle > 0 && position.GetZ() < pelvis_start.GetZ())
                    {
                        Vec3 relative = position - pelvis_start;
                        float along = std::clamp(relative.Dot(projection), 0.f, 1.f);
                        Vec3 radial = relative - pelvis_axis * along;
                        float distance = radial.Length();
                        if (distance > radius)
                        {
                            float hem = std::clamp(position.GetY() * hem_scale, 0.f, 1.f);
                            float facing = std::max(0.f, -radial.GetZ() / distance);
                            position.SetZ(position.GetZ() + settle * hem * facing * (distance - radius));
                        }
                    }

                    Vec3 lag = retention > 0 ? (Vec3(history[i]) - position) * retention : Vec3::sZero();
                    // DEVIATION: original smoothing ignored limb contacts; now cap lag in all directions. Reason: tangential lag can stretch an edge through a moving leg.
                    if (has_contact_planes)
                    {
                        const auto& plane = vertices[i].mCollisionPlane;
                        float clearance = plane.SignedDistance(vertices[i].mPosition) - contact_band;

                        if (fabric.long_panel && clearance < 0)
                        {
                            // DEVIATION: stretch limiting could push cloth back through a knee. Keep the contact correction in the simulation as well as the draw pose.
                            Vec3 correction = plane.GetNormal() * -clearance;
                            vertices[i].mPosition += correction;
                            lag = inverse.Multiply3x3(correction);
                        }
                        else if (clearance <= 0)
                        {
                            lag = Vec3::sZero();
                        }
                        else if (lag.LengthSq() > clearance * clearance)
                        {
                            lag *= clearance / lag.Length();
                        }
                    }

                    position += lag;
                }
                position.StoreFloat3(output + i);
                minimum = Vec3::sMin(minimum, position);
                maximum = Vec3::sMax(maximum, position);
            }

            previous_lower = lower;
            previous_upper = upper;
            lower = minimum;
            upper = maximum;
        }
    };
}
