#include "../rig.h"
#include "../jobs.h"
#include "servers/rendering/rendering_device.h"
#include "scene/resources/mesh.h"
#include "scene/resources/3d/skin.h"
#include "servers/rendering/rendering_server.h"
#include <queue>
#include <unordered_set>
#include "surface.inl"
#include "garment_gpu.h"

void aa::release_garment_pipeline()
{
    garment_compute.release();
}

using point3 = Vector3;

struct surface_contact
{
    Vector3 start, end;
    float first_radius, last_radius;
};

struct collider_fit
{
    int bone;
    surface_contact shape;
};

struct simulation_sheet : aa::worker_job
{
    surface_pose input;
    double elapsed = 0;
    bool pending = false;
    std::unique_ptr<garment_gpu> gpu;
    garment_simulation simulation;
    std::vector<Float3> positions;
    struct stream
    {
        uint64_t mesh;
        int surface;
        PackedByteArray bytes;
        Float3* output = nullptr;
    };

    std::vector<stream> streams;

    simulation_sheet(const surface_pattern& pattern, const surface_pose& pose) : worker_job{execute}, simulation(pattern, pose), positions(pattern.count)
    {
        particles = pattern.count;
    }

    static void execute(aa::worker_job* job)
    {
        auto& sheet = *static_cast<simulation_sheet*>(job);
        sheet.simulation.advance(sheet.input, sheet.elapsed, sheet.positions.data());
        for (int i = 0; i < int(sheet.streams.size()); ++i)
            aa_cloth_deform(&sheet.simulation, i, sheet.positions.data(), sheet.streams[i].output);
    }

    ~simulation_sheet()
    {
        if (pending && aa::jobs)
            aa::jobs->finish(*this);
    }
};

#include "garment_fit.h"

Float3 float3(const Vector3& point) { return {point.x, point.y, point.z}; }

struct fit_surface
{
    ::Array arrays;
    PackedVector3Array vertices, normals;
    PackedFloat32Array weights, tangents;
    PackedInt32Array bones, indices;
    int stride = 0;

    bool read(const Mesh& mesh, int surface, int bind_count)
    {
        arrays = mesh.surface_get_arrays(surface);
        if (arrays.size() < Mesh::ARRAY_MAX)
            return false;

        vertices = arrays[Mesh::ARRAY_VERTEX];
        normals = arrays[Mesh::ARRAY_NORMAL];
        weights = arrays[Mesh::ARRAY_WEIGHTS];
        tangents = arrays[Mesh::ARRAY_TANGENT];
        bones = arrays[Mesh::ARRAY_BONES];
        indices = arrays[Mesh::ARRAY_INDEX];
        if (vertices.is_empty() || weights.size() != bones.size() || (!normals.is_empty() && normals.size() != vertices.size()) || (!tangents.is_empty() && tangents.size() != vertices.size() * 4))
            return false;

        stride = int(bones.size() / vertices.size());
        if ((stride != 0 && stride != 4 && stride != 8) || bones.size() != stride * vertices.size())
            return false;

        for (int bone : bones)
            if (unsigned(bone) >= unsigned(bind_count))
                return false;
        for (int index : indices)
            if (unsigned(index) >= unsigned(vertices.size()))
                return false;

        return true;
    }
};

bool fit_skin(AACharacterRig& rig, const Skin& skin, std::vector<Transform3D>& fitted)
{
    bool valid = false;
    fitted.resize(skin.get_bind_count());
    for (int i = 0; i < skin.get_bind_count(); ++i)
    {
        int bone = skin.get_bind_bone(i);
        if (unsigned(bone) < unsigned(rig.get_bone_count()))
        {
            fitted[i] = rig.world < true > (bone) * skin.get_bind_pose(i);
            valid = true;
        }
        else { fitted[i] = Transform3D(); }
    }

    return valid;
}

namespace cloth
{
    enum class mesh_role : int32_t
    {
        none = 0,
        leg = 1,
        lower_leg = 2,
        arm = 3,
        waist = 4,
        row = 5
    };

    struct joint
    {
        mesh_role role;
        int32_t row;
    };

