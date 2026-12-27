namespace hair
{
    constexpr float original_step_rate = 60;
    constexpr float original_iterations = 10;
    constexpr float spring_gain = original_step_rate / original_iterations;

    enum class angular_limit : uint8_t
    {
        fixed,
        limited,
        free
    };

    struct angular_axis
    {
        AngleConstraintPart row;
        Vec3 direction;
        float lower, upper, stiffness, gain;
        float minimum_impulse, maximum_impulse;
        angular_limit limit;

        float interior_slope() const
        {
            // For positive denominators |atan(r)| <= |r|. Keep a margin for roundoff.
            return limit == angular_limit::free ? 1.0f : .5f * std::min(-lower, upper);
        }

        void prepare(Body& parent, Body& child, float angle, float seconds)
        {
            float bias = 0;
            minimum_impulse = -FLT_MAX;
            maximum_impulse = FLT_MAX;
            if (limit != angular_limit::fixed)
            {
                // A previous stop impulse must never carry into a capped spring or the opposite stop.
                row.Deactivate();
                if (limit == angular_limit::limited && angle < lower)
                {
                    minimum_impulse = 0;
                }
                else if (limit == angular_limit::limited && angle > upper)
                {
                    maximum_impulse = 0;
                }
                else
                {
                    if (stiffness <= 0 || angle == 0)
                        return;

                    // AA2Play 0x660620 drives a target velocity with a separate torque cap.
                    float torque = -angle * stiffness;
                    bias = -torque * gain;
                    maximum_impulse = std::abs(torque) * seconds;
                    minimum_impulse = -maximum_impulse;
                }
            }

            row.CalculateConstraintProperties(parent, child, direction, bias);
        }
    };

    template <class Translation>
    struct hair_joint final : TwoBodyConstraint
    {
        Translation translation;
        Quat parent_frame, child_frame;
        angular_axis axes[3];
        float interior_x, interior_z;
        bool linear_springs = false;
        bool angular_stops = false;
        bool angular_velocity = false;

        template <class Settings>
        hair_joint(Body& parent, Body& child, const Settings& settings, const rigid_body::link& link) : TwoBodyConstraint(parent, child, settings), translation(parent, child, settings), parent_frame(link.parent.rotation), child_frame(link.child.rotation)
        {
            for (auto i = 0; i < 3; ++i)
            {
                auto& axis = axes[i];
                axis.lower = Vec3(link.source.lower[1])[i];
                axis.upper = Vec3(link.source.upper[1])[i];
                axis.stiffness = Vec3(link.source.stiffness[1])[i];
                axis.gain = Vec3(link.source.damping[1])[i] * spring_gain;
                axis.limit = axis.lower == axis.upper ? angular_limit::fixed : axis.lower < axis.upper ? angular_limit::limited : angular_limit::free;
                angular_stops |= axis.limit != angular_limit::free;
                angular_velocity |= axis.limit != angular_limit::free || axis.stiffness > 0;
                if constexpr (std::is_same_v<Translation, SixDOFConstraint>)
                    if (settings.mMotorSettings[i].mSpringSettings.mMode == ESpringMode::StiffnessAndDamping)
                    {
                        translation.SetMotorState(static_cast<SixDOFConstraint::EAxis>(i), EMotorState::Velocity);
                        linear_springs = true;
                    }
            }

            interior_x = axes[0].interior_slope();
            interior_z = axes[2].interior_slope();
        }

        EConstraintSubType GetSubType() const override
        {
            return EConstraintSubType::User1;
        }

        Mat44 GetConstraintToBody1Matrix() const override
        {
            if constexpr (std::is_same_v<Translation, PointConstraint>)
                return Mat44::sRotationTranslation(parent_frame, translation.GetLocalSpacePoint1());

            return translation.GetConstraintToBody1Matrix();
        }

        Mat44 GetConstraintToBody2Matrix() const override
        {
            if constexpr (std::is_same_v<Translation, PointConstraint>)
                return Mat44::sRotationTranslation(child_frame, translation.GetLocalSpacePoint2());

            return translation.GetConstraintToBody2Matrix();
        }

        void NotifyShapeChanged(const BodyID& id, Vec3Arg offset) override
        {
            translation.NotifyShapeChanged(id, offset);
        }

        JPH::Ref<ConstraintSettings> GetConstraintSettings() const override
        {
            return nullptr;
        }
        #ifdef JPH_DEBUG_RENDERER
        void DrawConstraint(DebugRenderer* renderer) const override
        {
            translation.DrawConstraint(renderer);
        }
        #endif

        template <bool PositionOnly>
        Vec3 update_axes()
        {
            // AA2Play 0x66ed41 uses the Euler joint axes, which diverge from child-local axes during bends.
            Quat parent = mBody1->GetRotation() * parent_frame;
            Quat child = mBody2->GetRotation() * child_frame;
            Vec3 parent_z = parent.RotateAxisZ();
            Vec3 child_x = child.RotateAxisX();
            Vec3 middle = parent_z.Cross(child_x).NormalizedOr(parent.RotateAxisY());
            axes[1].direction = middle;

            // Jolt's ZYX extraction, with X and Z sharing one SIMD atan2.
            Quat relative = parent.Conjugated() * child;
            float x = relative.GetX();
            float y = relative.GetY();
            float z = relative.GetZ();
            float w = relative.GetW();
            float x_sin = 2 * (w * x + y * z);
            float x_cos = 1 - 2 * (x * x + y * y);
            float z_sin = 2 * (w * z + x * y);
            float z_cos = 1 - 2 * (y * y + z * z);
            float pitch = ASin(2 * (w * y - z * x));
            if constexpr (PositionOnly)
                if (x_cos > 0 && z_cos > 0 && std::abs(x_sin) < interior_x * x_cos && std::abs(z_sin) < interior_z * z_cos)
                    return Vec3(0, pitch, 0);

            axes[0].direction = middle.Cross(parent_z);
            axes[2].direction = child_x.Cross(middle);
            Vec4 bends = Vec4::sATan2(Vec4(x_sin, z_sin, 0, 0), Vec4(x_cos, z_cos, 1, 1));

            return Vec3(bends.GetX(), pitch, bends.GetY());
        }

        void update_linear_springs()
        {
            auto parent = mBody1->GetCenterOfMassTransform() * GetConstraintToBody1Matrix();
            auto child = mBody2->GetCenterOfMassTransform() * GetConstraintToBody2Matrix().GetTranslation();
            Vec3 displacement = parent.Multiply3x3Transposed(Vec3(child - parent.GetTranslation()));
            Vec3 velocity = Vec3::sZero();
            for (auto i = 0; i < 3; ++i)
            {
                auto motor = static_cast<SixDOFConstraint::EAxis>(i);
                if (translation.GetMotorState(motor) != EMotorState::Velocity)
                    continue;

                auto& settings = translation.GetMotorSettings(motor);
                const auto& spring = settings.mSpringSettings;
                float force = -displacement[i] * spring.mStiffness;
                velocity.SetComponent(i, force * (spring.mDamping * spring_gain));
                settings.SetForceLimit(std::abs(force));
            }

            translation.SetTargetVelocityCS(velocity);
        }

        void SaveState(StateRecorder& stream) const override
        {
            translation.SaveState(stream);
            for (const auto& axis : axes)
                axis.row.SaveState(stream);
        }

        void RestoreState(StateRecorder& stream) override
        {
            translation.RestoreState(stream);
            for (auto& axis : axes)
                axis.row.RestoreState(stream);
        }

        void ResetWarmStart() override
        {
            translation.ResetWarmStart();
            for (auto& axis : axes)
                axis.row.Deactivate();
        }

        void SetupVelocityConstraint(float seconds) override
        {
            if constexpr (std::is_same_v<Translation, SixDOFConstraint>)
                if (linear_springs)
                    update_linear_springs();

            translation.SetupVelocityConstraint(seconds);
            if (!angular_velocity)
                return;

            Vec3 angles = update_axes<false>();
            for (auto i = 0; i < 3; ++i)
                axes[i].prepare(*mBody1, *mBody2, angles[i], seconds);
        }

        void WarmStartVelocityConstraint(float ratio) override
        {
            translation.WarmStartVelocityConstraint(ratio);
            if (!angular_velocity)
                return;

            for (auto& axis : axes)
            {
                if (axis.row.IsActive())
                    axis.row.WarmStart(*mBody1, *mBody2, ratio);
            }
        }

        bool SolveVelocityConstraint(float seconds) override
        {
            bool applied = translation.SolveVelocityConstraint(seconds);
            if (!angular_velocity)
                return applied;

            for (auto& axis : axes)
            {
                if (axis.row.IsActive())
                    applied |= axis.row.SolveVelocityConstraint(*mBody1, *mBody2, axis.direction, axis.minimum_impulse, axis.maximum_impulse);
            }

            return applied;
        }

        bool SolvePositionConstraint(float seconds, float baumgarte) override
        {
            if (!angular_stops)
                return translation.SolvePositionConstraint(seconds, baumgarte);

            Vec3 angles = update_axes<true>();
            auto applied = false;
            for (auto i = 0; i < 3; ++i)
            {
                auto& axis = axes[i];
                if (axis.limit == angular_limit::free)
                    continue;

                float error = angles[i] - std::clamp(angles[i], axis.lower, axis.upper);
                if (error == 0)
                    continue;

                axis.row.CalculateConstraintProperties(*mBody1, *mBody2, axis.direction);
                applied |= axis.row.SolvePositionConstraint(*mBody1, *mBody2, error, baumgarte);
            }

            return translation.SolvePositionConstraint(seconds, baumgarte) || applied;
        }
    };
}
