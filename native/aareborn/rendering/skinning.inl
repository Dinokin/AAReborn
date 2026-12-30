class AASkinSurfaces : public RefCounted
{
        GDCLASS(AASkinSurfaces, RefCounted);

    protected:
        static void _bind_methods() {}

    public:
        struct surface
        {
            Vector<uint8_t> attributes, indices;
            Vector<AABB> bounds;
            AABB rest;
            uint32_t vertices, index_count, rigid_joint;
            uint64_t format;
        };

        std::vector<surface> surfaces;
};

namespace aa
{
    struct skin_uploads
    {
        struct update
        {
            RID buffer;
            int begin, count;
            std::shared_ptr<std::atomic_bool> failed;
        };

        std::vector<update> updates;
        std::vector<Transform3D> poses;
    };

    struct gpu_palette
    {
        RID buffer;
        std::shared_ptr<std::atomic_bool> failed;
        ObjectID rig;
        Ref<Skin> skin;
        size_t binding_index;
        int count, changed_begin, changed_end;
        uint64_t changed_joints;
        uint64_t checked = 0, generation = 0, uploaded = 0;
        bool queued = false;
        const Transform3D* transforms = nullptr;

        ~gpu_palette()
        {
            if (buffer.is_valid())
                render_async([rid = buffer]
                {
                    RenderingDevice::get_singleton()->free_rid(rid);
                });
        }

        bool refresh(uint64_t submission)
        {
            if (checked == submission)
                return true;

            auto* owner = ObjectDB::get_instance<AACharacterRig>(rig);
            if (!owner || count != skin->get_bind_count() || (failed && failed->load(std::memory_order_relaxed)))
                return false;

            const auto* binding = binding_index < owner->bindings_.size() ? &owner->bindings_[binding_index] : nullptr;
            if (!binding || binding->skin != skin->get_instance_id())
            {
                // Retiring another skin can move the last binding into its slot.
                binding = owner->find_binding(**skin);
                if (!binding)
                    return false;

                binding_index = binding - owner->bindings_.data();
            }

            if (binding->transforms.size() != static_cast<size_t>(count))
                return false;

            checked = submission;
            queued = false;
            generation = binding->generation;
            changed_begin = binding->changed_begin;
            changed_end = binding->changed_end;
            changed_joints = binding->changed_joints;
            transforms = binding->transforms.data();
            return true;
        }

        bool upload(RenderingDevice* device, skin_uploads& uploads)
        {
            if (queued || (device && uploaded == generation))
                return true;

            // A palette skipped while offscreen may be more than one revision behind.
            bool consecutive = uploaded && uploaded + 1 == generation;
            int begin = consecutive ? changed_begin : 0;
            int end = consecutive ? changed_end : count;
            if (device)
            {
                if (device->buffer_update(buffer, begin * sizeof(Transform3D), (end - begin) * sizeof(Transform3D), transforms + begin) != OK)
                    return false;
            }
            else
            {
                // Even a reused palette must keep its failure flag alive for the queued draws.
                if (uploaded == generation)
                {
                    uploads.updates.push_back({buffer, 0, 0, failed});
                }
                else
                {
                    uploads.updates.push_back({buffer, begin, end - begin, failed});
                    uploads.poses.insert(uploads.poses.end(), transforms + begin, transforms + end);
                }

                queued = true;
            }

            uploaded = generation;
            return true;
        }
    };
}

std::shared_ptr<aa::gpu_palette> AACharacterRig::acquire_palette(const Ref<Skin>& skin)
{
    static_assert(sizeof(Transform3D) == 12 * sizeof(float) && offsetof(Transform3D, origin) == 9 * sizeof(float));
    for (auto& binding : bindings_)
    {
        if (binding.skin != skin->get_instance_id())
            continue;

        int count = skin->get_bind_count();
        if (!count || count != static_cast<int>(binding.transforms.size()))
            return {};

        auto current = binding.gpu.lock();
        if (current && current->count == count)
            return current;

        auto palette = std::make_shared<aa::gpu_palette>();
        if (!RenderingServer::get_singleton()->is_on_render_thread())
            palette->failed = std::make_shared<std::atomic_bool>(false);

        palette->rig = get_instance_id();
        palette->skin = skin;
        palette->binding_index = &binding - bindings_.data();
        palette->count = count;
        binding.gpu = palette;
        return palette;
    }

    return {};
}