    struct source_mesh
    {
        uint64_t mesh, skin, destination;
        int32_t group, visible, affected;
    };

    struct fit_input
    {
        source_mesh* sources;
        const joint* joints;
        Transform3D world;
        leg_joints left, right;
        int32_t count, bones, hip, capture_count;
    };

    struct diagnostics
    {
        collider_fit* contacts;
        int32_t count;
    };

    static_assert(sizeof(source_mesh) == 40 && offsetof(source_mesh, affected) == 32);
    static_assert(sizeof(joint) == 8 && sizeof(fit_input) == 104 && offsetof(fit_input, left) == 64 && offsetof(fit_input, capture_count) == 100);
    static_assert(sizeof(diagnostics) == 16 && sizeof(collider_fit) == 36);

    void read_body(AACharacterRig& rig, const fit_input& input, source_mesh& source, body_samples& samples)
    {
        auto mesh = ObjectDB::get_instance<Mesh>(ObjectID(source.mesh));
        auto skin = ObjectDB::get_instance<Skin>(ObjectID(source.skin));
        if (!mesh || !skin)
            return;

        int count = skin->get_bind_count();
        std::vector<uint8_t> leg(count);
        auto lower = false, arms = false, lower_leg = false;
        for (auto i = 0; i < count; ++i)
        {
            int bone = skin->get_bind_bone(i);
            if (static_cast<unsigned>(bone) >= static_cast<unsigned>(input.bones))
                continue;

            auto role = input.joints[bone].role;
            leg[i] = role == mesh_role::leg || role == mesh_role::lower_leg;
            lower |= static_cast<bool>(leg[i]);
            arms |= role == mesh_role::arm;
            lower_leg |= role == mesh_role::lower_leg;
            leg[i] |= role == mesh_role::waist;
        }

        if (!lower || (arms && !lower_leg))
            return;

        std::vector<Transform3D> fitted;
        if (!fit_skin(rig, *skin, fitted))
            return;

        auto& target = source.visible ? samples.visible : samples.covered;
        size_t before = target.size();
        for (auto surface = 0; surface < mesh->get_surface_count(); ++surface)
        {
            fit_surface arrays;
            if (!arrays.read(*mesh, surface, count) || !arrays.stride)
                continue;

            for (auto i = 0; i < arrays.vertices.size(); ++i)
            {
                Vector3 position;
                float influence = 0;
                for (int slot = i * arrays.stride; slot < (i + 1) * arrays.stride; ++slot)
                {
                    float weight = arrays.weights[slot];
                    if (weight <= 0)
                        continue;

                    int bind = arrays.bones[slot];
                    position += fitted[bind].xform(arrays.vertices[i]) * weight;
                    if (leg[bind])
                        influence += weight;
                }

                if (influence > .5f)
                    target.push_back(position * metres);
            }
        }

        source.affected = target.size() != before;
    }

    void fit_body(garment_state& state, AACharacterRig& rig, const fit_input& input, const body_samples& samples)
    {
        auto rest = [&](int index) { return rig.world<true>(index).origin * metres; };
        auto left = input.left, right = input.right;
        samples.fit_leg(state.fit.data(), left, {rest(left.hip), rest(left.knee), rest(left.foot)});
        samples.fit_leg(state.fit.data() + contacts_per_leg, right, {rest(right.hip), rest(right.knee), rest(right.foot)});
        state.fit.back() = {input.hip, samples.pelvis(rest(left.hip), rest(right.hip))};
        for (auto& contact : state.fit)
        {
            auto inverse = rig.world<true>(contact.bone).affine_inverse();
            auto& shape = contact.shape;
            shape.start = inverse.xform(shape.start / metres);
            shape.end = inverse.xform(shape.end / metres);
        }
    }

