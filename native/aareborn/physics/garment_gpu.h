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

            String error;
            Device::ShaderStageSPIRVData stage;
            stage.shader_stage = Device::SHADER_STAGE_COMPUTE;
            stage.spirv = device.shader_compile_spirv_from_source(stage.shader_stage, garment_shader, Device::SHADER_LANGUAGE_GLSL, &error);
            if (stage.spirv.is_empty())
            {
                ERR_PRINT(error);
                return false;
            }

            Vector<Device::ShaderStageSPIRVData> stages;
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
            AABB bounds;
        };

        static constexpr uint32_t matrix_floats = 12;
        std::vector<draw> draws;
        std::vector<bind_joint> joints;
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

        template <class Group, class Sheet>
        bool bind(const Group& group, int hip, Sheet& sheet)
        {
            auto device = Device::get_singleton();
            auto server = RenderingServer::get_singleton();
            if (!device || !server->is_on_render_thread() || group.sources.size() != group.streams.size())
                return false;

            particle_count = static_cast<uint32_t>(sheet.positions.size());
            for (size_t i = 0; i < group.sources.size(); ++i)
            {
                auto* source = group.sources[i];
                auto mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(source->destination));
                auto skin = ObjectDB::get_instance<Skin>(ObjectID(source->skin));
                const auto& bounds = group.streams[i].bounds;
                if (bounds.empty() || mesh->get_surface_count() != 1 || mesh->get_blend_shape_count())
                    return false;

                auto& surface = draws.emplace_back();
                surface.mesh = mesh->get_rid();
                const auto& geometry = sheet.simulation.draws[i];
                uint32_t pairs = (mesh->surface_get_format(0) & Mesh::ARRAY_FLAG_USE_8_BONE_WEIGHTS) ? 4u : 2u;
                uint32_t palette = particle_count * 3 + static_cast<uint32_t>(joints.size()) * matrix_floats;
                surface.params = {static_cast<uint32_t>(geometry.vertices.size()), static_cast<uint32_t>(geometry.stride / sizeof(uint32_t)), geometry.units, pairs, palette, {}};
                for (auto bind = 0; bind < skin->get_bind_count(); ++bind)
                    joints.push_back({skin->get_bind_bone(bind), skin->get_bind_pose(bind), bounds[bind]});
                joints.push_back({hip, Transform3D(), AABB(Vector3(), Vector3(-1, -1, -1))});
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

                Vector<Device::Uniform> uniforms;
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
            fixed_bounds = AABB(hip_pose.origin, Vector3());
            auto* palette = reinterpret_cast<uint8_t*>(positions.data() + particle_count);
            for (const auto& joint : joints)
            {
                int index = static_cast<unsigned>(joint.index) < static_cast<unsigned>(rig.get_bone_count()) ? joint.index : 0;
                auto pose = rig.get_bone_global_pose(index) * joint.pose;
                if (joint.bounds.size.x >= 0)
                    fixed_bounds.merge_with(pose.xform(joint.bounds));

                float rows[matrix_floats];
                for (auto row = 0; row < 3; ++row)
                {
                    for (auto column = 0; column < 3; ++column)
                        rows[row * 4 + column] = pose.basis[row][column];
                    rows[row * 4 + 3] = pose.origin[row];
                }

                if constexpr (detect_changes)
                    changed |= memcmp(palette, rows, sizeof(rows)) != 0;
                memcpy(palette, rows, sizeof(rows));
                palette += sizeof(rows);
            }

            return changed;
        }

        void update_bounds(const std::vector<Float3>& positions)
        {
            Vec3 lower(positions.front());
            Vec3 upper = lower;
            for (uint32_t i = 1; i < particle_count; ++i)
            {
                Vec3 point(positions[i]);
                lower = Vec3::sMin(lower, point);
                upper = Vec3::sMax(upper, point);
            }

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

        bool dispatch(const std::vector<Float3>& positions)
        {
            auto device = Device::get_singleton();
            for (const auto& surface : draws)
            {
                if (!device->uniform_set_is_valid(surface.uniform_set))
                    return false;
            }

            update_bounds(positions);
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