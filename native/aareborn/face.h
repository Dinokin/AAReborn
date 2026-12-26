#pragma once
#include "core/math/transform_3d.h"
#include "core/math/vector2.h"

namespace aa
{
    struct EyeAngles
    {
        Vector2 left, right;
    };

    struct EyeRotations
    {
        Basis left, right;

        static EyeRotations from_degrees(const EyeAngles& angles)
        {
            auto rotation = [](const Vector2& degrees)
            {
                return Basis::from_euler(Vector3(-Math::deg_to_rad(degrees.y), Math::deg_to_rad(degrees.x), 0));
            };
            const Basis first = rotation(angles.left);

            return {first, angles.left == angles.right ? first : rotation(angles.right)};
        }
    };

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