    bool read_pose(garment_state& state, AACharacterRig& rig, const Transform3D& world, surface_pose& pose)
    {
        auto rotation = world.basis.orthonormalized();
        Transform3D frame(rotation.scaled(Vector3(metres, metres, metres)), rotation.xform(state.rest_hip * -metres));
        auto& hip = rig.get_bone_global_pose(state.hip);
        pose.translation = float3(frame.xform(hip.origin));
        auto q = (rotation * hip.basis.orthonormalized()).get_rotation_quaternion();
        pose.rotation = {q.x, q.y, q.z, q.w};

        for (int i = 0; i < collider_count; ++i)
        {
            const auto& fit = state.fit[i];
            auto segment = frame * rig.get_bone_global_pose(fit.bone);
            pose.contacts[i] = {packed(segment.xform(fit.shape.start)), packed(segment.xform(fit.shape.end)), fit.shape.first_radius, fit.shape.last_radius};
        }

        return true;
    }

    struct pending
    {
        uint64_t mesh;
        int surface, stride;
        std::vector<mesh_vertex> vertices;
        std::vector<AABB> bounds;
    };

    struct draw_group
    {
        pattern_mesh mesh;
        std::vector<int> bones;
        std::vector<pending> streams;
        std::vector<source_mesh*> sources;
    };

    struct surface_fit
    {
        const hip_envelope& envelope;
        float pivot, units;
        std::vector<Transform3D> transforms;
        std::vector<int> rows;

        bool skin_vertices(const fit_surface& arrays, std::vector<mesh_vertex>& vertices) const
        {
            auto active = false;
            for (auto i = 0; i < arrays.vertices.size(); ++i)
            {
                Vector3 position;
                Basis basis(0, 0, 0, 0, 0, 0, 0, 0, 0);
                float influence = 0, waist = 0;
                for (int slot = i * arrays.stride; slot < (i + 1) * arrays.stride; ++slot)
                {
                    float weight = arrays.weights[slot];
                    if (weight <= 0)
                        continue;

                    int bind = arrays.bones[slot];
                    position += transforms[bind].xform(arrays.vertices[i]) * weight;
                    for (auto row = 0; row < 3; ++row)
                        basis[row] += transforms[bind].basis[row] * weight;

                    if (rows[bind] > 1)
                        influence += weight;
                    else if (rows[bind] == 1)
                        waist += weight;
                }

                constexpr auto front_slope = .4f;
                if (position.y <= pivot || (!influence && position.y <= pivot + position.z * front_slope))
                    influence += waist;

                Vector3 normal = arrays.normals.is_empty() ? Vector3(0, 1, 0) : arrays.normals[i];
                Vector3 tangent = arrays.tangents.is_empty() ? normal.cross(Vector3(1, 0, 0)) : Vector3(arrays.tangents[i * 4], arrays.tangents[i * 4 + 1], arrays.tangents[i * 4 + 2]);
                float sign = arrays.tangents.is_empty() ? 1 : arrays.tangents[i * 4 + 3];
                if (influence > 0)
                {
                    active = true;
                    normal = basis.xform(normal).normalized();
                    tangent = basis.xform(tangent).normalized();
                }

                vertices[i] = {float3(position * units), influence, float3(normal), {tangent.x, tangent.y, tangent.z, sign}};
            }

            return active;
        }

        void prepare_surface(fit_surface& arrays, std::vector<mesh_vertex>& vertices) const
        {
            auto* positions = arrays.vertices.ptrw();
            auto* joints = arrays.bones.ptrw();
            auto* weights = arrays.weights.ptrw();
            for (auto i = 0; i < arrays.vertices.size(); ++i)
            {
                auto& vertex = vertices[i];
                if (!vertex.influence)
                {
                    vertex.point = float3(positions[i]);
                    continue;
                }

                positions[i] = point(vertex.point) / units;
                joints[i * arrays.stride] = static_cast<int>(transforms.size());
                std::fill_n(weights + i * arrays.stride, arrays.stride, 0.f);
                weights[i * arrays.stride] = 1;
            }

            arrays.arrays[Mesh::ARRAY_VERTEX] = arrays.vertices;
            arrays.arrays[Mesh::ARRAY_BONES] = arrays.bones;
            arrays.arrays[Mesh::ARRAY_WEIGHTS] = arrays.weights;
        }

        bool read_garment(AACharacterRig& rig, const fit_input& input, source_mesh& source, draw_group& group)
        {
            auto mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(source.mesh));
            auto skin = ObjectDB::get_instance<Skin>(ObjectID(source.skin));
            auto destination = ObjectDB::get_instance<ArrayMesh>(ObjectID(source.destination));
            if (!mesh || !skin || !destination || destination == mesh || destination->get_surface_count())
                return false;