namespace
{
    using Device = RenderingDevice;

    uint32_t rigid_joint(const RenderingServerTypes::SurfaceData& surface)
    {
        // Check the exact packed weights. A single nonempty bone bound alone does not guarantee unit weights.
        struct influence
        {
            uint16_t joints[4], weights[4];
        };

        const auto* skin = surface.skin_data.ptr();
        auto joint = UINT32_MAX;
        for (uint32_t vertex = 0; vertex < surface.vertex_count; ++vertex)
        {
            influence packed;
            memcpy(&packed, skin + vertex * sizeof(influence), sizeof(influence));
            if (packed.weights[0] != UINT16_MAX || packed.weights[1] || packed.weights[2] || packed.weights[3] || (vertex && joint != packed.joints[0]))
                return UINT32_MAX;
            joint = packed.joints[0];
        }

        return joint;
    }

    void add_skin_surface(ArrayMesh& mesh, const RenderingServerTypes::SurfaceData& surface)
    {
        int index = mesh.get_surface_count();
        mesh.add_surface(surface.format, Mesh::PRIMITIVE_TRIANGLES, surface.vertex_data, surface.attribute_data, surface.skin_data, surface.vertex_count, surface.index_data, surface.index_count, surface.aabb, {}, surface.bone_aabbs, {}, surface.uv_scale);

        // Retain only the packed streams needed to build a draw without a GPU readback.
        Ref<AASkinSurfaces> packed;

        if (mesh.has_meta(SNAME("_aa_skin_surfaces")))
            packed = mesh.get_meta(SNAME("_aa_skin_surfaces"));

        if (packed.is_null())
        {
            packed.instantiate();
            mesh.set_meta(SNAME("_aa_skin_surfaces"), packed);
        }

        auto& surfaces = packed->surfaces;
        surfaces.resize(index + 1);
        surfaces[index] = {surface.attribute_data, surface.index_data, surface.bone_aabbs, surface.aabb, surface.vertex_count, surface.index_count, rigid_joint(surface), surface.format};
    }

    struct skin_pipeline
    {
        RID shader, pipeline;
        bool attempted = false;

        bool prepare(Device& device)
        {
            if (attempted)
                return pipeline.is_valid();

            attempted = true;
            Device::ShaderStageSPIRVData stage;
            stage.shader_stage = Device::SHADER_STAGE_COMPUTE;
            stage.spirv = device.shader_compile_spirv_from_source(stage.shader_stage, skinning_shader, Device::SHADER_LANGUAGE_GLSL);
            if (stage.spirv.is_empty())
                return false;

            Vector<Device::ShaderStageSPIRVData> stages;
            stages.push_back(stage);
            shader = device.shader_create_from_spirv(stages, "AA shared character skinning");
            if (shader.is_valid())
                pipeline = device.compute_pipeline_create(shader);

            return pipeline.is_valid();
        }
    } skin_compute;

    void prepare_skin_pipeline()
    {
        if (auto* device = Device::get_singleton())
            skin_compute.prepare(*device);
    }

    struct skin_view
    {
        Plane planes[Projection::PLANE_BOTTOM + 1];
        uint32_t layers;

        explicit skin_view(const Camera3D& camera) : layers(camera.get_cull_mask())
        {
            const auto projection = camera.get_camera_projection();
            const auto world = camera.get_camera_transform();
            for (int i = Projection::PLANE_NEAR; i <= Projection::PLANE_BOTTOM; ++i)
                planes[i] = world.xform(projection.get_projection_plane(static_cast<Projection::Planes>(i)));
        }

        bool includes(const MeshInstance3D& instance) const
        {
            return instance.is_visible() && (instance.get_layer_mask() & layers);
        }

