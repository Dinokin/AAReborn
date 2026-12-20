#pragma once
#include "garment_shader.h"

namespace
{
    using Device = RenderingDevice;
    constexpr uint32_t garment_group_size = 64;

    struct garment_pipeline
    {
        RID shader;
        RID pipeline;
        bool attempted = false;

        bool prepare(Device& device)
        {
            if (attempted)
                return pipeline.is_valid();

            attempted = true;

            ::String error;
            Device::ShaderStageSPIRVData stage;
            stage.shader_stage = Device::SHADER_STAGE_COMPUTE;
            stage.spirv = device.shader_compile_spirv_from_source(stage.shader_stage, garment_shader, Device::SHADER_LANGUAGE_GLSL, &error);
            if (stage.spirv.is_empty())
            {
                ERR_PRINT(error);
                return false;
            }

            ::Vector<Device::ShaderStageSPIRVData> stages;
            stages.push_back(stage);
            shader = device.shader_create_from_spirv(stages, "AA garment reconstruction");
            if (shader.is_valid())
                pipeline = device.compute_pipeline_create(shader);

            return pipeline.is_valid();
        }

        void release()
        {
            auto device = Device::get_singleton();
            if (device && shader.is_valid())
                device->free_rid(shader);
        }
    } garment_compute;

    struct gpu_mapping
    {
        uint32_t a, b, c;
        float sign;
        Float4 weights, offset, normal, tangent;

        static Float4 pack_vector(Vec3Arg vector) { return Float4(vector.GetX(), vector.GetY(), vector.GetZ(), 0); }

        explicit gpu_mapping(const mapping& m) : a(m.a), b(m.b), c(m.c), sign(m.sign), weights(m.a == UINT32_MAX ? Float4(0, 0, 0, 0) : pack_vector(m.weights)), offset(pack_vector(m.offset)), normal(pack_vector(m.normal)), tangent(pack_vector(m.tangent)) {}
    };

    static_assert(sizeof(gpu_mapping) == 80);

    struct garment_gpu
    {
        struct draw
        {
            RID mesh;
            RID mapping_buffer;
            RID uniform_set;
            uint32_t first, bind_count;

            struct parameters
            {
                uint32_t count, stride;
                float units;
                uint32_t pairs, palette;
                uint32_t padding[3];
            } params;
        };

        struct bind_joint
        {
            int index;
            Transform3D pose;
        };

        struct fixed_part
        {
            uint32_t joint;
            AABB bounds;
        };

        static constexpr uint32_t matrix_floats = 12;
        std::vector<draw> draws;
        std::vector<bind_joint> joints;
        std::vector<fixed_part> fixed_parts;
        RID particles;
        uint32_t particle_count = 0;
        float max_offset = 0;
        Transform3D hip_pose;
        AABB fixed_bounds;
        AABB published_bounds;

        garment_gpu() = default;
        garment_gpu(const garment_gpu&) = delete;
        garment_gpu& operator=(const garment_gpu&) = delete;

        ~garment_gpu()
        {
            auto device = Device::get_singleton();
            if (!device)
                return;

            for (auto& surface : draws)
            {
                if (surface.mapping_buffer.is_valid())
                    device->free_rid(surface.mapping_buffer);
            }

            if (particles.is_valid())
                device->free_rid(particles);
        }

        uint32_t bind_palette(const Skin& skin, int hip, uint32_t count)
        {
            for (const auto& surface : draws)
            {
                if (surface.bind_count != count)
                    continue;

                uint32_t bind = 0;
                for (; bind < count; ++bind)
                {
                    const auto& joint = joints[surface.first + bind];
                    if (joint.index != skin.get_bind_bone(bind))
                        break;

                    auto pose = skin.get_bind_pose(bind);
                    if (memcmp(&joint.pose, &pose, sizeof(pose)) != 0)
                        break;
                }

                if (bind == count)
                    return surface.first;
            }

            auto first = static_cast<uint32_t>(joints.size());
            for (uint32_t bind = 0; bind < count; ++bind)
                joints.push_back({skin.get_bind_bone(bind), skin.get_bind_pose(bind)});
            joints.push_back({hip, Transform3D()});

            return first;
        }