            int count = skin->get_bind_count();
            transforms.assign(count, Transform3D());
            rows.assign(count, 0);
            auto inverse = rig.world<true>(input.hip).affine_inverse();
            for (auto i = 0; i < count; ++i)
            {
                int bone = skin->get_bind_bone(i);
                if (static_cast<unsigned>(bone) >= static_cast<unsigned>(input.bones))
                    continue;

                transforms[i] = inverse * rig.world<true>(bone) * skin->get_bind_pose(i);
                auto& joint = input.joints[bone];
                if (joint.role == mesh_role::row)
                {
                    rows[i] = joint.row;
                    group.bones.push_back(bone);
                }
            }

            size_t first_stream = group.streams.size();
            size_t first_point = group.mesh.points.size();
            for (auto surface = 0; surface < mesh->get_surface_count(); ++surface)
            {
                fit_surface arrays;
                if (!arrays.read(*mesh, surface, count))
                    return false;

                bool eligible = arrays.stride && mesh->surface_get_primitive_type(surface) == Mesh::PRIMITIVE_TRIANGLES && arrays.indices.size() % 3 == 0;
                std::vector<mesh_vertex> vertices(eligible ? arrays.vertices.size() : 0);
                uint64_t flags = mesh->surface_get_format(surface) & Mesh::ARRAY_FLAG_USE_8_BONE_WEIGHTS;
                bool active = eligible && skin_vertices(arrays, vertices);
                if (active)
                {
                    envelope.fit(vertices);
                    if (group.mesh.points.size() == first_point || !group.mesh.lining(vertices, first_point))
                        group.mesh.add(vertices, arrays.indices.ptr(), static_cast<int>(arrays.indices.size()));

                    prepare_surface(arrays, vertices);
                    flags |= Mesh::ARRAY_FLAG_USE_DYNAMIC_UPDATE;
                }

                destination->add_surface_from_arrays(mesh->surface_get_primitive_type(surface), arrays.arrays, mesh->surface_get_blend_shape_arrays(surface), Dictionary(), flags);
                if (destination->get_surface_count() != surface + 1)
                    return false;

                destination->surface_set_material(surface, mesh->surface_get_material(surface));
                if (active)
                {
                    uint64_t format = destination->surface_get_format(surface);
                    int stride = RenderingServer::get_singleton()->mesh_surface_get_format_normal_tangent_stride(format, static_cast<int>(vertices.size()));
                    auto& stream = group.streams.emplace_back(pending {source.destination, surface, stride, std::move(vertices), {}});
                    if (mesh->get_surface_count() == 1 && !mesh->get_blend_shape_count())
                    {
                        stream.bounds.resize(count, AABB(Vector3(), Vector3(-1, -1, -1)));
                        for (int i = 0; i < arrays.vertices.size(); ++i)
                        {
                            if (stream.vertices[i].influence > 0)
                                continue;

                            for (int slot = i * arrays.stride; slot < (i + 1) * arrays.stride; ++slot)
                            {
                                if (!arrays.weights[slot])
                                    continue;

                                auto& bounds = stream.bounds[arrays.bones[slot]];
                                if (bounds.size.x < 0)
                                    bounds = AABB(arrays.vertices[i], Vector3());
                                else
                                    bounds.expand_to(arrays.vertices[i]);
                            }
                        }
                    }
                }
            }

            if (group.streams.size() != first_stream)
                group.sources.push_back(&source);