        bool visible(const AABB& box) const
        {
            for (const auto& plane : planes)
            {
                if (plane.distance_to(box.get_support(-plane.normal)) > CMP_EPSILON)
                    return false;
            }

            return true;
        }
    };

    struct skin_draw
    {
        ObjectID color, outline;
        Ref<Mesh> original;
        Ref<ArrayMesh> output;
        RID uniforms;
        Vector<AABB> bounds;
        AABB rest;
        uint64_t joints;

        struct parameters
        {
            uint32_t count, directions, rigid_joint, padding;
        } params;

        AABB posed {};
        uint64_t bounded = 0, dispatched = 0;
        bool pending = false;

        void restore()
        {
            aa::render_async([set = uniforms]
            {
                auto* device = Device::get_singleton();
                if (device->uniform_set_is_valid(set))
                    device->free_rid(set);
            });

            for (auto id : {color, outline})
            {
                auto* draw = ObjectDB::get_instance<MeshInstance3D>(id);

                if (draw && draw->get_mesh() == output)
                    draw->set_mesh(original);
            }
        }

        bool needs_skinning(const aa::gpu_palette& palette)
        {
            if (dispatched == palette.generation)
                return false;
            if (!dispatched || dispatched + 1 != palette.generation || (joints & palette.changed_joints))
                return true;

            bounded = palette.generation;
            dispatched = palette.generation;
            return false;
        }

        void update_bounds(const aa::gpu_palette& palette)
        {
            if (bounded == palette.generation)
                return;

            AABB box;
            auto first = true;
            for (auto index = 0; index < bounds.size(); ++index)
            {
                if (bounds[index].size.x < 0)
                    continue;

                AABB transformed = palette.transforms[index].xform(bounds[index]);
                if (first)
                    box = transformed;
                else
                    box.merge_with(transformed);
                first = false;
            }

            bounded = palette.generation;
            if (box.size == Vector3())
                box = rest;
            if (posed == box)
                return;

            posed = box;
            RenderingServer::get_singleton()->mesh_set_custom_aabb(output->get_rid(), posed);
        }
    };

    struct skin_group
    {
        std::shared_ptr<aa::gpu_palette> palette;
        std::vector<skin_draw> draws;
        bool bound = false;
    };

    struct skin_request
    {
        uint64_t rig, mesh;
        const draw_surface* surfaces;
        int count;
    };