        template <class Group, class Sheet>
        bool bind(const Group& group, int hip, Sheet& sheet)
        {
            auto device = Device::get_singleton();
            auto server = RenderingServer::get_singleton();
            if (!device || !server->is_on_render_thread() || group.sources.size() != group.streams.size())
                return false;

            particle_count = static_cast<uint32_t>(sheet.positions.size());
            draws.reserve(group.sources.size());
            for (size_t i = 0; i < group.sources.size(); ++i)
            {
                auto* source = group.sources[i];
                auto mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(source->destination));
                auto skin = ObjectDB::get_instance<Skin>(ObjectID(source->skin));
                const auto& bounds = group.streams[i].bounds;
                if (bounds.empty() || mesh->get_surface_count() != 1 || mesh->get_blend_shape_count())
                    return false;

                auto count = static_cast<uint32_t>(skin->get_bind_count());
                auto first = bind_palette(*skin, hip, count);
                for (uint32_t bind = 0; bind < count; ++bind)
                {
                    if (bounds[bind].size.x >= 0)
                        fixed_parts.push_back({first + bind, bounds[bind]});
                }

                auto& surface = draws.emplace_back();
                surface.first = first;
                surface.bind_count = count;
                surface.mesh = mesh->get_rid();
                const auto& geometry = sheet.simulation.draws[i];
                uint32_t pairs = (mesh->surface_get_format(0) & Mesh::ARRAY_FLAG_USE_8_BONE_WEIGHTS) ? 4u : 2u;
                uint32_t palette = particle_count * 3 + first * matrix_floats;
                surface.params = {static_cast<uint32_t>(geometry.vertices.size()), static_cast<uint32_t>(geometry.stride / sizeof(uint32_t)), geometry.units, pairs, palette, {}};
            }

            if (!garment_compute.prepare(*device))
                return false;

            const size_t upload_size = particle_count * sizeof(Float3) + joints.size() * matrix_floats * sizeof(float);
            particles = device->storage_buffer_create(static_cast<uint32_t>(upload_size));
            if (particles.is_null())
                return false;

            std::vector<gpu_mapping> bindings;
            for (size_t i = 0; i < draws.size(); ++i)
            {
                auto& surface = draws[i];
                RID buffer = server->mesh_surface_get_vertex_buffer_rd_rid(surface.mesh, 0);
                RID weights = server->mesh_surface_get_skin_buffer_rd_rid(surface.mesh, 0);
                if (buffer.is_null() || weights.is_null())
                    return false;

                bindings.clear();
                bindings.reserve(surface.params.count);
                for (const auto& vertex : sheet.simulation.draws[i].vertices)
                {
                    bindings.emplace_back(vertex);
                    if (vertex.a != UINT32_MAX)
                        max_offset = std::max(max_offset, vertex.offset.LengthSq());
                }

                auto size = static_cast<uint32_t>(bindings.size() * sizeof(gpu_mapping));
                surface.mapping_buffer = device->storage_buffer_create(size, Span<uint8_t>(reinterpret_cast<const uint8_t*>(bindings.data()), size));
                if (surface.mapping_buffer.is_null())
                    return false;

                ::Vector<Device::Uniform> uniforms;
                uniforms.push_back(Device::Uniform(Device::UNIFORM_TYPE_STORAGE_BUFFER, 0, surface.mapping_buffer));
                uniforms.push_back(Device::Uniform(Device::UNIFORM_TYPE_STORAGE_BUFFER, 1, particles));
                uniforms.push_back(Device::Uniform(Device::UNIFORM_TYPE_STORAGE_BUFFER, 2, buffer));
                uniforms.push_back(Device::Uniform(Device::UNIFORM_TYPE_STORAGE_BUFFER, 3, weights));
                surface.uniform_set = device->uniform_set_create(uniforms, garment_compute.shader, 0);
                if (surface.uniform_set.is_null())
                    return false;
            }

