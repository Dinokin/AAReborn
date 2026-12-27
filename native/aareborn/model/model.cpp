#include "model.h"
#include "../simd/transform_simd.h"
#include "scene/resources/3d/skin.h"
#include <algorithm>
#include <cmath>

#include "proportions.inl"
#include "skin_binding.inl"
#include "frame_transforms.inl"
#include "sliders.inl"

namespace
{
    #include "appearance_adjustments.inl"
}

const void* aa::model_api()
{
    static constexpr struct
    {
        decltype(&fit_head) fit_head_fn = fit_head;
        decltype(&fit_waist) fit_waist_fn = fit_waist;
        decltype(&fit_ribbons) fit_ribbons_fn = fit_ribbons;
        decltype(&fit_chest) fit_chest_fn = fit_chest;
        decltype(&bind_skin) bind_skin_fn = bind_skin;
        decltype(&inverse_frame) inverse_frame_fn = inverse_frame;
        decltype(&compose_hierarchy) compose_hierarchy_fn = compose_hierarchy;
        decltype(&bind_rest) bind_rest_fn = bind_rest;
        decltype(&adjust_slider) adjust_slider_fn = adjust_slider;
        decltype(&compose_slider) compose_slider_fn = compose_slider;
        decltype(&preview_slider) preview_slider_fn = preview_slider;
        decltype(&slider_modifiers) slider_modifiers_fn = slider_modifiers;
        decltype(&adjust) adjust_fn = adjust;
        decltype(&scale_hair) scale_hair_fn = scale_hair;
        decltype(&scale_eye) scale_eye_fn = scale_eye;
    } api {};

    return &api;
}
