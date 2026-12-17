#pragma once
#include <algorithm>
#include <cmath>

namespace aa
{
    template <class Vector, class Matrix, class Rotation, class Pose>
    struct limb_solver
    {
        static constexpr auto minimum_distance = 0.0001f;

        struct bone_joint
        {
            Vector position;
            Matrix to_joint;
            Pose adjustment;
        };

        struct limb_output
        {
            Pose upper, bend, end;
        };

        bone_joint upper, bend, end;
        Matrix from_rig;
        Vector pole;
        float upper_length, lower_length;
        int segments;
        Vector delta;
        limb_output result;

        static Matrix aim(const bone_joint& joint, Vector from, Vector to, Pose& output)
        {
            Matrix turn(Rotation(joint.to_joint.xform(from).normalized(), joint.to_joint.xform(to).normalized()));
            output = Pose(turn * joint.adjustment.basis, joint.adjustment.origin);

            return joint.to_joint.inverse() * turn * joint.to_joint;
        }

        void keep_orientation(const Matrix& turn)
        {
            auto undo = end.to_joint * turn.inverse() * end.to_joint.inverse();
            result.end = Pose(undo.orthonormalized() * end.adjustment.basis, end.adjustment.origin);
        }

        bool solve()
        {
            Vector offset = from_rig.xform(delta);
            if (!segments)
            {
                result.end = end.adjustment;
                result.end.origin += offset;
                return true;
            }

            Vector target = end.position + offset;
            if (segments == 1)
            {
                if (target.is_zero_approx() || end.position.is_zero_approx())
                    return false;

                keep_orientation(aim(upper, end.position, target, result.upper));
                return true;
            }

            float distance = target.length();
            Vector direction = distance < minimum_distance ? end.position.normalized() : target / distance;
            if (direction.is_zero_approx())
                direction = bend.position / upper_length;

            float reach = std::clamp(distance, std::max(minimum_distance, std::abs(upper_length - lower_length)), upper_length + lower_length);
            float squared = upper_length * upper_length;
            float along = (reach * reach + squared - lower_length * lower_length) / (2 * reach);
            float height = std::sqrt(std::max(0.0f, squared - along * along));
            auto side = pole.slide(direction);
            if (side.is_zero_approx())
            {
                side[direction.abs().min_axis_index()] = 1;
                side = side.slide(direction);
            }

            Vector goal = direction * along + side.normalized() * height;
            Matrix proximal = aim(upper, bend.position, goal, result.upper);
            Matrix distal = aim(bend, end.position - bend.position, proximal.inverse().xform(direction * reach - goal), result.bend);
            keep_orientation(proximal * distal);

            return true;
        }
    };
}
