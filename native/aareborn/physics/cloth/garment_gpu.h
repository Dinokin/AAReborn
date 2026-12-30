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
        Float4 weights, offset, normal;

        explicit gpu_mapping(const mapping& m) : a(m.a), b(m.b), c(m.c), sign(m.sign), weights(m.weights.GetX(), m.weights.GetY(), m.weights.GetZ(), m.tangent.GetX()), offset(m.offset.GetX(), m.offset.GetY(), m.offset.GetZ(), m.tangent.GetY()), normal(m.normal.GetX(), m.normal.GetY(), m.normal.GetZ(), m.tangent.GetZ()) {}
    };

    static_assert(sizeof(gpu_mapping) == 64 && offsetof(gpu_mapping, weights) == 16 && offsetof(gpu_mapping, offset) == 32 && offsetof(gpu_mapping, normal) == 48);

    struct garment_gpu
    {
        enum class upload_result
        {
            success,
            retry,
            invalid_binding
        };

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
                uint32_t hip, padding[2];
            } params;
        };

        struct bind_joint
        {
            int index;
            Transform3D pose;
            bool used = false;
        };

        struct fixed_part
        {
            uint32_t joint;
            AABB bounds;
        };

        static constexpr uint32_t matrix_floats = 12;
        static_assert(sizeof(Transform3D) == matrix_floats * sizeof(float) && offsetof(Transform3D, origin) == 9 * sizeof(float));
        std::vector<draw> draws;
        std::vector<bind_joint> joints;
        std::vector<fixed_part> fixed_parts;
        RID particles;
        uint32_t particle_count = 0;
        float max_offset = 0;
        bool uploaded = false;
        bool palette_dirty = true;
        std::atomic<upload_result> last_error {upload_result::success};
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
            joints.push_back({hip, Transform3D(), true});

            return first;
        }

        template <class Group, class Sheet>
        bool bind(const Group& group, int hip, Sheet& sheet)
        {
            if (!Device::get_singleton() || !Thread::is_main_thread() || group.sources.size() != group.streams.size())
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
                while (count && bounds[count - 1].size.x < 0)
                    --count;

                auto first = bind_palette(*skin, hip, count);
                for (uint32_t bind = 0; bind < count; ++bind)
                {
                    if (bounds[bind].size.x >= 0)
                    {
                        joints[first + bind].used = true;
                        fixed_parts.push_back({first + bind, bounds[bind]});
                    }
                }

                auto& surface = draws.emplace_back();
                surface.first = first;
                surface.bind_count = count;
                surface.mesh = mesh->get_rid();
                const auto& geometry = sheet.simulation.draws[i];
                uint32_t pairs = (mesh->surface_get_format(0) & Mesh::ARRAY_FLAG_USE_8_BONE_WEIGHTS) ? 4u : 2u;
                uint32_t palette = particle_count * 3 + first * matrix_floats;
                surface.params = {static_cast<uint32_t>(geometry.vertices.size()), static_cast<uint32_t>(geometry.stride / sizeof(uint32_t)), geometry.units, pairs, palette, count, {}};
            }

            const size_t upload_size = particle_count * sizeof(Float3) + joints.size() * matrix_floats * sizeof(float);
            auto ready = false;
            aa::render_sync([&]
            {
                ready = create_buffers(sheet.simulation.draws, static_cast<uint32_t>(upload_size));
            });
            if (!ready)
                return false;

            max_offset = std::sqrt(max_offset);
            // Jolt writes the particle prefix while the scene thread owns the palette suffix.
            static_assert(sizeof(Float3) == 3 * sizeof(float));
            sheet.positions.resize(upload_size / sizeof(Float3), Float3(0, 0, 0));

            return true;
        }

        bool create_buffers(const std::vector<surface_draw>& geometry, uint32_t upload_size)
        {
            auto device = Device::get_singleton();
            auto server = RenderingServer::get_singleton();
            if (!garment_compute.prepare(*device))
                return false;

            particles = device->storage_buffer_create(upload_size);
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
                for (const auto& vertex : geometry[i].vertices)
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

            return true;
        }

        void invalidate_upload()
        {
            uploaded = false;
            palette_dirty = true;
        }

        template <bool detect_changes>
        bool snapshot(AACharacterRig& rig, std::vector<Float3>& positions)
        {
            if constexpr (!detect_changes)
                uploaded = false;
            else if (last_error.load(std::memory_order_relaxed) != upload_result::success)
                palette_dirty = true;

            hip_pose = rig.get_bone_global_pose(joints.back().index);
            auto* matrices = reinterpret_cast<uint8_t*>(positions.data() + particle_count);
            const auto bone_count = static_cast<unsigned>(rig.get_bone_count());
            for (size_t i = 0; i < joints.size(); ++i)
            {
                const auto& joint = joints[i];
                if (!joint.used)
                    continue;

                int index = static_cast<unsigned>(joint.index) < bone_count ? joint.index : 0;
                auto pose = aa::compose(rig.get_bone_global_pose(index), joint.pose);
                auto* palette = matrices + i * sizeof(pose);
                if (!palette_dirty && memcmp(palette, &pose, sizeof(pose)) == 0)
                    continue;

                palette_dirty = true;
                memcpy(palette, &pose, sizeof(pose));
            }

            if (!palette_dirty)
                return false;

            // Shared matrices still contribute each surface's bounds in the original order.
            fixed_bounds = AABB(hip_pose.origin, Vector3());
            for (const auto& part : fixed_parts)
            {
                Transform3D pose;
                memcpy(&pose, matrices + part.joint * sizeof(pose), sizeof(pose));
                fixed_bounds.merge_with(pose.xform(part.bounds));
            }

            return true;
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

        upload_result reconstruct(uint32_t first, const Float3* vertices, uint32_t count) const
        {
            auto device = Device::get_singleton();
            for (const auto& surface : draws)
            {
                if (!device->uniform_set_is_valid(surface.uniform_set))
                    return upload_result::invalid_binding;
            }

            if (device->buffer_update(particles, first * sizeof(Float3), count * sizeof(Float3), vertices) != OK)
                return upload_result::retry;

            auto commands = device->compute_list_begin();
            device->compute_list_bind_compute_pipeline(commands, garment_compute.pipeline);
            for (const auto& surface : draws)
            {
                device->compute_list_bind_uniform_set(commands, surface.uniform_set, 0);
                device->compute_list_set_push_constant(commands, &surface.params, sizeof(surface.params));
                device->compute_list_dispatch(commands, (surface.params.count + garment_group_size - 1) / garment_group_size, 1, 1);
            }
            device->compute_list_end();

            return upload_result::success;
        }

        template <bool palette_only = false>
        bool dispatch(const std::vector<Float3>& positions, const garment_simulation& simulation)
        {
            // Every interpolated position lies within the two enclosing tick bounds.
            update_bounds(Vec3::sMin(simulation.previous_lower, simulation.lower), Vec3::sMax(simulation.previous_upper, simulation.upper));
            switch (last_error.load(std::memory_order_relaxed))
            {
                case upload_result::success:
                    break;
                case upload_result::invalid_binding:
                    return false;
                case upload_result::retry:
                    if (last_error.exchange(upload_result::success, std::memory_order_relaxed) == upload_result::invalid_binding)
                        return false;
                    invalidate_upload();
                    break;
            }

            const uint32_t first = palette_only && uploaded ? particle_count : 0;
            const auto end = palette_dirty ? positions.size() : particle_count;
            uploaded = false;
            if (RenderingServer::get_singleton()->is_on_render_thread())
            {
                if (reconstruct(first, positions.data() + first, static_cast<uint32_t>(end - first)) != upload_result::success)
                    return false;
            }
            else
            {
                // Jolt may start the next tick before the renderer consumes this range.
                aa::render_async([this, offset = first, upload = std::vector<Float3>(positions.data() + first, positions.data() + end)]
                {
                    const auto result = reconstruct(offset, upload.data(), static_cast<uint32_t>(upload.size()));
                    if (result != upload_result::success)
                        last_error.store(result, std::memory_order_relaxed);
                });
            }

            uploaded = true;
            palette_dirty = false;

            return true;
        }
    };

    struct retire_garment
    {
        void operator()(garment_gpu* panel) const
        {
            // Retire the immutable bindings after the last queued reconstruction.
            aa::render_async([panel]
            {
                delete panel;
            });
        }
    };

    using garment_binding = std::unique_ptr<garment_gpu, retire_garment>;
}