            max_offset = std::sqrt(max_offset);
            // Jolt writes the particle prefix while the scene thread owns the palette suffix.
            static_assert(sizeof(Float3) == 3 * sizeof(float));
            sheet.positions.resize(upload_size / sizeof(Float3));
            return true;
        }

        template <bool detect_changes>
        bool snapshot(AACharacterRig& rig, std::vector<Float3>& positions)
        {
            auto changed = false;
            hip_pose = rig.get_bone_global_pose(joints.back().index);
            auto* matrices = reinterpret_cast<uint8_t*>(positions.data() + particle_count);
            const auto bone_count = static_cast<unsigned>(rig.get_bone_count());
            for (size_t i = 0; i < joints.size(); ++i)
            {
                const auto& joint = joints[i];
                int index = static_cast<unsigned>(joint.index) < bone_count ? joint.index : 0;
                auto pose = rig.get_bone_global_pose(index) * joint.pose;

                float rows[matrix_floats];
                for (auto row = 0; row < 3; ++row)
                {
                    for (auto column = 0; column < 3; ++column)
                        rows[row * 4 + column] = pose.basis[row][column];
                    rows[row * 4 + 3] = pose.origin[row];
                }

                auto* palette = matrices + i * sizeof(rows);
                if constexpr (detect_changes)
                {
                    if (!changed && memcmp(palette, rows, sizeof(rows)) == 0)
                        continue;

                    changed = true;
                }

                memcpy(palette, rows, sizeof(rows));
            }

            if constexpr (detect_changes)
            {
                if (!changed)
                    return false;
            }

            // Shared matrices still contribute each surface's bounds in the original order.
            fixed_bounds = AABB(hip_pose.origin, Vector3());
            for (const auto& part : fixed_parts)
            {
                float rows[matrix_floats];
                memcpy(rows, matrices + part.joint * sizeof(rows), sizeof(rows));
                Transform3D pose;
                for (int row = 0; row < 3; ++row)
                {
                    pose.basis[row] = Vector3(rows[row * 4], rows[row * 4 + 1], rows[row * 4 + 2]);
                    pose.origin[row] = rows[row * 4 + 3];
                }

                fixed_bounds.merge_with(pose.xform(part.bounds));
            }

            return changed;
        }

        void update_bounds(Vec3Arg lower, Vec3Arg upper)
        {
            float units = draws.front().params.units;
            auto corner = (lower - Vec3::sReplicate(max_offset)) / units;
            auto extent = (upper - lower + Vec3::sReplicate(2 * max_offset)) / units;
            AABB local(Vector3(corner.GetX(), corner.GetY(), corner.GetZ()), Vector3(extent.GetX(), extent.GetY(), extent.GetZ()));
            auto bounds = fixed_bounds.merge(hip_pose.xform(local));
            if (published_bounds.encloses(bounds))
                return;

            constexpr auto margin_metres = .05f;
            published_bounds = bounds.grow(margin_metres / units);
            for (const auto& surface : draws)
                RenderingServer::get_singleton()->mesh_set_custom_aabb(surface.mesh, published_bounds);
        }

        bool dispatch(const std::vector<Float3>& positions, const garment_simulation& simulation)
        {
            auto device = Device::get_singleton();
            for (const auto& surface : draws)
            {
                if (!device->uniform_set_is_valid(surface.uniform_set))
                    return false;
            }

            update_bounds(simulation.lower, simulation.upper);
            if (device->buffer_update(particles, 0, static_cast<uint32_t>(positions.size() * sizeof(Float3)), positions.data()) != OK)
                return false;

            auto commands = device->compute_list_begin();
            device->compute_list_bind_compute_pipeline(commands, garment_compute.pipeline);
            for (const auto& surface : draws)
            {
                device->compute_list_bind_uniform_set(commands, surface.uniform_set, 0);
                device->compute_list_set_push_constant(commands, &surface.params, sizeof(surface.params));
                device->compute_list_dispatch(commands, (surface.params.count + garment_group_size - 1) / garment_group_size, 1, 1);
            }
            device->compute_list_end();

            return true;
        }
    };
}
