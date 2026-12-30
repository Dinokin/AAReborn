#include "rendering.h"
#include "render_thread.h"
#include "blend_shapes.h"
#include "mesh_vertex.h"
#include "../rig/rig.h"
#include "../simd/transform_simd.h"
#include "core/io/image.h"
#include "core/object/callable_mp.h"
#include "core/object/class_db.h"
#include "scene/3d/camera_3d.h"
#include "scene/resources/3d/skin.h"
#include "scene/resources/material.h"
#include "scene/resources/mesh.h"
#include "servers/rendering/rendering_device.h"
#include "servers/rendering/rendering_server.h"
#include "skinning_shader.h"
#include "thirdparty/meshoptimizer/meshoptimizer.h"
#include <algorithm>
#include <atomic>
#include <cmath>
#include <mutex>

namespace
{
    using aa::rendering::MorphVertex;
    using aa::rendering::Vertex;
    using aa::rendering::set_weight;

    #include "blend_shapes.inl"
    #include "draw_order.inl"
}

#include "skinning.inl"
#include "pipelines.inl"

namespace
{
    #include "mesh_surface.inl"
    #include "materials.inl"
}

const void* aa::rendering_api()
{
    static constexpr struct
    {
        decltype(&copy_weights) copy_weights_fn = copy_weights;
        decltype(&copy_geometry) copy_geometry_fn = copy_geometry;
        decltype(&prepare_surface) prepare_surface_fn = prepare_surface;
        decltype(&fit_section) fit_section_fn = fit_section;
        decltype(&submit_materials) submit_materials_fn = submit_materials;
        decltype(&sync_casters) sync_casters_fn = sync_casters;
        decltype(&submit_draws) submit_draws_fn = submit_draws;
        decltype(&update_transforms) update_transforms_fn = update_transforms;
        decltype(&image_buffer) image_buffer_fn = image_buffer;
        decltype(&add_surface) add_surface_fn = add_surface;
        decltype(&adjust_shapes) adjust_shapes_fn = adjust_shapes;
        decltype(&submit_projections) submit_projections_fn = submit_projections;
        decltype(&bind_skinning) bind_skinning_fn = bind_skinning;
        decltype(&release_skinning) release_skinning_fn = release_skinning;
        decltype(&dispatch_skinning) dispatch_skinning_fn = dispatch_skinning;
        decltype(&order_garment_uploads) order_garment_uploads_fn = order_garment_uploads;
        decltype(&supports_pipeline_preparation) supports_pipeline_preparation_fn = supports_pipeline_preparation;
        decltype(&prepare_pipelines) prepare_pipelines_fn = prepare_pipelines;
    } api {};

    return &api;
}
