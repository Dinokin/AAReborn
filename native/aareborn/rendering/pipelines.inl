#include "scene/main/viewport.h"
#include "scene/resources/3d/world_3d.h"
#include "scene/resources/environment.h"
#include "servers/rendering/renderer_rd/forward_mobile/render_forward_mobile.h"
#include "servers/rendering/renderer_rd/storage_rd/mesh_storage.h"
#include <iterator>
#include <vector>

namespace
{
    using MobileShader = RendererSceneRenderImplementation::SceneShaderForwardMobile;
    using MobileRenderer = RendererSceneRenderImplementation::RenderForwardMobile;

    RD::FramebufferFormatID character_format(RendererSceneRenderRD& renderer)
    {
        // Match the mobile renderer's single-view LDR color and post subpasses. Only describe the format.
        const bool storage = renderer._render_buffers_can_be_storage();
        RD::AttachmentFormat color, depth, target;
        color.format = renderer._render_buffers_get_preferred_color_format();
        color.usage_flags = RenderSceneBuffersRD::get_color_usage_bits(false, false, storage);
        depth.format = RenderSceneBuffersRD::get_depth_format(false, false, storage);
        depth.usage_flags = RenderSceneBuffersRD::get_depth_usage_bits(false, false, storage);
        target.format = RendererRD::TextureStorage::render_target_get_color_format(false, false);
        target.usage_flags = RendererRD::TextureStorage::render_target_get_color_usage_bits(false);

        RD::FramebufferPass scene, post;
        scene.color_attachments.push_back(0);
        scene.depth_attachment = 1;
        post.input_attachments.push_back(0);
        post.color_attachments.push_back(2);

        return RD::get_singleton()->framebuffer_format_create_multipass({color, depth, target}, {scene, post});
    }

    MobileShader::ShaderSpecialization character_specialization(MobileRenderer& renderer)
    {
        MobileShader::ShaderSpecialization settings = {};
        settings.soft_shadow_samples = renderer.soft_shadow_samples_get();
        settings.penumbra_shadow_samples = renderer.penumbra_shadow_samples_get();
        settings.directional_soft_shadow_samples = renderer.directional_soft_shadow_samples_get();
        settings.directional_penumbra_shadow_samples = renderer.directional_penumbra_shadow_samples_get();
        settings.decal_use_mipmaps = renderer.decals_get_filter() >= RSE::DECAL_FILTER_NEAREST_MIPMAPS;
        settings.projector_use_mipmaps = renderer.light_projectors_get_filter() >= RSE::LIGHT_PROJECTOR_FILTER_NEAREST_MIPMAPS;
        settings.use_lightmap_bicubic_filter = renderer.lightmap_filter_bicubic_get();
        settings.use_material_debanding = renderer.material_use_debanding_get();
        settings.scene_roughness_limiter_enabled = renderer.screen_space_roughness_limiter_is_active();
        settings.disable_fog = true;
        settings.scene_use_reflection_color = true;
        settings.luminance_multiplier = true;

        return settings;
    }

    int supports_pipeline_preparation()
    {
        auto* renderer = MobileRenderer::get_singleton();

        return renderer && renderer == RendererSceneRenderRD::get_singleton();
    }

    struct pipeline_draw
    {
        RID material, mesh;
        bool skinned, reversed;
    };

    struct character_pipelines
    {
        RendererRD::MaterialStorage* materials = RendererRD::MaterialStorage::get_singleton();
        RendererRD::MeshStorage* meshes = RendererRD::MeshStorage::get_singleton();
        // Match Godot's priority. Only drivers without an ubershader fallback wait for specialization.
        const bool high_priority = RD::get_singleton()->get_driver_workarounds().disable_ubershaders;
        MobileShader::ShaderData::PipelineKey key;

        character_pipelines()
        {
            auto* renderer = MobileRenderer::get_singleton();
            key.version = MobileShader::SHADER_VERSION_COLOR_PASS;
            key.framebuffer_format_id = character_format(*renderer);
            key.shader_specialization = character_specialization(*renderer);
        }

