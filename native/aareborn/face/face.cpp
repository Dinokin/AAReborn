#include "face.h"
#include "../rendering/blend_shapes.h"
#include "../rendering/mesh_vertex.h"
#include "../playback/playback.h"
#include "../runtime_random.h"
#include "scene/3d/mesh_instance_3d.h"
#include "scene/3d/camera_3d.h"
#include "scene/main/viewport.h"
#include "scene/resources/mesh.h"
#include "../rig/rig.h"
#include "../simd/transform_simd.h"
#include "core/math/transform_3d.h"
#include "core/math/vector2.h"
#include <algorithm>
#include <cmath>
#include <optional>
#include <cstring>

#include "joint_expression.inl"

namespace
{
    using aa::rendering::MorphVertex;
    using aa::rendering::Vertex;
    using aa::rendering::set_weight;
    using aa::rendering::set_weights;

    constexpr float maximum_openness = 9;
    constexpr auto openness_cap = 8.99899959564209f;
    constexpr double milliseconds_per_second = 1000;
    constexpr Vector3 up(0, 1, 0);
    constexpr Vector3 forward(0, 0, 1);
    constexpr auto samples = 10;

    uint32_t advance(double seconds, double& fraction)
    {
        if (!std::isfinite(seconds) || seconds <= 0)
            return 0;

        double elapsed = seconds * milliseconds_per_second + fraction;
        auto milliseconds = static_cast<uint32_t>(std::min(elapsed, static_cast<double>(UINT32_MAX)));
        fraction = elapsed >= UINT32_MAX ? 0 : elapsed - milliseconds;

        return milliseconds;
    }

    float coordinate(float openness, float maximum, float minimum)
    {
        float range = std::min(maximum, openness_cap) - minimum;
        float finite = std::isfinite(openness) ? openness : 0;
        return minimum + range * std::clamp(finite, 0.f, maximum_openness) * (1.f / maximum_openness);
    }

    aa::pose_components capture_pose(const AACharacterRig& rig, int bone)
    {
        const auto& pose = rig.poses[bone];

        return {pose.rotation, pose.scale, pose.local.origin};
    }

    #include "expression_clocks.inl"
    #include "gaze.inl"
    #include "tongue.inl"
    #include "joint_adjustments.inl"
    #include "morph_weights.inl"
    #include "morph_shapes.inl"
    #include "morph_sampling.inl"
}

bool aa::camera_target(uint64_t id, CameraView* view)
{
    auto* model = ObjectDB::get_instance<Node3D>(ObjectID(id));
    auto* camera = model && model->is_inside_tree() ? model->get_viewport()->get_camera_3d() : nullptr;
    if (!camera)
        return false;

    view->world = model->get_global_transform();
    view->position = camera->get_global_position();

    return true;
}

void aa::apply_neck(const Neck& neck, Transform3D* poses, const Vector3& target)
{
    auto* input = static_cast<GazeInput*>(neck.input);
    if (neck.base || neck.camera)
        input->target = target;

    gaze<1>(static_cast<Clock*>(neck.clock), static_cast<Controller*>(neck.controller), input, poses);
}

aa::campus_eyes::campus_eyes() : delay(.85 + 1.65 * runtime_random::unit())
{
    close_eyes(&blink, 0);
}

float aa::campus_eyes::advance(double delta, bool closed)
{
    delay -= delta;
    if (closed)
        return 0;

    return delay > 0 ? openness_cap : std::min(::blink(&blink, delta), openness_cap);
}

const void* aa::face_api()
{
    static constexpr struct
    {
        decltype(&track_eyes) eyes = track_eyes;
        decltype(&close_eyes) initialize_blink = close_eyes;
        decltype(&blink) update_blink = blink;
        decltype(&interval) initialize_mouth = interval;
        decltype(&apply_mouth) update_mouth = apply_mouth;
        decltype(&apply_shimmer) update_shimmer = apply_shimmer;
        decltype(&select_channels_at_time) select = select_channels_at_time;
        decltype(&advance_expression) advance = advance_expression;
        decltype(&sample_channel) sample_channel_fn = sample_channel;
        decltype(&brow) sample_brow = brow;
        decltype(&apply_frame) sample_morph = apply_frame;
        decltype(&apply_eyes) eye_pose = apply_eyes;
        decltype(&bind_tongue_rig) tongue_binding = bind_tongue_rig;
        decltype(&apply_tongue) submit_tongue = apply_tongue;
        decltype(&apply_preview_blink) preview = apply_preview_blink;
        decltype(&apply_palette) apply_palette_fn = apply_palette;
        decltype(&compose_shape) compose_shape_fn = compose_shape;
        decltype(&write_vertices<Vertex>) write_vertices_fn = write_vertices<Vertex>;
        decltype(&sample_vertices) sample_vertices_fn = sample_vertices;
        decltype(&select_channels) select_channels_fn = select_channels;
        decltype(&select_appearance) select_appearance_fn = select_appearance;
        decltype(&brow_time) brow_time_fn = brow_time;
        decltype(&photo_mouth) photo_mouth_fn = photo_mouth;
        decltype(&sample_position_face) position_face_fn = sample_position_face;
        decltype(&adjust_face_joints) adjust_face_joints_fn = adjust_face_joints;
        decltype(&adjustment_shape) adjustment_shape_fn = adjustment_shape;
        decltype(&bind_lip_gap) bind_lip_gap_fn = bind_lip_gap;
        decltype(&bind_jaw) bind_jaw_fn = bind_jaw;
        decltype(&aim_eyes) aim_eyes_fn = aim_eyes;
    } api {};

    return &api;
}
