#include "mmd.h"
#include "../face/face.h"
#include "../rig/head_placement.h"
#include "../rig/rig.h"
#include "../camera_focus.h"
#include "scene/3d/camera_3d.h"
#include "scene/3d/physics/ray_cast_3d.h"

#include <algorithm>
#include <cmath>
#include <limits>
#include <type_traits>

namespace
{
    #include "timeline.inl"
    #include "camera.inl"
    #include "channels.inl"
    #include "binding.inl"
    #include "retargeting.inl"
    #include "arm_ik.inl"
    #include "leg_ik.inl"
    #include "face.inl"

    void sample_body(const Playback& request, float frame)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(request.rig));
        if (!rig)
            return;

        const Body& body = *request.body;
        Channel* channels = request.channels;
        Player player {*rig, request, body, channels};

        sample_channels(channels, request.channel_count, frame, body.scale);

        body.root.apply(*rig, channels[body.parent].pose);
        body.hip.apply(*rig, player.HipPose(channels[body.center].pose, channels[body.groove].pose, channels[body.waist].pose));

        for (auto i = 0; i < request.binding_count; ++i)
        {
            const Binding& binding = request.bindings[i];
            binding.joint.write(*rig, binding.local_at<true>(channels, frame, body.scale));
        }

        player.ApplyNeck();
        player.ApplySpine();
        Transform3D root = channels[body.parent].pose.around(body.root.origin);
        Leg left {player, body.left_leg};
        Leg right {player, body.right_leg};
        LegSample leftFoot = left.Sample(frame, root);
        LegSample rightFoot = right.Sample(frame, root);
        // DEVIATION: move the AA2 pelvis toward near-ground targets before its knees run out of reach.
        Vector3 shift = player.FitPelvis(left.MeasureReach(leftFoot, root, frame), right.MeasureReach(rightFoot, root, frame));

        if (shift != Vector3())
            player.ShiftPelvis(shift);

        if (request.support)
        {
            auto* support = ObjectDB::get_instance<RayCast3D>(ObjectID(request.support));
            auto* skeleton = ObjectDB::get_instance<Node3D>(ObjectID(request.skeleton));
            if (support && skeleton)
                player.SupportPelvis(*skeleton, *support, shift);
        }

        left.Apply(frame, leftFoot);
        right.Apply(frame, rightFoot);
        if (!body.left_arm.target && !body.right_arm.target)
        {
            player.FitCloseHands();

            return;
        }

        Arm arms[] = {{player, body.left_arm}, {player, body.right_arm}};
        Vector3 chestReach;
        auto count = 0;
        for (Arm& arm : arms)
        {
            if (!arm.chain.target)
                continue;

            chestReach += arm.Prepare(frame, root);
            if (arm.Weight > 0)
                ++count;
        }

        if (chestReach != Vector3())
        {
            JointState chest = player.ReadJoint(body.chest.index);
            Vector3 offset = chest.parent.basis.inverse() * (chestReach / count);
            player.SetBonePosePosition(body.chest.index, chest.position + offset);
        }

        for (Arm& arm : arms)
            arm.Apply(frame);
    }

    void play_body(const Playback& request, float frame)
    {
        sample_body(request, frame);
        if (request.piece_count)
            aa::move_head(request.head, request.pieces, request.piece_count, request.reset_head);
    }

    struct Api
    {
        decltype(&same_track<float>) same_morph = same_track<float>;
        decltype(&same_track<bool>) same_ik = same_track<bool>;
        decltype(&cut) crosses_cut = cut;
        decltype(&play_body) body = play_body;
        decltype(&play_face) face = play_face;
        decltype(&orbit) camera_orbit = orbit;
        decltype(&bind_joints) joints = bind_joints;
        decltype(&rig_scale) scale = rig_scale;
        decltype(&calibrate_body) calibrate = calibrate_body;
        decltype(&calibrate_arm) arm = calibrate_arm;
        decltype(&bind_leg) leg = bind_leg;
        decltype(&bind_eyes) eye_binding = bind_eyes;
        decltype(&release_face) release = release_face;
        decltype(&read_gaze) gaze = read_gaze;
    };
}

const void* aa::mmd_api()
{
    static constexpr Api api;

    return &api;
}
