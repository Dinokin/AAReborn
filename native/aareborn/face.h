#pragma once
#include "core/math/transform_3d.h"

namespace aa
{
    struct CameraView
    {
        Transform3D world;
        Vector3 position;

        Vector3 local() const
        {
            return world.affine_inverse().xform(position);
        }
    };

    enum class BlinkPhase : int
    {
        opening = -1,
        waiting = 0,
        closing = 1
    };

    struct Blink
    {
        double clock;
        int due, duration, repeat;
        BlinkPhase phase;
    };

    struct campus_eyes
    {
        Blink blink {};
        double delay;
        campus_eyes();
        float advance(double delta, bool closed);
    };

    bool camera_target(uint64_t id, CameraView* view);

    struct Neck
    {
        void* clock;
        void* controller;
        void* input;
        const Transform3D* base;
        const Transform3D* offset;
        int32_t neck, parent, parent_bone, anchor, write_neck, camera;
    };

    void apply_neck(const Neck& neck, Transform3D* poses, const Vector3& target);
    const void* face_api();
}