    skin_group* bind_skinning(const skin_request& request)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(request.rig));
        auto* mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(request.mesh));
        if (!Device::get_singleton() || !rig || !mesh || !mesh->has_meta(SNAME("_aa_skin_surfaces")))
            return nullptr;

        Ref<AASkinSurfaces> packed = mesh->get_meta(SNAME("_aa_skin_surfaces"));
        std::unique_ptr<skin_group> group;
        for (auto index = 0; index < request.count && index < static_cast<int>(packed->surfaces.size()); ++index)
        {
            const auto& passes = request.surfaces[index].passes;
            if (!passes[1])
                continue;

            auto* edge = ObjectDB::get_instance<MeshInstance3D>(ObjectID(passes[1]));
            auto* color = ObjectDB::get_instance<MeshInstance3D>(ObjectID(passes[0]));
            if (!edge->is_visible() || color->get_skin().is_null() || color->get_skin() != edge->get_skin() || color->get_mesh() != edge->get_mesh())
                continue;

            const auto& source = packed->surfaces[index];
            Ref<Mesh> geometry = color->get_mesh();
            if (source.bounds.is_empty() || source.bounds.size() > color->get_skin()->get_bind_count() || geometry->get_surface_count() != 1 || geometry->get_blend_shape_count() || geometry->surface_get_format(0) != source.format || geometry->surface_get_array_len(0) != static_cast<int>(source.vertices))
                continue;

            if (!group)
            {
                group = std::make_unique<skin_group>();
                group->palette = rig->acquire_palette(color->get_skin());
                if (!group->palette)
                    return nullptr;
            }

            uint32_t directions = source.format & Mesh::ARRAY_FORMAT_TANGENT ? 2 : 1;
            uint64_t format = (source.format & ~(Mesh::ARRAY_FORMAT_BONES | Mesh::ARRAY_FORMAT_WEIGHTS)) | Mesh::ARRAY_FLAG_USE_STORAGE_BUFFER;
            Ref<ArrayMesh> output;
            output.instantiate();
            Vector<uint8_t> vertices;
            vertices.resize_initialized(source.vertices * (3 + directions) * sizeof(float));
            output->add_surface(format, Mesh::PRIMITIVE_TRIANGLES, vertices, source.attributes, {}, source.vertices, source.indices, source.index_count, source.rest);

            // Godot leaves negative bounds for joints with no vertex influences on this surface.
            uint64_t joints = 0;
            for (auto joint = 0; joint < source.bounds.size(); ++joint)
            {
                if (source.bounds[joint].size.x >= 0)
                    joints |= aa::joint_mask(joint);
            }

            group->draws.push_back({color->get_instance_id(), edge->get_instance_id(), geometry, output, {}, source.bounds, source.rest, joints, {source.vertices, directions, source.rigid_joint, 0}});
        }

        return group.release();
    }

    void finish_skin_bindings(skin_group* const* groups, int count)
    {
        struct binding
        {
            RID input, output;
            aa::gpu_palette* palette;
            RID* uniforms;
        };

        std::vector<binding> bindings;
        for (auto index = 0; index < count; ++index)
        {
            auto& group = *groups[index];
            if (group.bound)
                continue;

            for (auto& draw : group.draws)
                bindings.push_back({draw.original->get_rid(), draw.output->get_rid(), group.palette.get(), &draw.uniforms});
        }

        // All new meshes in this viewport share one queue barrier. The scene thread owns the nodes.
        aa::render_sync([&bindings]
        {
            auto* device = Device::get_singleton();
            if (!skin_compute.prepare(*device))
                return;

            auto* server = RenderingServer::get_singleton();
            for (const auto& buffers : bindings)
            {
                auto& palette = *buffers.palette;
                if (palette.buffer.is_null())
                    palette.buffer = device->storage_buffer_create(palette.count * sizeof(Transform3D));
                if (palette.buffer.is_null())
                    continue;

                RID input = server->mesh_surface_get_vertex_buffer_rd_rid(buffers.input, 0);
                RID weights = server->mesh_surface_get_skin_buffer_rd_rid(buffers.input, 0);
                RID destination = server->mesh_surface_get_vertex_buffer_rd_rid(buffers.output, 0);
                if (input.is_null() || weights.is_null() || destination.is_null())
                    continue;

                Vector<Device::Uniform> uniforms;
                for (RID buffer : {input, weights, palette.buffer, destination})
                    uniforms.push_back(Device::Uniform(Device::UNIFORM_TYPE_STORAGE_BUFFER, uniforms.size(), buffer));

                *buffers.uniforms = device->uniform_set_create(uniforms, skin_compute.shader, 0);
            }
        });

        for (auto index = 0; index < count; ++index)
        {
            auto& group = *groups[index];
            if (group.bound)
                continue;

            group.bound = true;
            auto& draws = group.draws;
            draws.erase(std::remove_if(draws.begin(), draws.end(), [](const skin_draw& draw)
            {
                return draw.uniforms.is_null();
            }), draws.end());

            if (draws.empty())
                group.palette.reset();

            for (const auto& draw : draws)
            {
                ObjectDB::get_instance<MeshInstance3D>(draw.color)->set_mesh(draw.output);
                ObjectDB::get_instance<MeshInstance3D>(draw.outline)->set_mesh(draw.output);
            }
        }
    }

    void release_skinning(skin_group* group)
    {
        if (group->bound)
            for (auto& draw : group->draws)
                draw.restore();

        delete group;
    }

    void dispatch_surface(Device* device, Device::ComputeListID commands, RID uniforms, const skin_draw::parameters& params)
    {
        device->compute_list_bind_uniform_set(commands, uniforms, 0);
        device->compute_list_set_push_constant(commands, &params, sizeof(params));
        device->compute_list_dispatch_threads(commands, params.count, 1, 1);
    }

    struct skin_batch
    {
        struct command
        {
            RID uniforms;
            skin_draw::parameters params;
            std::atomic_bool* failed;
        };

        aa::skin_uploads uploads;
        std::vector<command> draws;

        void operator()() const
        {
            auto* device = Device::get_singleton();
            const auto* pose = uploads.poses.data();
            for (const auto& update : uploads.updates)
            {
                if (!update.count)
                    continue;

                if (device->buffer_update(update.buffer, update.begin * sizeof(Transform3D), update.count * sizeof(Transform3D), pose) != OK)
                    update.failed->store(true, std::memory_order_relaxed);
                pose += update.count;
            }

            auto commands = device->compute_list_begin();
            device->compute_list_bind_compute_pipeline(commands, skin_compute.pipeline);
            for (const auto& draw : draws)
            {
                if (draw.failed->load(std::memory_order_relaxed))
                    continue;

                if (device->uniform_set_is_valid(draw.uniforms))
                    dispatch_surface(device, commands, draw.uniforms, draw.params);
                else
                    draw.failed->store(true, std::memory_order_relaxed);
            }

            device->compute_list_end();
        }
    };

    int dispatch_skinning(skin_group* const* groups, int count, uint64_t camera_id)
    {
        static uint64_t submission = 0;
        ++submission;
        auto* device = RenderingServer::get_singleton()->is_on_render_thread() ? Device::get_singleton() : nullptr;
        skin_batch batch;
        const skin_view view(*ObjectDB::get_instance<Camera3D>(ObjectID(camera_id)));
        auto pending = false;
        for (auto index = 0; index < count; ++index)
        {
            auto& group = *groups[index];
            if (!group.bound)
                finish_skin_bindings(groups + index, count - index);
            if (group.draws.empty())
                continue;

            auto& palette = *group.palette;
            if (!palette.refresh(submission))
            {
                // A shared palette can outlive the groups released after this batch is discarded.
                if (!batch.uploads.updates.empty())
                    for (auto previous = 0; previous < index; ++previous)
                    {
                        if (auto& staged = groups[previous]->palette)
                            staged->uploaded = 0;
                    }

                return 0;
            }

            for (auto& draw : group.draws)
            {
                if (!draw.needs_skinning(palette))
                    continue;

                auto* instance = ObjectDB::get_instance<MeshInstance3D>(draw.color);
                if (!view.includes(*instance))
                {
                    instance = ObjectDB::get_instance<MeshInstance3D>(draw.outline);
                    if (!view.includes(*instance))
                        continue;
                }

                // Keep culling current even while a camera pan defers vertex work.
                draw.update_bounds(palette);
                if (!view.visible(instance->get_global_transform().xform(draw.posed)))
                    continue;

                if ((device && !device->uniform_set_is_valid(draw.uniforms)) || !palette.upload(device, batch.uploads))
                    return 0;

                if (device)
                {
                    draw.pending = true;
                    pending = true;
                }
                else
                {
                    if (batch.draws.empty())
                        batch.draws.reserve(count);
                    batch.draws.push_back({draw.uniforms, draw.params, palette.failed.get()});
                    draw.dispatched = palette.generation;
                }
            }
        }

        if (!batch.draws.empty())
            aa::render_async(std::move(batch));

        if (!pending)
            return 1;

        auto commands = device->compute_list_begin();
        device->compute_list_bind_compute_pipeline(commands, skin_compute.pipeline);
        for (auto index = 0; index < count; ++index)
        {
            for (auto& draw : groups[index]->draws)
            {
                if (!draw.pending)
                    continue;

                dispatch_surface(device, commands, draw.uniforms, draw.params);
                draw.dispatched = groups[index]->palette->generation;
                draw.pending = false;
            }
        }

        device->compute_list_end();
        return 1;
    }
}

void aa::register_skinning()
{
    GDREGISTER_INTERNAL_CLASS(AASkinSurfaces);
}

void aa::shutdown_skinning()
{
    render_sync([]
    {
        if (skin_compute.shader.is_valid() && Device::get_singleton())
            Device::get_singleton()->free_rid(skin_compute.shader);
    });
}