        void prepare(const pipeline_draw& draw)
        {
            auto* binding = static_cast<MobileShader::MaterialData*>(materials->material_get_data(draw.material, RendererRD::MaterialStorage::SHADER_TYPE_3D));
            if (!binding || !binding->shader_data || binding->material_feedback_rid.is_valid())
                return;

            auto* shader = binding->shader_data;
            if (shader->uses_screen_texture || shader->uses_depth_texture || shader->uses_point_size || !shader->is_valid())
                return;

            void* surface = meshes->mesh_get_surface(draw.mesh, 0u);
            const bool instanced = meshes->mesh_needs_instance(draw.mesh, draw.skinned);
            key.primitive_type = meshes->mesh_surface_get_primitive(surface);
            key.cull_mode = shader->get_cull_mode_from_cull_variant(draw.reversed ? MobileShader::ShaderData::CULL_VARIANT_REVERSED : MobileShader::ShaderData::CULL_VARIANT_NORMAL);
            key.vertex_format_id = meshes->mesh_surface_get_vertex_format(surface, shader->get_vertex_input_mask(key.version, false), instanced, false, false);
            shader->pipeline_hash_map.compile_pipeline(key, key.hash(), RSE::PIPELINE_SOURCE_SPECIALIZATION, high_priority);
        }
    };

    template <class Visitor>
    void visit_pipeline_draws(const draw_surface* surfaces, int count, bool reverse, Visitor visit)
    {
        for (auto index = 0; index < count; ++index)
        {
            for (uint64_t pass : surfaces[index].passes)
            {
                if (!pass)
                    continue;

                auto* draw = ObjectDB::get_instance<MeshInstance3D>(ObjectID(pass));
                const Ref<Material> material = draw->get_material_override();
                if (material.is_null())
                    continue;

                const bool mirrored = draw->get_global_transform().basis.determinant() < 0;
                visit(pipeline_draw {material->get_rid(), draw->get_mesh()->get_rid(), draw->get_skin().is_valid(), mirrored != reverse});
            }
        }
    }

    void prepare_pipelines(const draw_surface* surfaces, int count, uint64_t viewport_id)
    {
        auto* viewport = ObjectDB::get_instance<Viewport>(ObjectID(viewport_id));
        if (viewport->get_debug_draw() != Viewport::DEBUG_DRAW_DISABLED)
            return;

        if (viewport->get_msaa_3d() != Viewport::MSAA_DISABLED || viewport->get_msaa_2d() != Viewport::MSAA_DISABLED || viewport->get_screen_space_aa() != Viewport::SCREEN_SPACE_AA_DISABLED || viewport->is_using_hdr_2d() || viewport->get_scaling_3d_scale() != 1 || viewport->is_using_xr() || viewport->get_vrs_mode() != Viewport::VRS_DISABLED)
            return;

        auto* camera = viewport->get_camera_3d();
        const Ref<World3D> world = viewport->find_world_3d();
        if (!camera || camera->get_environment().is_valid() || camera->get_attributes().is_valid() || camera->get_compositor().is_valid() || world->get_compositor().is_valid() || world->get_camera_attributes().is_valid())
            return;

        const Ref<Environment> environment = world->get_environment();
        if (environment.is_null() || environment->get_background() != Environment::BG_CLEAR_COLOR || environment->get_ambient_source() != Environment::AMBIENT_SOURCE_BG || environment->get_reflection_source() != Environment::REFLECTION_SOURCE_BG || environment->is_fog_enabled() || environment->is_glow_enabled())
            return;

        const bool reverse = camera->get_camera_transform().basis.determinant() < 0;
        if (RenderingServer::get_singleton()->is_on_render_thread())
        {
            character_pipelines batch;
            visit_pipeline_draws(surfaces, count, reverse, [&](const pipeline_draw& draw)
            {
                batch.prepare(draw);
            });

            return;
        }

        // The scene and pinned draw array stay on the main thread. RID releases queue behind this command.
        std::vector<pipeline_draw> draws;
        draws.reserve(count * std::size(draw_surface {}.passes));
        visit_pipeline_draws(surfaces, count, reverse, [&](const pipeline_draw& draw)
        {
            draws.push_back(draw);
        });
        aa::render_async([draws = std::move(draws)]
        {
            character_pipelines batch;
            for (const auto& draw : draws)
                batch.prepare(draw);
        });
    }
}