            return true;
        }
    };

    bool bind_group(garment_state& state, draw_group& group, const surface_pose& pose)
    {
        auto& mesh = group.mesh;
        if (mesh.faces.empty())
            return true;

        mesh.reduce();
        mesh.refine();
        mesh.attach();
        if (mesh.faces.empty())
            return true;

        auto pattern = mesh.pattern();
        auto bound = std::make_unique<simulation_sheet>(pattern, pose);
        for (auto& stream : group.streams)
        {
            draw_stream source {stream.vertices.data(), static_cast<int>(stream.vertices.size()), stream.stride, state.units, stream.surface, stream.mesh};
            aa_cloth_bind(&bound->simulation, &pattern, &source);
        }

        auto gpu = std::make_unique<garment_gpu>();
        if (gpu->bind(group, state.hip, *bound))
        {
            for (auto* source : group.sources)
                ObjectDB::get_instance<ArrayMesh>(ObjectID(source->destination))->set_meta(SNAME("_aa_gpu_skinned"), true);
            std::vector<surface_draw>().swap(bound->simulation.draws);
            bound->gpu = std::move(gpu);
        }
        else
        {
            bound->streams.reserve(group.streams.size());
            for (const auto& stream : group.streams)
            {
                auto& output = bound->streams.emplace_back(simulation_sheet::stream{stream.mesh, stream.surface, {}});
                output.bytes.resize(stream.vertices.size() * (sizeof(Float3) + stream.stride));
            }
        }

        for (auto* source : group.sources)
            source->affected = 1;

        auto& bones = group.bones;
        std::sort(bones.begin(), bones.end());
        bones.erase(std::unique(bones.begin(), bones.end()), bones.end());
        state.panels.push_back({std::move(bound), std::move(mesh.points), std::move(mesh.faces), std::move(bones)});

        return true;
    }

    bool bind(garment_state& state, AACharacterRig& rig, fit_input& input)
    {
        input.capture_count = 0;
        if (input.count < 0 || input.bones != rig.get_bone_count() || (input.count && (!input.sources || !input.joints)))
            return false;

        if (!input.count)
            return true;

        for (int joint : {input.hip, input.left.hip, input.left.knee, input.left.foot, input.right.hip, input.right.knee, input.right.foot})
        {
            if (static_cast<unsigned>(joint) >= static_cast<unsigned>(input.bones))
                return true;
        }

        state.hip = input.hip;
        auto& rest = rig.world<true>(input.hip);
        state.rest_hip = rest.origin;
        state.units = rest.basis.get_column(1).length() * metres;
        state.origin = input.world.origin;
        if (state.units <= 0)
            return true;

        body_samples samples {{}, {}, state.rest_hip.x * metres};
        std::vector<std::vector<source_mesh*>> groups;
        for (auto i = 0; i < input.count; ++i)
        {
            auto& source = input.sources[i];
            source.affected = 0;
            if (source.group < 0) { read_body(rig, input, source, samples); }
            else
            {
                if (static_cast<size_t>(source.group) > groups.size())
                    return false;

                if (static_cast<size_t>(source.group) == groups.size())
                    groups.emplace_back();
                groups[source.group].push_back(&source);
            }
        }

        fit_body(state, rig, input, samples);
        surface_pose pose;
        if (!read_pose(state, rig, input.world, pose))
            return false;

        auto inverse = rest.affine_inverse();
        auto hips = (rig.world<true>(input.left.hip).origin + rig.world<true>(input.right.hip).origin) * .5f;
        float pivot = inverse.xform(hips).y;
        hip_envelope envelope(state.fit.back().shape.start.y * state.units);
        inverse.origin *= metres;
        float scale = state.units / metres;
        inverse = inverse.scaled(Vector3(scale, scale, scale));
        for (auto p : samples.visible)
            envelope.sample(inverse.xform(p));

        surface_fit fit {envelope, pivot, state.units, {}, {}};
        for (auto& sources : groups)
        {
            draw_group group;
            for (auto source : sources)
            {
                if (!fit.read_garment(rig, input, *source, group))
                    return false;
            }

            if (!bind_group(state, group, pose))
                return false;
        }

        for (auto& panel : state.panels)
            input.capture_count += static_cast<int>(panel.bones.size());

        return true;
    }
}

int AACharacterRig::fit_garment(void* input)
{
    auto state = std::make_shared<garment_state>();
    if (!cloth::bind(*state, *this, *static_cast<cloth::fit_input*>(input)))
        return -1;

    if (state->panels.empty())
        return 0;

    garment = std::move(state);

    return 1;
}

struct garment_frame
{
    Transform3D world;
    double elapsed;
    Vector3 stage_point, stage_normal;
};

static_assert(sizeof(garment_frame) == 80);

bool AACharacterRig::step_garment(void* input)
{
    const auto& frame = *static_cast<garment_frame*>(input);
    if (!garment)
        return false;

    surface_pose pose;
    if (!cloth::read_pose(*garment, *this, frame.world, pose))
        return false;

    const bool reset = garment->displaced(frame.world.origin) || frame.elapsed == 0;
    garment->origin = frame.world.origin;
    constexpr double maximum_elapsed = 1.0 / 15;
    const auto rotation = frame.world.basis.orthonormalized();
    pose.stage_point = float3(rotation.xform((frame.stage_point - garment->rest_hip) * cloth::metres));
    pose.stage_normal = float3(frame.stage_normal);

    for (auto& panel : garment->panels)
    {
        if (panel.sheet->pending)
        {
            aa::jobs->finish(*panel.sheet);
            panel.sheet->pending = false;
        }
        if (reset)
        {
            auto fresh = std::make_unique<simulation_sheet>(panel.pattern(), pose);
            fresh->simulation.draws = std::move(panel.sheet->simulation.draws);
            fresh->streams = std::move(panel.sheet->streams);
            fresh->gpu = std::move(panel.sheet->gpu);
            if (fresh->gpu)
                fresh->positions = std::move(panel.sheet->positions);
            panel.sheet = std::move(fresh);
        }

        auto& sheet = *panel.sheet;
        sheet.input = pose;
        sheet.elapsed = std::min(frame.elapsed, maximum_elapsed);
        if (sheet.gpu)
            sheet.gpu->snapshot(*this, sheet.positions);

        for (auto& stream : sheet.streams)
            stream.output = reinterpret_cast<Float3*>(stream.bytes.ptrw());

        sheet.pending = true;
        aa::jobs->submit(sheet);
    }

    return true;
}

bool AACharacterRig::flush_garment()
{
    for (auto& panel : garment->panels)
    {
        auto& sheet = *panel.sheet;
        if (!sheet.pending)
            continue;

        aa::jobs->finish(sheet);
        sheet.pending = false;
        if (sheet.gpu)
        {
            if (!sheet.gpu->dispatch(sheet.positions))
                return false;

            continue;
        }

        for (int i = 0; i < int(sheet.streams.size()); ++i)
        {
            auto& stream = sheet.streams[i];
            auto mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(stream.mesh));
            if (!mesh)
                return false;

            mesh->surface_update_vertex_region(stream.surface, 0, stream.bytes);
            if (mesh->has_meta(SNAME("_aa_split_draws")))
            {
                PackedInt64Array copies = mesh->get_meta(SNAME("_aa_split_draws"));
                auto split = ObjectDB::get_instance<ArrayMesh>(ObjectID(uint64_t(copies[stream.surface])));
                if (split)
                    split->surface_update_vertex_region(0, 0, stream.bytes);
            }
        }
    }

    return true;
}

int AACharacterRig::capture_garment(void* output, int capacity)
{
    if (!garment)
        return 0;

    struct joint_offset
    {
        int index;
        Vector3 offset;
    };

    auto joints = static_cast<joint_offset*>(output);
    auto& state = *garment;
    auto inverse = world<true>(state.hip).affine_inverse();
    std::vector<point3> offsets;
    auto count = 0;
    for (auto& panel : state.panels)
    {
        if (panel.sheet->pending)
            aa::jobs->finish(*panel.sheet);

        auto positions = panel.sheet->positions.data();
        if (!positions || panel.bones.size() > static_cast<size_t>(capacity - count))
            return -1;

        offsets.resize(panel.bones.size());
        for (size_t i = 0; i < panel.bones.size(); ++i)
        {
            int bone = panel.bones[i];
            auto& rest = world<true>(bone);
            point3 target = inverse.xform(rest.origin) * state.units;
            offsets[i] = panel.capture(target, positions, state.units);
            point3 relative = panel.relative(i, get_bone_parent(bone), offsets);
            joints[count++] = {bone, (inverse.basis * rest.basis).inverse().xform(relative)};
        }
    }

    return count;
}
