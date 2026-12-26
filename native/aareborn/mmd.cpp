#include "mmd.h"
#include "face.h"
#include "encounter.h"
#include "rig.h"
#include "scene/3d/camera_3d.h"
#include "scene/3d/physics/ray_cast_3d.h"

#include <algorithm>
#include <cmath>
#include <limits>
#include <type_traits>

namespace
{
    Vector3 operator*(const Transform3D& transform, const Vector3& point)
    {
        return transform.xform(point);
    }

    Vector3 operator*(const Basis& basis, const Vector3& point)
    {
        return basis.xform(point);
    }

    Vector3 operator*(const Quaternion& rotation, const Vector3& point)
    {
        return rotation.xform(point);
    }

    struct Pose
    {
        Vector3 position;
        Quaternion rotation;

        Transform3D around(Vector3 pivot) const
        {
            return Transform3D(Basis(rotation), position + pivot - rotation * pivot);
        }

        Pose operator*(const Pose& child) const
        {
            return {position + rotation * child.position, rotation * child.rotation};
        }

        Pose scene(float scale) const
        {
            return {Vector3(position.x, position.y, -position.z) * scale, Quaternion(-rotation.x, -rotation.y, rotation.z, rotation.w)};
        }
    };

    struct CameraPose
    {
        Vector3 target, rotation;
        float distance, fov;
        bool perspective;
    };

    constexpr float curve_maximum = 127;
    constexpr auto curve_iterations = 18;

    struct Curve
    {
        uint8_t start_x, start_y, end_x, end_y;

        float solve(double target) const
        {
            double low = 0;
            double high = 1;

            for (auto iteration = 0; iteration < curve_iterations; ++iteration)
            {
                double parameter = (low + high) * 0.5;
                double x = Math::bezier_interpolate(0.0, start_x, end_x, static_cast<double>(curve_maximum), parameter);

                if (x == target)
                    return static_cast<float>(parameter);

                if (x < target)
                    low = parameter;
                else
                    high = parameter;
            }

            return static_cast<float>((low + high) * 0.5);
        }

        float evaluate(float parameter) const
        {
            return Math::bezier_interpolate(0.f, start_y, end_y, curve_maximum, parameter) / curve_maximum;
        }

        float map(float fraction) const
        {
            if (start_x == start_y && end_x == end_y)
                return fraction;

            return evaluate(solve(static_cast<double>(fraction) * curve_maximum));
        }

        float interpolate(float from, float to, float fraction) const
        {
            return from == to ? from : Math::lerp(from, to, map(fraction));
        }
    };

    struct Curves
    {
        Curve x, y, z, rotation;

        Vector3 position(Vector3 from, Vector3 to, float fraction) const
        {
            return Vector3(x.interpolate(from.x, to.x, fraction), y.interpolate(from.y, to.y, fraction), z.interpolate(from.z, to.z, fraction));
        }
    };

    struct BoneKey
    {
        Pose pose;
        Curves curves;
    };

    struct CameraKey
    {
        CameraPose pose;
        Curves curves;
        Curve distance, fov;
    };

    template <typename T>
    struct Key
    {
        int frame;
        T sample;
    };

    static_assert(sizeof(Key<BoneKey>) == 48 && sizeof(Key<CameraKey>) == 64 && sizeof(Key<bool>) == 8 && sizeof(Key<float>) == 8);

    struct Interval
    {
        int start, end;
        float fraction;
    };

    template <typename T>
    struct Timeline
    {
        const Key<T>* keys;
        int count;

        int cursor;

        Interval locate_cached(double frame)
        {
            if (keys[cursor].frame <= frame)
            {
                if (cursor + 1 == count || keys[cursor + 1].frame > frame)
                    return interval(frame, cursor);

                if (cursor + 2 == count || keys[cursor + 2].frame > frame)
                {
                    ++cursor;
                    return interval(frame, cursor);
                }
            }

            const auto result = locate(frame);
            cursor = result.start;

            return result;
        }

        int previous(double frame) const
        {
            auto low = 0;
            int high = count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (keys[middle].frame <= frame)
                    low = middle + 1;
                else
                    high = middle;
            }

            return low - 1;
        }

        Interval locate(double frame) const
        {
            return interval(frame, previous(frame));
        }

        Interval interval(double frame, int start) const
        {
            if (start < 0)
                return {0, 0, 0};

            int first = keys[start].frame;
            if (start == count - 1 || first == frame)
                return {start, start, 0};

            return {start, start + 1, static_cast<float>((frame - first) / (keys[start + 1].frame - first))};
        }
    };

    Pose sample(const Timeline<BoneKey>& track, float frame)
    {
        if (!track.count)
            return {};

        auto [start, end, fraction] = track.locate(frame);
        const Pose& from = track.keys[start].sample.pose;
        if (start == end)
            return from;

        const BoneKey& to = track.keys[end].sample;

        return {to.curves.position(from.position, to.pose.position, fraction), from.rotation.slerp(to.pose.rotation, to.curves.rotation.map(fraction))};
    }

    float morph(const Timeline<float>& track, Interval interval)
    {
        return Math::lerp(track.keys[interval.start].sample, track.keys[interval.end].sample, interval.fraction);
    }

    template <typename T>
    bool matches_keys(const Timeline<T>& keys, const Timeline<T>& other)
    {
        int previous = -1;
        for (auto i = 0; i < keys.count; ++i)
        {
            const auto& key = keys.keys[i];
            const double frame = static_cast<float>(key.frame);
            while (previous + 1 < other.count && other.keys[previous + 1].frame <= frame)
                ++previous;

            if constexpr (std::is_same_v<T, float>)
            {
                // Match GodotSharp Mathf.IsEqualApprox, whose epsilon differs from native CMP_EPSILON.
                constexpr auto epsilon = 1e-6f;
                const float sample = morph(other, other.interval(frame, previous));
                if (key.sample != sample && !(std::abs(key.sample - sample) < std::max(epsilon, epsilon * std::abs(key.sample))))
                    return false;
            }
            else if (key.sample != (previous < 0 || other.keys[previous].sample))
            {
                return false;
            }
        }

        return true;
    }

    template <typename T>
    int same_track(const Timeline<T>& left, const Timeline<T>& right)
    {
        if (!left.count || !right.count)
            return left.count == right.count;

        return matches_keys(left, right) && matches_keys(right, left);
    }

    struct Switches
    {
        const int* changes;
        int count;

        float weight(float frame) const
        {
            if (!changes)
                return 1.f;

            constexpr auto handoff = 3.f;
            constexpr float infinity = std::numeric_limits<float>::infinity();
            const int* first = changes + 1;
            const int* next = std::upper_bound(first, first + count, static_cast<double>(frame));
            if (static_cast<bool>(changes[0]) == ((next - first) % 2 == 0))
                return 1.f;

            float since = next > first ? frame - next[-1] : infinity;
            float until = next < first + count ? *next - frame : infinity;
            float width = std::min(handoff, (since + until) * 0.5f);

            return 1.f - Math::smoothstep(0.f, width, std::min(since, until));
        }
    };

    int cut(const Timeline<CameraKey>& track, double from, float to)
    {
        for (int i = track.previous(to); i > 0 && track.keys[i].frame > from; --i)
        {
            if (track.keys[i].frame == track.keys[i - 1].frame + 1)
                return 1;
        }

        return 0;
    }

    void camera(const Timeline<CameraKey>& track, float frame, CameraPose& pose)
    {
        auto [start, end, fraction] = track.locate(frame);
        pose = track.keys[start].sample.pose;
        if (track.keys[end].frame - track.keys[start].frame <= 1)
            return;

        const CameraKey& to = track.keys[end].sample;
        pose.target = to.curves.position(pose.target, to.pose.target, fraction);
        pose.rotation = pose.rotation.lerp(to.pose.rotation, to.curves.rotation.map(fraction));
        pose.distance = to.distance.interpolate(pose.distance, to.pose.distance, fraction);

        if (!pose.perspective || (to.pose.fov > 0 && to.pose.fov < 180))
            pose.fov = to.fov.interpolate(pose.fov, to.pose.fov, fraction);
    }

    struct CameraPlacement
    {
        Transform3D placement;
        Vector3 offset, current, rest;
        float scale;
        int count, actor_count, focus_group;
        const aa::camera_performer* actors;
    };

    static_assert(sizeof(CameraPlacement) == 112);

    void group_focus(CameraPlacement& shot)
    {
        aa::camera_focus focus;
        for (auto i = 0; i < shot.actor_count; ++i)
        {
            const auto& actor = shot.actors[i];
            if (actor.focus_group != shot.focus_group || (actor.bones[0] < 0 && actor.bones[1] < 0))
                continue;

            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(actor.rig));
            auto* node = ObjectDB::get_instance<Node3D>(ObjectID(actor.node));
            auto* pivot = ObjectDB::get_instance<Node3D>(ObjectID(actor.pivot));
            if (!rig || !node || !pivot)
                continue;

            const auto& placement = pivot->get_global_transform();
            focus.world = node->get_global_transform();
            focus.offset = actor.offset;
            focus.basis = focus.offset == Vector3() ? Basis() : placement.basis;
            focus.reference = actor.has_reference ? actor.reference : Vector3();
            focus.pivot = actor.has_reference ? placement.origin : Vector3();
            focus.accumulate(*rig, actor.bones[0], actor.bones[1]);
            ++shot.count;
        }

        shot.current = focus.current;
        shot.rest = focus.rest;
    }

    void orbit(uint64_t id, const Timeline<CameraKey>& track, float frame, CameraPlacement& shot)
    {
        CameraPose pose;
        camera(track, frame, pose);
        auto* camera = ObjectDB::get_instance<Camera3D>(ObjectID(id));
        if (!camera)
            return;

        if (shot.actor_count)
            group_focus(shot);

        const auto& placement = shot.placement;
        const float scale = shot.scale;
        Basis axes = Basis::from_euler(Vector3(pose.rotation.x, pose.rotation.y, -pose.rotation.z));
        float distance = -pose.distance * scale;
        Vector3 target = Vector3(pose.target.x, pose.target.y, -pose.target.z) * scale;

        if (!pose.perspective && distance < 0)
            axes = Basis(-axes.get_column(0), -axes.get_column(1), axes.get_column(2));

        float width = Math::abs(distance) * placement.basis.get_column(0).length();
        auto transform = aa::compose(placement, Transform3D(axes, target + axes.get_column(2) * distance)).orthonormalized();
        if (shot.count)
        {
            shot.current /= static_cast<float>(shot.count);
            transform.origin += shot.current - shot.rest / static_cast<float>(shot.count);
        }
        else
        {
            transform.origin += placement.basis.xform(shot.offset);
        }

        if (camera->get_transform() != transform)
            camera->set_transform(transform);

        const auto aspect = pose.perspective ? Camera3D::KEEP_HEIGHT : Camera3D::KEEP_WIDTH;
        if (camera->get_keep_aspect_mode() != aspect)
            camera->set_keep_aspect_mode(aspect);

        if (pose.perspective)
            camera->set_perspective(pose.fov, camera->get_near(), camera->get_far());
        else
            camera->set_orthogonal(width == 0 ? camera->get_near() : width, camera->get_near(), camera->get_far());
    }

    struct Joint
    {
        int index, parent;
        Vector3 origin;
        Vector3 rest_position;
        Basis parent_inverse;
        Quaternion parent_inverse_rotation, rest_rotation, rest_inverse_rotation;

        Quaternion pose_rotation(Quaternion rotation) const
        {
            return (parent_inverse_rotation * rotation * rest_rotation).normalized();
        }

        Pose local_pose(Pose pose) const
        {
            return {rest_position + parent_inverse * pose.position, pose_rotation(pose.rotation)};
        }

        Quaternion read_rotation_delta(AACharacterRig& rig) const
        {
            return parent_inverse_rotation.inverse() * rig.poses[index].rotation * rest_inverse_rotation;
        }

        Quaternion local_rotation(Basis parent_basis, Quaternion world_delta) const
        {
            return parent_basis.get_rotation_quaternion().inverse() * world_delta * rest_rotation;
        }

        void write(AACharacterRig& rig, Pose local) const
        {
            const auto& current = rig.poses[index];
            if (current.local.origin == local.position && current.rotation == local.rotation)
                return;

            auto& pose = rig.modify(index);
            pose.local.origin = local.position;
            pose.rotation = local.rotation;
            pose.dirty = true;
        }

        void apply(AACharacterRig& rig, Pose pose) const
        {
            write(rig, local_pose(pose));
        }

        Vector3 apply_offset(AACharacterRig& rig, Pose offset) const
        {
            Quaternion rotation = rig.poses[index].rotation;
            Vector3 shift;

            if (offset.position != Vector3())
            {
                shift = rotation * (rest_inverse_rotation * offset.position);
                rig.modify(index).local.origin += shift;
            }

            if (offset.rotation != Quaternion())
            {
                auto& pose = rig.modify(index);
                pose.rotation = (rotation * rest_inverse_rotation * offset.rotation * rest_rotation).normalized();
                pose.dirty = true;
            }

            return shift;
        }
    };

    struct Channel
    {
        Timeline<BoneKey> track;
        Pose pose;

        Pose at(float frame, float scale) const
        {
            return sample(track, frame).scene(scale);
        }
    };

    static_assert(sizeof(Channel) == 48);

    // Only enqueue nonlinear curves. Rotation-only tracks can fill a batch across bones.
    struct CurveBatch
    {
        static constexpr int size = sizeof(simd::lane) / sizeof(double);
        double start[size], end[size], target[size];

        struct Results
        {
            static constexpr auto capacity = 4;
            const Curve* curves[capacity];
            float* weights[capacity];
            int count;

            void publish(float parameter) const
            {
                for (auto i = 0; i < count; ++i)
                {
                    auto previous = 0;
                    while (previous < i && (curves[i]->start_y != curves[previous]->start_y || curves[i]->end_y != curves[previous]->end_y))
                        ++previous;

                    *weights[i] = previous < i ? *weights[previous] : curves[i]->evaluate(parameter);
                }
            }
        };

        Results results[size];
        int count = 0;

        void flush()
        {
            double parameter[size];
            // Midpoints are exact binary fractions. Freeze a lane on an exact hit.
            #if defined(__aarch64__) || defined(_M_ARM64)
            auto a = vld1q_f64(start); auto b = vld1q_f64(end); auto goal = vld1q_f64(target); auto t = vdupq_n_f64(.5); auto step = vdupq_n_f64(.25); for (int i = 0; i < curve_iterations; ++i)
            {
                auto u = vsubq_f64(vdupq_n_f64(1), t);
                auto square = vmulq_f64(t, t);
                auto first = vmulq_n_f64(vmulq_f64(vmulq_f64(a, vmulq_f64(u, u)), t), 3);
                auto second = vmulq_n_f64(vmulq_f64(vmulq_f64(b, u), square), 3);
                auto x = vaddq_f64(vaddq_f64(first, second), vmulq_n_f64(vmulq_f64(square, t), curve_maximum));
                t = vbslq_f64(vcltq_f64(x, goal), vaddq_f64(t, step), vbslq_f64(vcgtq_f64(x, goal), vsubq_f64(t, step), t));
                step = vmulq_n_f64(step, .5);
            } vst1q_f64(parameter, t);
            #else
            auto a = _mm256_loadu_pd(start);
            auto b = _mm256_loadu_pd(end);
            auto goal = _mm256_loadu_pd(target);
            auto t = _mm256_set1_pd(.5);
            auto step = _mm256_set1_pd(.25);
            for (auto i = 0; i < curve_iterations; ++i)
            {
                auto u = _mm256_sub_pd(_mm256_set1_pd(1), t);
                auto square = _mm256_mul_pd(t, t);
                auto first = _mm256_mul_pd(_mm256_mul_pd(_mm256_mul_pd(a, _mm256_mul_pd(u, u)), t), _mm256_set1_pd(3));
                auto second = _mm256_mul_pd(_mm256_mul_pd(_mm256_mul_pd(b, u), square), _mm256_set1_pd(3));
                auto x = _mm256_add_pd(_mm256_add_pd(first, second), _mm256_mul_pd(_mm256_mul_pd(square, t), _mm256_set1_pd(curve_maximum)));
                auto down = _mm256_and_pd(step, _mm256_cmp_pd(x, goal, _CMP_GT_OQ));
                auto up = _mm256_and_pd(step, _mm256_cmp_pd(x, goal, _CMP_LT_OQ));
                t = _mm256_add_pd(t, _mm256_sub_pd(up, down));
                step = _mm256_mul_pd(step, _mm256_set1_pd(.5));
            }
            _mm256_storeu_pd(parameter, t);
            #endif

            for (auto i = 0; i < size; ++i)
                results[i].publish(static_cast<float>(parameter[i]));

            count = 0;
        }

        void add(const Curve& curve, float fraction, float& weight)
        {
            if (curve.start_x == curve.start_y && curve.end_x == curve.end_y)
            {
                weight = fraction;
                return;
            }

            const double goal = static_cast<double>(fraction) * curve_maximum;
            int lane = count - 1;
            while (lane >= 0 && (target[lane] != goal || start[lane] != curve.start_x || end[lane] != curve.end_x || results[lane].count == Results::capacity))
                --lane;

            if (lane < 0)
            {
                if (count == size)
                    flush();

                lane = count++;
                start[lane] = curve.start_x;
                end[lane] = curve.end_x;
                target[lane] = goal;
                results[lane].count = 0;
            }

            auto& group = results[lane];
            group.curves[group.count] = &curve;
            group.weights[group.count++] = &weight;
        }

        void finish()
        {
            if (count == size)
            {
                flush();
                return;
            }

            for (auto i = 0; i < count; ++i)
                results[i].publish(results[i].curves[0]->solve(target[i]));
        }
    };

    void sample_channels(Channel* channels, int count, float frame, float scale)
    {
        struct Pending
        {
            const Pose* from;
            const Pose* to;
            Pose* output;
            Vector3 position;
            float rotation;
        };

        constexpr auto block = 32;
        Pending pending[block];
        for (auto base = 0; base < count; base += block)
        {
            CurveBatch batch;
            auto used = 0;
            for (int i = base; i < std::min(count, base + block); ++i)
            {
                auto& channel = channels[i];
                auto& track = channel.track;
                if (!track.count)
                {
                    channel.pose = {};
                    continue;
                }

                auto interval = track.locate_cached(frame);
                const Pose& from = track.keys[interval.start].sample.pose;
                if (interval.start == interval.end)
                {
                    channel.pose = from.scene(scale);
                    continue;
                }

                const auto& key = track.keys[interval.end].sample;
                Pending& item = pending[used++];
                item.from = &from;
                item.to = &key.pose;
                item.output = &channel.pose;
                item.position = Vector3();
                if (from.position.x != key.pose.position.x)
                    batch.add(key.curves.x, interval.fraction, item.position.x);
                if (from.position.y != key.pose.position.y)
                    batch.add(key.curves.y, interval.fraction, item.position.y);
                if (from.position.z != key.pose.position.z)
                    batch.add(key.curves.z, interval.fraction, item.position.z);
                batch.add(key.curves.rotation, interval.fraction, item.rotation);
            }

            batch.finish();

            for (auto i = 0; i < used; ++i)
            {
                const Pending& item = pending[i];
                auto position = item.from->position + (item.to->position - item.from->position) * item.position;
                auto rotation = item.from->rotation.slerp(item.to->rotation, item.rotation);
                *item.output = Pose {position, rotation}.scene(scale);
            }
        }
    }

    struct Influence
    {
        int index;
        float weight;
        Vector3 curl_splay_axis;

        Pose weighted(Pose pose) const
        {
            if (curl_splay_axis != Vector3())
            {
                constexpr auto full_curl = 55.f;
                constexpr float splay = -8.f;
                float curl = 2.f * Math::atan2(Math::abs(pose.rotation.z), Math::abs(pose.rotation.w));
                float amount = std::min(1.f, curl / Math::deg_to_rad(full_curl));

                return {Vector3(), Quaternion(curl_splay_axis, Math::deg_to_rad(splay) * (weight * amount))};
            }

            if (weight == 1.f)
                return pose;

            Quaternion rotation = weight < 0 ? pose.rotation.inverse() : pose.rotation;

            return {Vector3(), Math::abs(weight) == 1.f ? rotation : Quaternion().slerp(rotation, Math::abs(weight))};
        }
    };

    struct Binding
    {
        Joint joint;
        Quaternion parent_inverse, bone;
        Vector3 offset;
        int upstream, count;
        Influence influences[4];

        template <bool cached>
        Pose local_at(const Channel* channels, float frame, float scale) const
        {
            auto read = [&](int index)
            {
                return cached ? channels[index].pose : channels[index].at(frame, scale);
            };

            Pose pose;
            if (upstream)
            {
                pose = read(upstream);
                pose.position = pose.position + pose.rotation * offset - offset;
            }

            for (auto i = 0; i < count; ++i)
                pose = pose * influences[i].weighted(read(influences[i].index));

            return joint.local_pose({parent_inverse * pose.position, parent_inverse * pose.rotation * bone});
        }
    };

    struct ArmChain
    {
        Joint collar, arm, elbow, wrist, elbow_skin;
        Vector3 target_origin;
        int target;
        Switches switches;
    };

    struct LegBinding
    {
        Joint thigh, shin, ankle, toe, kneecap, upper_hip, outer_hip;
        Basis thigh_parent_rest, ankle_rest_inverse;
        Vector3 rest_forward, rest_lateral, ik_parent_origin, ankle_to_toe;
        int ik_parent, foot_ik, ankle_fk, thigh_offset, knee_offset, ankle_offset, toe_ik, toe_end, toe_deformation;
        bool has_foot_target, has_foot_orientation;
        Switches foot_switch, toe_switch;
    };

    struct Body
    {
        Joint root, hip, spine, chest, neck, head;
        int parent, center, groove, waist, lower_body_motion, spine_motion, chest_motion, neck_motion, head_motion;
        Vector3 center_pivot, groove_pivot, waist_pivot;
        float scale, arm_length;
        bool fit_waist, has_lower_body_rotation;
        ArmChain left_arm, right_arm;
        LegBinding left_leg, right_leg;
    };

    struct Playback
    {
        uint64_t rig, support, skeleton;
        const Body* body;
        Channel* channels;
        const Binding* bindings;
        const int* by_bone;
        int channel_count, binding_count;
        aa::HeadBinding head;
        const aa::HeadPiece* pieces;
        int piece_count, reset_head;
    };

    static_assert(sizeof(Playback) == 144);

    struct BendPlane
    {
        Vector3 axis, keyed, forward;
        Quaternion parent_rotation;
    };

    struct LegChain
    {
        Transform3D parent_inverse, thigh;
        Vector3 knee, ankle;
        float upper_length = thigh.origin.distance_to(knee);
        float lower_length = knee.distance_to(ankle);
    };

    struct LegSample
    {
        Transform3D foot_controller;
        Vector3 target;
        LegChain chain;
        float weight, lift;
    };

    struct AnkleFit
    {
        float foot_weight, toe_weight, chain_weight, grounding;
    };

    struct WaistGeometry
    {
        Basis parent_basis;
        Vector3 scale;
    };

    struct ArmTargets
    {
        Vector3 current_elbow, fitted_elbow, wrist;
    };

    struct JointState
    {
        Transform3D parent;
        Vector3 position;
        Quaternion rotation;
        Vector3 scale;
    };

    struct ChainPose
    {
        Transform3D parent, root;
        Vector3 middle, end;
    };

    constexpr Vector3 up_axis(0, 1, 0);
    constexpr Vector3 back_axis(0, 0, 1);
    constexpr auto ReferenceLegLength = 9.42f;
    constexpr auto NeckPitchAtHeadFraction = 0.5f;
    constexpr float WaistBlendFraction = 1.f / 3.f;
    constexpr auto FullWaistBlendAlignmentSquared = 0.0625f;
    constexpr auto MinimumReach = 0.00001f;
    constexpr auto ReliableBend = 0.24f;
    constexpr auto AmbiguousBend = 0.11f;
    constexpr auto ArmReachReserve = 0.99f;
    constexpr auto MaximumShoulderSwing = 0.24f;
    constexpr auto MaximumChestReachFraction = 0.10f;
    constexpr auto ReferenceUpperArmFraction = 0.585f;
    constexpr auto CloseWristDistanceFraction = 0.15f;
    constexpr auto OpenWristDistanceFraction = 0.37f;
    constexpr auto CrossedWristFadeFraction = 0.035f;
    constexpr auto HandSeparationFit = 0.5f;
    constexpr Vector2 BendConfidence(AmbiguousBend, ReliableBend);

    struct LegReach
    {
        Basis ParentInverse;
        Vector3 Offset;
        float Length, Contact;
        static constexpr auto BentReachFraction = 0.995f;
        static constexpr auto ReachTransitionFraction = 0.015f;
        static constexpr auto MaximumPelvisDropFraction = 0.12f;
        static constexpr auto MaximumExtraDropFraction = 0.05f;
        static constexpr auto MaximumPelvisSlideFraction = 0.10f;
        static constexpr auto ResidualDropWeight = 0.45f;

        float Lowering() const
        {
            if (Contact <= 0.f)
                return 0.f;

            float bentReach = Length * BentReachFraction;
            float reachSquared = Offset.length_squared();

            if (reachSquared <= bentReach * bentReach)
                return 0.f;

            Vector3 localUp = ParentInverse * up_axis;
            float units = localUp.length();
            float belowHip = -Offset.dot(localUp / units);
            float horizontalSquared = reachSquared - belowHip * belowHip;
            float heightAtReach = Math::sqrt(std::max(0.f, bentReach * bentReach - horizontalSquared));
            float lowering = std::clamp(belowHip - heightAtReach, 0.f, Length * MaximumPelvisDropFraction);
            float approach = Math::smoothstep(0.f, Length * ReachTransitionFraction, Math::sqrt(reachSquared) - bentReach);

            return lowering * Contact * approach / units;
        }

        Vector3 RemainingShift(Vector3 pelvisShift) const
        {
            if (Contact <= 0.f)
                return Vector3();

            Vector3 reach = Offset - ParentInverse * pelvisShift;
            float bentReach = Length * BentReachFraction;
            float excessSquared = reach.length_squared() - bentReach * bentReach;

            if (excessSquared <= 0.f)
                return Vector3();

            Vector3 rigReach = ParentInverse.inverse() * reach;
            auto direction = Vector3(rigReach.x, std::min(rigReach.y, 0.f) * ResidualDropWeight, rigReach.z);
            Vector3 localDirection = ParentInverse * direction;
            float along = reach.dot(localDirection);

            if (along <= MinimumReach)
                return Vector3();

            // Find the first point on the leg's reach sphere along the direction of the shift.
            float directionSquared = localDirection.length_squared();
            float discriminant = along * along - directionSquared * excessSquared;
            float distance = discriminant >= 0.f ? excessSquared / (along + Math::sqrt(discriminant)) : along / directionSquared;
            Vector3 shift = direction * distance;
            float rigLength = Length / (ParentInverse * up_axis).length();
            Vector3 horizontal = shift.slide(up_axis).limit_length(rigLength * MaximumPelvisSlideFraction);
            float vertical = std::max(shift.y, -rigLength * MaximumExtraDropFraction);
            float approach = Math::smoothstep(0.f, Length * ReachTransitionFraction, reach.length() - bentReach);

            return (horizontal + up_axis * vertical) * (Contact * approach);
        }

        float LimitShift(Vector3 pelvisShift, Vector3 adjustment) const
        {
            if (Length <= 0.f)
                return 1.f;

            Vector3 reach = Offset - ParentInverse * pelvisShift;
            Vector3 movement = ParentInverse * adjustment;
            float bentReach = Length * BentReachFraction;
            float currentSquared = reach.length_squared();
            float allowedSquared = std::max(currentSquared, bentReach * bentReach);

            if ((reach - movement).length_squared() <= allowedSquared)
                return 1.f;

            // Preserve the opposite foot's reach as the pelvis moves toward the extending leg.
            float movementSquared = movement.length_squared();
            float along = reach.dot(movement);
            float remaining = allowedSquared - currentSquared;

            return std::clamp((along + Math::sqrt(along * along + movementSquared * remaining)) / movementSquared, 0.f, 1.f);
        }
    };

    struct Player
    {
        AACharacterRig& rig;
        const Playback& request;
        const Body& body;
        Channel* channels;

        void SetBonePosePosition(int index, Vector3 position)
        {
            if (rig.poses[index].local.origin != position)
                rig.modify(index).local.origin = position;
        }

        void SetBonePoseRotation(int index, Quaternion rotation)
        {
            if (rig.poses[index].rotation == rotation)
                return;

            auto& pose = rig.modify(index);
            pose.rotation = rotation;
            pose.dirty = true;
        }

        Transform3D parent_of(int index)
        {
            int parent = rig.get_bone_parent(index);

            return parent < 0 ? Transform3D() : rig.get_bone_global_pose(parent);
        }

        JointState ReadJoint(int index)
        {
            auto& pose = rig.poses[index];

            return {parent_of(index), pose.local.origin, pose.rotation, pose.scale};
        }

        ChainPose ReadChain(int root, int middle, int end)
        {
            return {parent_of(root), rig.get_bone_pose(root), rig.get_bone_global_pose(middle).origin, rig.get_bone_global_pose(end).origin};
        }

        Pose FittedWaist(Pose spine, Quaternion lower)
        {
            if (body.fit_waist)
                spine.rotation = FitWaistRotation(spine.rotation, lower);

            return spine;
        }

        void FitCloseHands()
        {
            Transform3D leftWrist = rig.get_bone_global_pose(body.left_arm.wrist.index);
            Transform3D rightWrist = rig.get_bone_global_pose(body.right_arm.wrist.index);
            Vector3 gap = leftWrist.origin - rightWrist.origin;
            float openWristDistance = body.arm_length * OpenWristDistanceFraction;

            if (gap.length_squared() >= openWristDistance * openWristDistance)
                return;

            Vector3 leftShoulder = rig.get_bone_global_pose(body.left_arm.arm.index).origin;
            Vector3 rightShoulder = rig.get_bone_global_pose(body.right_arm.arm.index).origin;
            Vector3 across = (leftShoulder - rightShoulder).normalized();
            float order = Math::smoothstep(0.f, body.arm_length * CrossedWristFadeFraction, gap.dot(across));

            if (order <= 0.f)
                return;

            Vector3 leftElbow = rig.get_bone_global_pose(body.left_arm.elbow.index).origin;
            Vector3 rightElbow = rig.get_bone_global_pose(body.right_arm.elbow.index).origin;
            Vector3 difference = WristProportionOffset(leftElbow - leftShoulder, leftWrist.origin - leftElbow) - WristProportionOffset(rightElbow - rightShoulder, rightWrist.origin - rightElbow);
            float outward = difference.dot(across);

            if (outward <= 0.f)
                return;

            // Leave crossed wrists and isolated hand gestures to their keys. A close pair can overrun when AA2 has proportionally longer forearms.
            float proximity = 1.f - Math::smoothstep(body.arm_length * CloseWristDistanceFraction, openWristDistance, gap.length());
            Vector3 shift = across * (outward * HandSeparationFit * 0.5f * order * proximity);
            FitWrist(body.left_arm, leftWrist, shift);
            FitWrist(body.right_arm, rightWrist, -shift);
        }

        static Vector3 WristProportionOffset(Vector3 upper, Vector3 lower)
        {
            float upperLength = upper.length();
            float lowerLength = lower.length();
            float difference = (upperLength + lowerLength) * ReferenceUpperArmFraction - upperLength;

            return (upper / upperLength - lower / lowerLength) * difference;
        }

        void FitWrist(const ArmChain& chain, Transform3D wrist, Vector3 shift)
        {
            ChainPose joints = ReadChain(chain.arm.index, chain.elbow.index, chain.wrist.index);
            Transform3D parent = joints.parent;
            Transform3D inverse = parent.affine_inverse();
            Vector3 shoulder = joints.root.origin;
            Vector3 elbow = inverse * joints.middle;
            Vector3 hand = inverse * wrist.origin;
            Vector3 offset = inverse.basis * shift;
            Vector3 reach = hand + offset - shoulder;
            Vector3 direction = reach.normalized();
            float upperLength = shoulder.distance_to(elbow);
            float lowerLength = elbow.distance_to(hand);
            float distance = std::clamp(reach.length(), std::max(Math::abs(upperLength - lowerLength), MinimumReach), upperLength + lowerLength);
            float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2.f * distance);
            float radius = Math::sqrt(std::max(0.f, upperLength * upperLength - along * along));
            Vector3 bend = (elbow - shoulder).slide(direction);

            if (bend.length_squared() < MinimumReach)
                return;

            AimArm(chain, parent, ArmTargets {elbow, shoulder + direction * along + bend.normalized() * radius, shoulder + direction * distance}, 1.f);
            Quaternion wristParent = rig.get_bone_global_pose(chain.wrist.parent).basis.get_rotation_quaternion();
            SetBonePoseRotation(chain.wrist.index, (wristParent.inverse() * wrist.basis.get_rotation_quaternion()).normalized());
        }

        void AimArm(const ArmChain& chain, Transform3D parent, ArmTargets targets, float weight)
        {
            Quaternion armBefore = rig.poses[chain.arm.index].rotation;
            Quaternion elbowBefore = rig.poses[chain.elbow.index].rotation;
            Aim(chain.arm.index, parent * targets.current_elbow, parent * targets.fitted_elbow);
            Aim(chain.elbow.index, rig.get_bone_global_pose(chain.wrist.index).origin, parent * targets.wrist);

            if (weight < 1.f)
            {
                BlendJoint(chain.arm, armBefore, weight);
                BlendJoint(chain.elbow, elbowBefore, weight);
            }

            if (chain.elbow_skin.index >= 0)
            {
                Quaternion turn = rig.poses[chain.elbow.index].rotation * elbowBefore.inverse();
                SetBonePoseRotation(chain.elbow_skin.index, (Quaternion().slerp(turn, 0.5f) * rig.poses[chain.elbow_skin.index].rotation).normalized());
            }
        }

        Pose HipPose(Pose center, Pose groove, Pose waist)
        {
            Transform3D transform = center.around(body.center_pivot) * groove.around(body.groove_pivot) * waist.around(body.waist_pivot);

            return Pose {transform * body.hip.origin - body.hip.origin, transform.basis.get_rotation_quaternion()};
        }

        Transform3D BaseBoneAt(int index, float frame, int ancestor = -1, const Transform3D* world = nullptr)
        {
            if (world && index == ancestor)
                return *world;

            int parentIndex = rig.get_bone_parent(index);
            Transform3D parent = parentIndex < 0 ? Transform3D() : BaseBoneAt(parentIndex, frame, ancestor, world);

            return parent * LocalBoneAt(index, frame, parent.basis);
        }

        Transform3D LocalBoneAt(int index, float frame, Basis parentBasis)
        {
            Pose local;

            if (index == body.root.index)
            {
                local = body.root.local_pose(channels[body.parent].at(frame, body.scale));
            }
            else if (index == body.hip.index)
            {
                local = body.hip.local_pose(HipPose(channels[body.center].at(frame, body.scale), channels[body.groove].at(frame, body.scale), channels[body.waist].at(frame, body.scale)));
            }
            else if (index == body.spine.index)
            {
                Pose spine = channels[body.spine_motion].at(frame, body.scale);
                local = body.spine.local_pose(FittedWaist(spine, channels[body.lower_body_motion].at(frame, body.scale).rotation));
            }
            else if (index == body.chest.index)
            {
                Pose spine = channels[body.spine_motion].at(frame, body.scale);
                Pose waist = FittedWaist(spine, channels[body.lower_body_motion].at(frame, body.scale).rotation);
                local = body.chest.local_pose(channels[body.chest_motion].at(frame, body.scale));

                if (waist.rotation != spine.rotation)
                {
                    Quaternion fitted = body.spine.pose_rotation(waist.rotation);
                    Vector3 scale = rig.poses[body.spine.index].scale;
                    Basis waistBasis = Basis(fitted) * Basis::from_scale(scale);
                    local = PreserveChestPose(WaistGeometry {parentBasis * waistBasis.inverse(), scale}, body.spine.pose_rotation(spine.rotation), fitted, local);
                }
            }
            else if (request.by_bone[index])
            {
                local = request.bindings[request.by_bone[index] - 1].local_at<false>(channels, frame, body.scale);
            }
            else
            {
                return rig.get_bone_pose(index);
            }

            return Transform3D(Basis(local.rotation) * Basis::from_scale(rig.poses[index].scale), local.position);
        }

        void ApplySpine()
        {
            Pose spine = channels[body.spine_motion].pose;
            Pose chest = channels[body.chest_motion].pose;
            Pose waist = FittedWaist(spine, channels[body.lower_body_motion].pose.rotation);
            Pose localWaist = body.spine.local_pose(waist);
            Pose localChest = body.chest.local_pose(chest);

            if (waist.rotation != spine.rotation)
            {
                JointState joint = ReadJoint(body.spine.index);
                auto geometry = WaistGeometry {joint.parent.basis, joint.scale};
                localChest = PreserveChestPose(geometry, body.spine.pose_rotation(spine.rotation), localWaist.rotation, localChest);
            }

            body.spine.write(rig, localWaist);
            body.chest.write(rig, localChest);
        }

        Quaternion FitWaistRotation(Quaternion upper, Quaternion lower)
        {
            if (body.has_lower_body_rotation)
            {
                // DEVIATION: the AA2 waist connects the independently keyed MMD hips and chest.
                float alignment = upper.dot(lower);
                // The shortest route between the two rotations changes at a half turn.
                float weight = WaistBlendFraction * Math::smoothstep(0.f, FullWaistBlendAlignmentSquared, alignment * alignment);

                return upper.slerp(lower, weight);
            }

            float twistSquared = upper.y * upper.y + upper.w * upper.w;

            if ((upper.x == 0.f && upper.z == 0.f) || twistSquared <= MinimumReach)
                return upper;

            // Without a lower-body rotation the waist carries the turn and shares the bend with the chest.
            Quaternion yaw = Quaternion(0.f, upper.y, 0.f, upper.w).normalized();
            Quaternion bend = yaw.inverse() * upper;
            float bendWeight = WaistBlendFraction * Math::smoothstep(0.f, FullWaistBlendAlignmentSquared, twistSquared);

            return yaw * bend.slerp(Quaternion(), bendWeight);
        }

        static Pose PreserveChestPose(WaistGeometry geometry, Quaternion authoredWaistRotation, Quaternion fittedWaistRotation, Pose chest)
        {
            auto waistScale = Basis::from_scale(geometry.scale);
            Basis authoredWaist = geometry.parent_basis * Basis(authoredWaistRotation) * waistScale;
            Basis posedWaist = geometry.parent_basis * Basis(fittedWaistRotation) * waistScale;
            Basis inverse = posedWaist.inverse();

            // Changing the waist pivot must preserve the chest's path through the character's nonuniform figure scale.
            Quaternion authoredChestRotation = (authoredWaist * Basis(chest.rotation)).get_rotation_quaternion();

            return Pose {inverse * (authoredWaist * chest.position), (inverse * Basis(authoredChestRotation)).get_rotation_quaternion()};
        }

        void ApplyNeck()
        {
            Pose neck = channels[body.neck_motion].pose;
            Pose head = channels[body.head_motion].pose;

            if (Math::abs(neck.rotation.x) > MinimumReach)
            {
                // DEVIATION: MMD applies all keyed neck pitch at its neck pivot; split it on AA2 to shorten the head's arc around the lower neck.
                Quaternion pitch = Quaternion(neck.rotation.x, 0.f, 0.f, neck.rotation.w).normalized();

                if (pitch.w == 0.f && pitch.x < 0.f)
                    pitch = -pitch;

                Quaternion headPitch = Quaternion().slerp(pitch, NeckPitchAtHeadFraction);
                neck.rotation = neck.rotation * headPitch.inverse();
                head = Pose {Vector3(), headPitch} * head;
            }

            body.neck.apply(rig, neck);
            body.head.apply(rig, head);
        }

        static Vector3 FitPelvis(const LegReach& left, const LegReach& right)
        {
            Vector3 lowering = (-up_axis) * std::max(left.Lowering(), right.Lowering());
            Vector3 towardLeft = left.RemainingShift(lowering);
            Vector3 towardRight = right.RemainingShift(lowering);
            float leftWeight = towardLeft.length_squared();
            float rightWeight = towardRight.length_squared();
            float weight = leftWeight + rightWeight;

            if (weight <= MinimumReach * MinimumReach)
                return lowering;

            Vector3 adjustment = (towardLeft * leftWeight + towardRight * rightWeight) / weight;
            float allowed = std::min(left.LimitShift(lowering, adjustment), right.LimitShift(lowering, adjustment));

            return lowering + adjustment * allowed;
        }

        void SupportPelvis(Node3D& skeleton, RayCast3D& support, Vector3 pelvisShift)
        {
            Vector3 left = skeleton.to_global(rig.get_bone_global_pose(body.left_leg.thigh.index).origin);
            Vector3 right = skeleton.to_global(rig.get_bone_global_pose(body.right_leg.thigh.index).origin);
            Vector3 center = (left + right) * 0.5f;
            float radius = left.distance_to(right) * 0.5f;
            Basis rigBasis = skeleton.get_global_basis();
            float lift = ProbeSupport(support, center, radius, -(rigBasis * pelvisShift).y);
            Vector3 slide = pelvisShift.slide(up_axis);

            if (slide != Vector3())
            {
                float originalLift = ProbeSupport(support, center - rigBasis * slide, radius, -pelvisShift.y * rigBasis.get_column(1).y);

                if (originalLift > std::max(0.f, lift))
                {
                    // Keep the original support when the lateral shift would carry the hips off a seat edge.
                    ShiftPelvis(-slide);
                    lift = originalLift;
                }
            }

            if (lift > 0.f)
                ShiftPelvis(rigBasis.inverse() * (up_axis * lift));
        }

        static float ProbeSupport(RayCast3D& support, Vector3 center, float radius, float drop)
        {
            // Keep the uncorrected probe's upper reach so the pelvis can still find a raised seat.
            float extension = std::max(0.f, drop);
            support.set_global_position(center + up_axis * (radius + extension));
            support.set_target_position((-up_axis) * (2.f * radius + extension));
            support.force_raycast_update();

            if (!support.is_colliding() || support.get_collision_normal().y <= 0.f)
                return 0.f;

            return support.get_collision_point().y - (center.y - radius);
        }

        void ShiftPelvis(Vector3 shift)
        {
            JointState hip = ReadJoint(body.hip.index);
            SetBonePosePosition(body.hip.index, hip.position + hip.parent.basis.inverse() * shift);
        }

        void Aim(int joint, Vector3 endpoint, Vector3 target)
        {
            JointState state = ReadJoint(joint);
            Transform3D inverse = state.parent.affine_inverse();
            Vector3 current = inverse * endpoint - state.position;
            Vector3 desired = inverse * target - state.position;

            if (desired.length_squared() <= MinimumReach * MinimumReach)
                return;

            auto correction = Quaternion(current.normalized(), desired.normalized());
            SetBonePoseRotation(joint, (correction * state.rotation).normalized());
        }

        void BlendJoint(const Joint& joint, Quaternion direct, float weight)
        {
            SetBonePoseRotation(joint.index, direct.slerp(rig.poses[joint.index].rotation, weight).normalized());
        }

        template <typename Sample>
        static Vector3 FitBendPlane(BendPlane plane, float frame, Sample sample, Vector2 confidence)
        {
            constexpr auto interval = 0.25f;
            constexpr auto searchSteps = 12;
            float strength = plane.keyed.length();

            if (strength >= confidence.y)
                return plane.keyed / strength;

            Quaternion inverse = plane.parent_rotation.inverse();
            float beforeFrame = frame;
            float afterFrame = frame;
            float grid = Math::floor(frame / interval) * interval;
            auto Find = [&](float first, float delta)
            {
                for (auto step = 0; step < searchSteps; step++)
                {
                    float candidateFrame = first + delta * step;

                    if (candidateFrame < 0.f)
                        break;

                    Vector3 candidate = sample(candidateFrame);

                    if (candidate.length_squared() < confidence.y * confidence.y)
                        continue;

                    Vector3 projected = (inverse * candidate).slide(plane.axis);

                    if (projected.length_squared() < MinimumReach)
                        continue;

                    if (delta < 0.f)
                        beforeFrame = candidateFrame;
                    else
                        afterFrame = candidateFrame;

                    return projected.normalized();
                }

                return Vector3();
            };

            Vector3 before = Find(grid, -interval);
            Vector3 after = Find(grid + interval, interval);
            Vector3 stable;

            if (before != Vector3() && after != Vector3())
            {
                float t = Math::smoothstep(beforeFrame, afterFrame, frame);
                stable = before.rotated(plane.axis, before.signed_angle_to(after, plane.axis) * t);
            }
            else if (before != Vector3() || after != Vector3())
            {
                stable = before != Vector3() ? before : after;
            }
            else
            {
                stable = plane.forward.slide(plane.axis).normalized();

                if (stable == Vector3())
                {
                    stable[plane.axis.abs().min_axis_index()] = 1.f;
                    stable = stable.slide(plane.axis).normalized();
                }
            }

            float weight = Math::smoothstep(confidence.x, confidence.y, strength);

            return weight <= 0.f ? stable : stable.rotated(plane.axis, stable.signed_angle_to(plane.keyed / strength, plane.axis) * weight);
        }
    };

    struct Arm : Player
    {
        const ArmChain& chain;
        float Weight = 0;
        Vector3 target_position;

        Vector3 Prepare(float frame, Transform3D root)
        {
            Weight = chain.switches.weight(frame);

            if (Weight <= 0.f)
                return Vector3();

            target_position = root * (chain.target_origin + channels[chain.target].pose.position);
            ChainPose joints = ReadChain(chain.arm.index, chain.elbow.index, chain.wrist.index);
            Transform3D parent = joints.parent;
            Transform3D inverse = parent.affine_inverse();
            Vector3 shoulder = joints.root.origin;
            Vector3 elbow = inverse * joints.middle;
            Vector3 wrist = inverse * joints.end;
            float length = shoulder.distance_to(elbow) + elbow.distance_to(wrist);
            Vector3 reach = inverse * target_position - shoulder;
            float distance = reach.length();
            float excess = distance - length * ArmReachReserve;

            if (excess <= 0.f)
                return Vector3();

            JointState collar = ReadJoint(chain.collar.index);
            Transform3D clavicleParent = collar.parent.affine_inverse();
            Vector3 pivot = collar.position;
            Vector3 current = clavicleParent * (parent * shoulder) - pivot;
            Vector3 motion = parent.basis * (reach * (excess / distance));
            Vector3 desired = current + clavicleParent.basis * motion;
            auto swing = Quaternion(current.normalized(), desired.normalized());
            float angle = Quaternion().angle_to(swing);

            if (angle > MinimumReach)
            {
                float fit = std::min(1.f, MaximumShoulderSwing / angle) * Weight;
                Quaternion rotation = Quaternion().slerp(swing, fit) * collar.rotation;
                SetBonePoseRotation(chain.collar.index, rotation.normalized());
            }

            Transform3D fittedParent = rig.get_bone_global_pose(chain.arm.parent);
            Vector3 remaining = fittedParent.affine_inverse() * target_position - shoulder;
            float residual = std::max(0.f, remaining.length() - length);

            return fittedParent.basis * (remaining.normalized() * (std::min(residual, length * MaximumChestReachFraction) * Weight));
        }

        void Apply(float frame)
        {
            if (Weight <= 0.f)
                return;

            ChainPose joints = ReadChain(chain.arm.index, chain.elbow.index, chain.wrist.index);
            Transform3D parent = joints.parent;
            Transform3D inverse = parent.affine_inverse();
            Vector3 arm = joints.root.origin;
            Vector3 elbow = inverse * joints.middle;
            Vector3 wrist = inverse * joints.end;
            Vector3 reach = inverse * target_position - arm;
            float distance = reach.length();
            Vector3 direction = distance > MinimumReach ? reach / distance : (wrist - arm).normalized();
            float armLength = arm.distance_to(elbow);
            float forearmLength = elbow.distance_to(wrist);
            float bounded = std::clamp(distance, std::max(Math::abs(armLength - forearmLength), MinimumReach), armLength + forearmLength);
            float along = (armLength * armLength - forearmLength * forearmLength + bounded * bounded) / (2.f * bounded);
            float perpendicular = Math::sqrt(std::max(armLength * armLength - along * along, 0.f));
            Vector3 bend = (elbow - arm).normalized().slide(direction);

            if (bend.length_squared() < ReliableBend * ReliableBend)
                bend = FitBendPlane(BendPlane {direction, bend, inverse.basis * (-back_axis), parent.basis.get_rotation_quaternion()}, frame, [&](float at)
                {
                    return BendAt(at);
                }, BendConfidence);

            auto targets = ArmTargets {elbow, arm + direction * along + bend.normalized() * perpendicular, arm + direction * bounded};
            AimArm(chain, parent, targets, Weight);
        }

        Vector3 BendAt(float frame)
        {
            Transform3D parent = BaseBoneAt(chain.arm.parent, frame);
            Transform3D inverse = parent.affine_inverse();
            const auto local = LocalBoneAt(chain.arm.index, frame, parent.basis);
            const auto world = parent * local;
            Vector3 arm = local.origin;
            Vector3 elbow = inverse * BaseBoneAt(chain.elbow.index, frame, chain.arm.index, &world).origin;
            Transform3D root = channels[body.parent].at(frame, body.scale).around(body.root.origin);
            Vector3 reach = inverse * (root * (chain.target_origin + channels[chain.target].at(frame, body.scale).position)) - arm;

            return parent.basis.get_rotation_quaternion() * (elbow - arm).normalized().slide(reach.normalized());
        }
    };

    struct Leg : Player
    {
        const LegBinding& leg;

        static constexpr auto FullToeAimReach = 0.65f;
        static constexpr auto FullToeHeadingProjection = 0.85f;
        static constexpr auto KeyedToeHeadingMiss = 0.65f;
        static constexpr auto ReliableToeHeading = 0.85f;
        static constexpr auto AmbiguousToeHeading = 0.50f;
        static constexpr auto GroundedLiftFraction = 0.025f;
        static constexpr auto AirborneLiftFraction = 0.14f;
        static constexpr auto FullSlideSpeedFraction = 0.09f;
        static constexpr auto MaximumSlidingLiftFraction = 0.055f;
        static constexpr auto SlidingContactWeight = 0.65f;
        static constexpr auto MinimumFitReachSquaredFraction = 0.95f;
        static constexpr auto ContactSampleHalfFrame = 0.5f;
        static constexpr auto ToeConfidence = Vector2(AmbiguousToeHeading, ReliableToeHeading);

        LegSample Sample(float frame, Transform3D root)
        {
            Transform3D footController = aa::compose(aa::compose(root, channels[leg.ik_parent].pose.around(leg.ik_parent_origin)), channels[leg.foot_ik].pose.around(leg.ankle.origin));
            Vector3 target = footController * leg.ankle.origin;
            float lift = target.y - (root * leg.ankle.origin).y;
            float weight = leg.has_foot_target ? leg.foot_switch.weight(frame) : 0.f;

            if (weight <= 0.f)
                return LegSample {footController, target, {}, 0.f, lift};

            ChainPose joints = ReadChain(leg.thigh.index, leg.shin.index, leg.ankle.index);
            Transform3D inverse = joints.parent.affine_inverse();

            return LegSample {footController, target, LegChain {inverse, joints.root, inverse * joints.middle, inverse * joints.end}, weight, lift};
        }

        static float ContactWeight(float lift, float legLength)
        {
            return 1.f - Math::smoothstep(legLength * GroundedLiftFraction, legLength * AirborneLiftFraction, lift);
        }

        LegReach MeasureReach(const LegSample& sample, Transform3D root, float frame)
        {
            if (sample.weight <= 0.f)
                return {};

            const LegChain& chain = sample.chain;
            float legLength = chain.upper_length + chain.lower_length;
            Vector3 reach = chain.parent_inverse * sample.target - chain.thigh.origin;
            float units = (chain.parent_inverse.basis * up_axis).length();
            float clearance = sample.lift * units;
            float contact = sample.weight * ContactWeight(clearance, legLength);

            if (contact > 0.f && reach.length_squared() > legLength * legLength * MinimumFitReachSquaredFraction)
            {
                Vector3 before = FootTargetAt(std::max(0.f, frame - ContactSampleHalfFrame), root);
                Vector3 after = FootTargetAt(frame + ContactSampleHalfFrame, root);
                Vector3 movement = (after - before) * units;
                float highest = clearance + (std::max(before.y, after.y) - sample.target.y) * units;
                float nearFloor = 1.f - Math::smoothstep(legLength * GroundedLiftFraction, legLength * MaximumSlidingLiftFraction, highest);
                float level = 1.f - Math::smoothstep(0.f, legLength * GroundedLiftFraction, Math::abs(movement.y));
                float slide = nearFloor * level * Math::smoothstep(0.f, legLength * FullSlideSpeedFraction, movement.slide(up_axis).length());
                contact *= Math::lerp(1.f, SlidingContactWeight, slide);
            }

            return LegReach {chain.parent_inverse.basis, reach, legLength, contact};
        }

        void Apply(float frame, const LegSample& sample)
        {
            if (sample.weight > 0.f)
            {
                const LegChain& chain = sample.chain;
                Quaternion kneeRotation = rig.poses[leg.shin.index].rotation;
                Solve(chain, sample.target);

                if (sample.weight < 1.f)
                {
                    BlendJoint(leg.thigh, chain.thigh.basis.get_rotation_quaternion(), sample.weight);
                    BlendJoint(leg.shin, kneeRotation, sample.weight);
                }
            }

            float footWeight = leg.has_foot_orientation ? sample.weight : 0.f;
            float toeWeight = leg.toe_ik == 0 ? 0.f : leg.toe_switch.weight(frame);

            if (footWeight > 0.f || toeWeight > 0.f)
                PoseAnkle(sample.foot_controller, AnkleFit {footWeight, toeWeight, sample.weight, ContactWeight(sample.lift, body.scale * ReferenceLegLength)}, frame);

            if (leg.toe.index >= 0)
                leg.toe.apply(rig, channels[leg.toe_deformation].pose);
            Vector3 thighShift = leg.thigh_offset == 0 ? Vector3() : leg.thigh.apply_offset(rig, channels[leg.thigh_offset].pose);

            if (leg.knee_offset != 0)
                (void)leg.shin.apply_offset(rig, channels[leg.knee_offset].pose);

            if (leg.ankle_offset != 0)
                (void)leg.ankle.apply_offset(rig, channels[leg.ankle_offset].pose);

            Quaternion thighRotation = leg.thigh.read_rotation_delta(rig);

            if (thighShift != Vector3())
                thighShift = leg.thigh_parent_rest * thighShift;

            if (leg.upper_hip.index >= 0)
                PoseHipHelper(leg.upper_hip, thighRotation, thighShift);

            if (leg.outer_hip.index >= 0)
                PoseHipHelper(leg.outer_hip, Quaternion().slerp(thighRotation, 0.5f), thighShift * 0.5f);

            if (leg.kneecap.index >= 0)
                leg.kneecap.apply(rig, Pose {Vector3(), Quaternion().slerp(leg.shin.read_rotation_delta(rig), 0.5f)});
        }

        void PoseAnkle(Transform3D footController, AnkleFit fit, float frame)
        {
            JointState state = ReadJoint(leg.ankle.index);
            Transform3D parent = state.parent;
            // DEVIATION: standard foot IK constrains the ankle position only; Poser also preserves keyed foot orientation on the fitted AA2 rig.
            Quaternion rotation = state.rotation;

            if (fit.foot_weight > 0.f)
            {
                Quaternion keyed = leg.ankle.local_rotation(parent.basis, footController.basis.get_rotation_quaternion() * channels[leg.ankle_fk].pose.rotation);
                rotation = fit.foot_weight == 1.f ? keyed : rotation.slerp(keyed, fit.foot_weight);
            }

            if (fit.toe_weight > 0.f && leg.toe.index >= 0)
            {
                Quaternion beforeToe = rotation;
                Vector3 endpoint = leg.ankle_to_toe + leg.ankle_rest_inverse * channels[leg.toe_end].pose.position;
                Vector3 current = rotation * (state.scale * endpoint);
                Transform3D inverse = parent.affine_inverse();
                Vector3 toePosition = leg.toe.origin + channels[leg.toe_ik].pose.position;
                Vector3 target = inverse * (footController * toePosition) - state.position;
                float currentLength = current.length();
                float targetLength = target.length();
                float fullReach = FullToeAimReach * currentLength;

                if (fit.chain_weight > 0.f)
                {
                    Vector3 keyedTarget = inverse.basis * (footController.basis * (toePosition - leg.ankle.origin));
                    // Favor the authored ankle-to-toe vector when ankle reach error dominates it.
                    float miss = (keyedTarget - target).length();
                    float agreement = 1.f - Math::smoothstep(0.f, currentLength * KeyedToeHeadingMiss, miss);
                    target = keyedTarget.lerp(target, Math::lerp(1.f, agreement, fit.grounding) * Math::smoothstep(0.f, fullReach, targetLength));
                    targetLength = target.length();
                }

                if (currentLength > MinimumReach && targetLength > MinimumReach)
                {
                    Vector3 up = (inverse.basis * up_axis).normalized();
                    Vector3 currentHeading = current.slide(up);
                    Vector3 targetHeading = target.slide(up);
                    float currentRun = currentHeading.length();
                    float targetRun = targetHeading.length();
                    float pitchWeight = Math::smoothstep(0.f, fullReach, targetLength);

                    // DEVIATION: solve heading and pitch separately so a 180-degree turn does not roll the fitted foot over.
                    if (currentRun > MinimumReach)
                    {
                        Vector3 currentDirection = currentHeading / currentRun;
                        // Nearly vertical toe targets can set pitch, but their heading is poorly determined.
                        float headingWeight = std::min(1.f, targetRun / (FullToeHeadingProjection * targetLength)) * Math::smoothstep(0.f, fullReach, targetRun);
                        Vector3 fallback = ToeHeadingFallback(currentDirection, inverse.basis, up, fit.chain_weight > 0.f);
                        Vector3 instantaneous = fallback.lerp(targetHeading.normalized(), headingWeight);
                        float yaw = currentDirection.signed_angle_to(instantaneous, up);

                        if (fit.grounding > 0.f && fit.chain_weight > 0.f)
                        {
                            Vector3 stable = targetHeading;
                            float stableWeight = Math::smoothstep(0.f, FullToeHeadingProjection * targetLength, targetRun) * Math::smoothstep(0.f, fullReach, targetRun);

                            if (targetRun < ReliableToeHeading * currentLength)
                            {
                                auto bend = BendPlane {up, targetHeading / currentLength, fallback, parent.basis.get_rotation_quaternion()};
                                stable = FitBendPlane(bend, frame, [&](float at)
                                {
                                    return ToeHeadingAt(at);
                                }, ToeConfidence);
                                float ambiguity = 1.f - Math::smoothstep(AmbiguousToeHeading, ReliableToeHeading, targetRun / currentLength);
                                float lengthWeight = Math::smoothstep(0.f, AmbiguousToeHeading * currentLength, targetLength);
                                stableWeight = Math::lerp(stableWeight, lengthWeight, ambiguity);
                            }

                            float fitted = currentDirection.signed_angle_to(fallback, up) + fallback.signed_angle_to(stable, up) * stableWeight;
                            yaw = Math::lerp_angle(yaw, fitted, fit.grounding * fit.chain_weight);
                        }

                        auto heading = Quaternion(up, yaw);
                        float pitch = Math::atan2(target.dot(up), targetRun) - Math::atan2(current.dot(up), currentRun);
                        Vector3 pitchAxis = currentDirection.cross(up);
                        rotation = heading * Quaternion(pitchAxis, pitchWeight * pitch) * rotation;
                    }
                    else
                    {
                        auto correction = Quaternion(current / currentLength, target / targetLength);
                        rotation = Quaternion().slerp(correction, pitchWeight) * rotation;
                    }
                }

                if (fit.toe_weight < 1.f)
                    rotation = beforeToe.slerp(rotation, fit.toe_weight);
            }

            SetBonePoseRotation(leg.ankle.index, rotation.normalized());
        }

        Vector3 ToeHeadingFallback(Vector3 keyedHeading, Basis parentInverse, Vector3 up, bool footEnabled)
        {
            if (!footEnabled || Math::abs(channels[leg.foot_ik].pose.rotation.w) < 1.f || Math::abs(channels[leg.ik_parent].pose.rotation.w) < 1.f || Math::abs(channels[leg.ankle_fk].pose.rotation.w) < 1.f)
                return keyedHeading;

            // Use the body's turn to resolve an ambiguous toe heading when the foot has no keyed rotation.
            Quaternion turn = channels[body.parent].pose.rotation * channels[body.center].pose.rotation;
            Vector3 bodyHeading = (parentInverse * (turn * back_axis)).slide(up);

            return bodyHeading.length_squared() > MinimumReach * MinimumReach ? bodyHeading.normalized() : keyedHeading;
        }

        void PoseHipHelper(const Joint& helper, Quaternion rotation, Vector3 thighShift)
        {
            // These skin joints are siblings of the thigh and must orbit its pivot.
            Vector3 offset = helper.origin - leg.thigh.origin;
            helper.apply(rig, Pose {thighShift + rotation * offset - offset, rotation});
        }

        Vector3 KneeBend(Vector3 direction, const Basis& thigh, float reach) const
        {
            constexpr auto SwingStart = 0.5f;
            constexpr auto FullSwing = 0.95f;
            constexpr auto FoldedReach = 0.22f;
            constexpr auto FoldTransition = 0.37f;
            Vector3 lateral = (thigh * leg.rest_lateral).normalized();
            Vector3 bend = direction.cross(lateral);
            float alignment = Math::abs(direction.dot(lateral));
            if (alignment <= SwingStart && reach >= FoldTransition)
                return bend.normalized();

            Vector3 forward = (thigh * leg.rest_forward).normalized();

            // DEVIATION: sampling adjacent frames made sideways kicks depend on nearby keys. Swing the thigh axis into the current reach plane.
            if (alignment > SwingStart)
            {
                Vector3 down = lateral.cross(forward).normalized();
                Vector3 swung = direction.cross(Quaternion(down, direction) * lateral);
                float weight = Math::smoothstep(SwingStart, FullSwing, alignment);
                Vector3 blended = bend.lerp(swung, weight);
                float opposition = -bend.dot(swung);
                if (opposition > 0.f && alignment < FullSwing)
                {
                    // Linear interpolation can collapse between opposing directions. Turn around the reach axis as the poles diverge.
                    Vector3 arc = bend.rotated(direction, bend.signed_angle_to(swung, direction) * weight);
                    blended = blended.lerp(arc, Math::smoothstep(0.f, bend.length(), opposition));
                }

                bend = blended;
            }

            // DEVIATION: a folded knee could swing through the waist. Fade out the forward guide when it opposes the bend, so the two directions cannot cancel.
            if (reach < FoldTransition)
            {
                float projection = direction.dot(forward);
                float forwardAlignment = Math::abs(projection);
                if (forwardAlignment < FullSwing)
                {
                    Vector3 guide = (forward - direction * projection).normalized();
                    float agreement = Math::smoothstep(-1.f, 0.f, bend.normalized().dot(guide));
                    float confidence = 1.f - Math::smoothstep(SwingStart, FullSwing, forwardAlignment);
                    float folded = 1.f - Math::smoothstep(FoldedReach, FoldTransition, reach);
                    bend = bend.lerp(guide, folded * confidence * agreement);
                }
            }

            return bend.normalized();
        }

        void Solve(const LegChain& chain, Vector3 target)
        {
            Transform3D parent = rig.get_bone_global_pose(leg.thigh.parent);
            const Transform3D& thigh = chain.thigh;
            Vector3 reach = chain.parent_inverse.basis * (target - parent.origin) - thigh.origin;
            float distance = reach.length();
            Vector3 direction = distance > MinimumReach ? reach / distance : (chain.ankle - thigh.origin).normalized();
            float legLength = chain.upper_length + chain.lower_length;
            float bounded = std::clamp(distance, std::max(Math::abs(chain.upper_length - chain.lower_length), MinimumReach), legLength);
            float upperSquared = chain.upper_length * chain.upper_length;
            float along = (upperSquared - chain.lower_length * chain.lower_length + bounded * bounded) / (2.f * bounded);
            float perpendicular = Math::sqrt(std::max(upperSquared - along * along, 0.f));
            Vector3 desiredKnee = thigh.origin + direction * along;
            if (perpendicular > MinimumReach)
                desiredKnee += KneeBend(direction, thigh.basis, distance / legLength) * perpendicular;

            Aim(leg.thigh.index, parent * chain.knee, parent * desiredKnee);
            Aim(leg.shin.index, rig.get_bone_global_pose(leg.ankle.index).origin, parent * (thigh.origin + direction * bounded));
        }

        Vector3 FootTargetAt(float frame, Transform3D root)
        {
            return root * channels[leg.ik_parent].at(frame, body.scale).around(leg.ik_parent_origin) * (leg.ankle.origin + channels[leg.foot_ik].at(frame, body.scale).position);
        }

        Vector3 ToeHeadingAt(float frame)
        {
            Vector3 offset = leg.toe.origin - leg.ankle.origin;
            Vector3 direction = offset + channels[leg.toe_ik].at(frame, body.scale).position;
            Quaternion rotation = channels[body.parent].at(frame, body.scale).rotation * channels[leg.ik_parent].at(frame, body.scale).rotation * channels[leg.foot_ik].at(frame, body.scale).rotation;

            return (rotation * direction).slide(up_axis) / offset.length();
        }
    };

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

    enum Shape
    {
        OpenA,
        SpreadI,
        RoundedU,
        OpenE,
        RoundedO,
        StrongA,
        StrongI,
        StrongU,
        StrongE,
        StrongO,
        OpenSmile,
        Grin,
        MouthWide,
        Pursed,
        Angular,
        Cat,
        OpenCat,
        TongueMouth,
        RaisedLeftCorner,
        RaisedRightCorner,
        LoweredLeftCorner,
        LoweredRightCorner,
        BlinkLeft,
        BlinkRight,
        SmileLeft,
        SmileRight,
        WinkLeft,
        WinkRight,
        HalfClosedLeft,
        HalfClosedRight,
        TenseLeft,
        TenseRight,
        SquintLeft,
        SquintRight,
        WideLeft,
        WideRight,
        RaisedLeftBrow,
        RaisedRightBrow,
        LoweredLeftBrow,
        LoweredRightBrow,
        SeriousLeftBrow,
        SeriousRightBrow,
        WorriedLeftBrow,
        WorriedRightBrow,
        SmilingLeftBrow,
        SmilingRightBrow,
        AngryLeftBrow,
        AngryRightBrow,
        AuthoredLeftMouth,
        AuthoredRightMouth,
        AuthoredLeftEye,
        AuthoredRightEye,
        AuthoredLeftBrow,
        AuthoredRightBrow,
        ClosedMouth,
        TongueOut,
        Surprise,
        SmallPupils,
        Blush,
        BlushLines,
        Tears,
        HideHighlights,
        Count
    };

    enum class Side : int
    {
        Both,
        Left,
        Right
    };

    struct NativeMorph
    {
        Timeline<float> track;
        Shape pose;
        Side side;
    };

    struct EyeJoint
    {
        int bone;
        bool left;
        Transform3D rest;
        Basis parent_axes, parent_inverse, translation_axes;
    };

    struct IrisJoint
    {
        int bone;
        Transform3D rest;
    };

    struct Face
    {
        uint64_t rig;
        float* weights;
        NativeMorph* lips;
        NativeMorph* expressions;
        const EyeJoint* eyes;
        const IrisJoint* irises;
        int lip_count, expression_count, eye_count, iris_count;
        Timeline<BoneKey> both, left, right, tongue_bone;
        aa::EyeRotations gaze;
        float lip_frame, expression_frame;
        float scale, iris_scale, base_mouth, base_tongue, base_eye;
        float vowel_weight, tongue_drop, openness, tongue, eye_openness;
        Transform3D tongue_motion;
        bool authored_tongue, reset, keyed_mouth, apply_tongue, preview_default;

        void accumulate(NativeMorph* tracks, int count, float frame)
        {
            for (auto i = 0; i < count; ++i)
            {
                NativeMorph& track = tracks[i];
                float weight = std::clamp(morph(track.track, track.track.locate_cached(frame)), 0.f, 1.f);
                int slot = track.pose;

                if (track.side != Side::Right)
                    weights[slot] = std::max(weights[slot], weight);

                if (track.side != Side::Left && slot >= RaisedLeftCorner && slot <= AngryLeftBrow)
                    weights[slot + 1] = std::max(weights[slot + 1], weight);
            }
        }

        void scale_weights(int start, int end, float factor)
        {
            for (; end - start >= static_cast<int>(simd::width); start += simd::width)
            {
                #if defined(__aarch64__) || defined(_M_ARM64)
                vst1q_f32(weights + start, vmulq_n_f32(vld1q_f32(weights + start), factor));
                #else
                _mm256_storeu_ps(weights + start, _mm256_mul_ps(_mm256_loadu_ps(weights + start), _mm256_set1_ps(factor)));
                #endif
            }

            for (; start < end; ++start)
                weights[start] *= factor;
        }

        float normalize(int start, int end, float strength, int stride = 1)
        {
            float sum = 0;
            for (int slot = start; slot < end; slot += stride)
                sum += weights[slot];

            float factor = strength / std::max(1.f, sum);
            if (factor != 1 && stride == 1)
                scale_weights(start, end, factor);
            else if (factor != 1)
                for (int slot = start; slot < end; slot += stride)
                    weights[slot] *= factor;

            return sum * factor;
        }

        float eyelid(int side)
        {
            float blink = weights[BlinkLeft + side];
            float expression = normalize(SmileLeft + side, RaisedLeftBrow, 1 - blink, 2);
            weights[AuthoredLeftEye + side] = blink + expression > 0 ? 0 : 1;
            weights[AuthoredLeftBrow + side] = normalize(RaisedLeftBrow + side, AuthoredLeftMouth, 1, 2) > 0 ? 0 : 1;

            return blink + weights[SmileLeft + side] + weights[WinkLeft + side];
        }

        void mouth(float frame)
        {
            constexpr auto maximum = 9.f;
            constexpr auto vowel_boost = .5f;
            constexpr auto spread_width = .35f;
            constexpr auto smile_drop = .65f;
            constexpr float drop[] = {1.33f, .38f, .18f, .65f, 1, 1.33f, .38f, .28f, .65f, 1};
            float closed = weights[ClosedMouth];
            float limit = 1 - closed;
            float strength = normalize(OpenA, OpenSmile, limit);

            if (strength > 0 && strength < limit)
            {
                // DEVIATION: MMD uses the sampled weights directly; give partial vowel shapes more travel on the AA2 face.
                float factor = 1 + vowel_boost * (limit - strength);
                scale_weights(OpenA, OpenSmile, factor);

                strength *= factor;
            }

            float tongue_out = weights[TongueOut];
            weights[TongueMouth] = tongue_out * (1 - strength);
            float expression = normalize(OpenSmile, RaisedLeftCorner, 1);
            float spread = weights[SpreadI] + weights[StrongI];
            float width = std::min(spread * spread_width, std::min(limit - strength, 1 - expression));
            weights[MouthWide] = std::max(weights[MouthWide], width);

            float left_corners = normalize(RaisedLeftCorner, BlinkLeft, 1, 2);
            float right_corners = normalize(RaisedRightCorner, BlinkLeft, 1, 2);
            keyed_mouth = closed > 0 || strength > 0 || expression > 0 || left_corners > 0 || right_corners > 0;
            weights[AuthoredLeftMouth] = keyed_mouth ? 0 : 1;
            weights[AuthoredRightMouth] = weights[AuthoredLeftMouth];
            vowel_weight = authored_tongue ? 0 : std::max(strength, weights[OpenSmile] * limit);

            if (vowel_weight > 0)
            {
                for (int i = OpenA; i < OpenSmile; ++i)
                    tongue_drop += weights[i] * drop[i];

                tongue_drop = std::min(1.f, std::max(tongue_drop, weights[OpenSmile] * limit * smile_drop));
            }

            float authored = keyed_mouth ? 0 : base_mouth;
            float opening = authored_tongue ? Math::lerp(authored, maximum, strength) : authored;
            openness = Math::lerp(opening, std::max(opening, maximum * .5f), tongue_out);
            tongue = keyed_mouth ? tongue_out : base_tongue / maximum;

            if (tongue_bone.count)
            {
                Pose motion = sample(tongue_bone, frame).scene(scale);
                tongue_motion = Transform3D(Basis(motion.rotation), motion.position);
            }
        }

        void eyes_pose(AACharacterRig& skeleton, float frame)
        {
            constexpr auto contraction = .2f;
            float size = (1 - weights[Surprise] * contraction) * (1 - weights[SmallPupils] * contraction);
            if (size != iris_scale || (reset && size != 1))
            {
                iris_scale = size;
                Basis resize = Basis::from_scale(Vector3(size, 1, size));
                for (auto i = 0; i < iris_count; ++i)
                {
                    Transform3D pose = irises[i].rest;
                    pose.basis *= resize;
                    skeleton.set_bone_pose(irises[i].bone, pose);
                }
            }

            Pose combined = sample(both, frame);
            auto eye_pose = [&](const Timeline<BoneKey>& track)
            {
                Pose individual = sample(track, frame);

                return Pose {combined.position + individual.position, combined.rotation * individual.rotation}.scene(scale);
            };

            Pose left_eye = eye_pose(left);
            Pose right_eye = eye_pose(right);
            for (auto i = 0; i < eye_count; ++i)
            {
                const EyeJoint& eye = eyes[i];
                Transform3D pose = eye.rest;
                if (!both.count && !(eye.left ? left.count : right.count))
                {
                    pose.basis = (eye.left ? gaze.left : gaze.right) * pose.basis;
                }
                else
                {
                    const Pose& motion = eye.left ? left_eye : right_eye;
                    pose.origin += eye.translation_axes * motion.position;
                    pose.basis = eye.parent_inverse * Basis(motion.rotation) * eye.parent_axes * pose.basis;
                }

                skeleton.set_bone_pose(eye.bone, pose);
            }
        }
    };

    static_assert(sizeof(EyeJoint) == 164 && sizeof(Face) == 304);

    struct EyeBinding
    {
        uint64_t rig;
        EyeJoint* eyes;
        IrisJoint* irises;
        int eye_count, iris_count;
    };

    void bind_eyes(const EyeBinding& binding, const aa::EyeAngles& angles, aa::EyeRotations& gaze)
    {
        gaze = aa::EyeRotations::from_degrees(angles);
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(binding.rig));
        if (!rig)
            return;

        for (auto i = 0; i < binding.iris_count; ++i)
            binding.irises[i].rest = rig->rest(binding.irises[i].bone);

        for (auto i = 0; i < binding.eye_count; ++i)
        {
            auto& eye = binding.eyes[i];
            const int parent = rig->get_bone_parent(eye.bone);
            const auto basis = parent < 0 ? Basis() : rig->get_bone_global_rest(parent).basis;
            eye.rest = rig->rest(eye.bone);
            eye.parent_axes = basis.orthonormalized();
            eye.parent_inverse = eye.parent_axes.transposed();
            eye.translation_axes = basis.inverse();
        }
    }

    void read_gaze(uint64_t id, const EyeJoint* eyes, int count, aa::EyeAngles& angles)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
        ERR_FAIL_NULL(rig);
        Vector2 left, right;
        auto left_count = 0;
        for (auto i = 0; i < count; ++i)
        {
            const auto& eye = eyes[i];
            const auto rotation = (rig->get_bone_pose(eye.bone).basis * eye.rest.basis.inverse()).get_euler();
            (eye.left ? left : right) += Vector2(rotation.y, -rotation.x);
            left_count += eye.left;
        }

        if (left_count)
            angles.left = left * (Math::rad_to_deg(1.f) / left_count);
        if (count != left_count)
            angles.right = right * (Math::rad_to_deg(1.f) / (count - left_count));
    }

    struct FacePlayback
    {
        float iris_scale, openness, tongue, vowel_weight, tongue_drop;
        Transform3D motion;
        bool has_motion, keyed, applied;
    };

    static_assert(sizeof(FacePlayback) == 72);

    int release_face(uint64_t handle, const IrisJoint* irises, int count, FacePlayback& state)
    {
        if (state.iris_scale != 1)
        {
            if (auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(handle)))
                for (auto i = 0; i < count; ++i)
                    rig->set_bone_pose(irises[i].bone, irises[i].rest);

            state.iris_scale = 1;
        }

        bool restore = state.applied;
        state.applied = false;

        return restore;
    }

    void play_face(Face& face, float frame, FacePlayback& state)
    {
        if (face.preview_default || !(face.lip_frame >= 0))
            face.lip_count = 0;

        if (face.preview_default || !(face.expression_frame >= 0))
        {
            face.expression_count = 0;
            face.authored_tongue = false;
        }

        if (face.preview_default || !(frame >= 0))
        {
            face.both = {};
            face.left = {};
            face.right = {};
            face.tongue_bone = {};
        }
        else if (face.tongue_bone.count)
        {
            face.authored_tongue = true;
        }

        std::fill_n(face.weights, Count, 0.f);
        face.accumulate(face.lips, face.lip_count, face.lip_frame);
        face.accumulate(face.expressions, face.expression_count, face.expression_frame);
        float surprise = face.weights[Surprise];

        if (surprise > 0)
            for (Shape slot : {RaisedLeftBrow, RaisedRightBrow, WideLeft, WideRight})
                face.weights[slot] = std::max(face.weights[slot], surprise);

        face.mouth(frame);
        bool motion = face.tongue_bone.count != 0;
        bool active = face.authored_tongue || face.keyed_mouth || state.applied;
        face.apply_tongue = active && (!state.applied || state.keyed != face.keyed_mouth || state.openness != face.openness || state.tongue != face.tongue || state.vowel_weight != face.vowel_weight || state.tongue_drop != face.tongue_drop || state.has_motion != motion || (motion && state.motion != face.tongue_motion));
        if (face.apply_tongue)
        {
            state.applied = true;
            state.keyed = face.keyed_mouth;
            state.openness = face.openness;
            state.tongue = face.tongue;
            state.vowel_weight = face.vowel_weight;
            state.tongue_drop = face.tongue_drop;
            state.has_motion = motion;
            if (motion)
                state.motion = face.tongue_motion;
        }

        face.iris_scale = state.iris_scale;
        face.eye_openness = face.base_eye * (1 - std::min(face.eyelid(0), face.eyelid(1)));

        if (auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(face.rig)))
            face.eyes_pose(*rig, frame);

        state.iris_scale = face.iris_scale;
    }

    static_assert(sizeof(Joint) == 116);

    bool bind_joint(AACharacterRig* rig, Joint& joint)
    {
        const int index = joint.index;
        if (index < 0)
            return true;

        if (index >= rig->get_bone_count())
            return false;

        joint.parent = rig->get_bone_parent(index);
        const auto parent = joint.parent < 0 ? Basis() : rig->get_bone_global_rest(joint.parent).basis;
        const auto& rest = rig->get_bone_global_rest(index);
        joint.origin = rest.origin;
        const auto& local = rig->rest(index);
        joint.rest_position = local.origin;
        joint.parent_inverse = parent.inverse();
        const auto rotation = parent.get_rotation_quaternion();
        joint.parent_inverse_rotation = rotation.inverse();
        joint.rest_rotation = rotation * local.basis.get_rotation_quaternion();
        joint.rest_inverse_rotation = joint.rest_rotation.inverse();

        return true;
    }

    int bind_joints(uint64_t id, Joint* joints, int count)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
        if (!rig)
            return 0;

        for (auto i = 0; i < count; ++i)
        {
            if (!bind_joint(rig, joints[i]))
                return 0;
        }

        return 1;
    }

    int bind_leg(uint64_t id, LegBinding& leg)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
        if (!rig)
            return 0;

        for (auto* joint : {&leg.thigh, &leg.shin, &leg.ankle, &leg.toe, &leg.kneecap, &leg.upper_hip, &leg.outer_hip})
        {
            if (!bind_joint(rig, *joint))
                return 0;
        }

        if (leg.thigh.parent < 0)
            return 0;

        leg.thigh_parent_rest = rig->get_bone_global_rest(leg.thigh.parent).basis;
        const auto inverse = rig->get_bone_global_rest(leg.thigh.index).basis.inverse();
        leg.rest_forward = inverse.get_column(2);
        leg.rest_lateral = inverse.get_column(0);
        if (leg.toe.index >= 0)
        {
            leg.ankle_rest_inverse = rig->get_bone_global_rest(leg.ankle.index).basis.inverse();
            leg.ankle_to_toe = leg.ankle_rest_inverse.xform(leg.toe.origin - leg.ankle.origin);
        }

        return 1;
    }

    float translation_scale(const Vector3& thigh, const Vector3& shin, const Vector3& foot)
    {
        constexpr auto reference_length = 9.42f;
        return (thigh.distance_to(shin) + shin.distance_to(foot)) / reference_length;
    }

    float rig_scale(uint64_t id, int thigh, int shin, int foot)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
        if (!rig || static_cast<unsigned>(thigh) >= static_cast<unsigned>(rig->get_bone_count()) || static_cast<unsigned>(shin) >= static_cast<unsigned>(rig->get_bone_count()) || static_cast<unsigned>(foot) >= static_cast<unsigned>(rig->get_bone_count()))
            return -1;

        return translation_scale(rig->get_bone_global_rest(thigh).origin, rig->get_bone_global_rest(shin).origin, rig->get_bone_global_rest(foot).origin);
    }

    void calibrate_body(Body& body, const Vector3& lower, Binding* bindings, int count)
    {
        const auto& leg = body.left_leg;
        body.scale = translation_scale(leg.thigh.origin, leg.shin.origin, leg.ankle.origin);
        body.center_pivot = body.root.origin + Vector3(0, 8.f * body.scale, 0);
        body.groove_pivot = body.center_pivot + Vector3(0, .2f * body.scale, 0);
        body.waist_pivot = Vector3(body.hip.origin.x, lower.y + (leg.thigh.origin.y - lower.y) * .6f, lower.z - (lower.y - body.root.origin.y) * .02f);
        body.arm_length = 0;
        for (const auto* arm : {&body.left_arm, &body.right_arm})
            body.arm_length += arm->arm.origin.distance_to(arm->elbow.origin) + arm->elbow.origin.distance_to(arm->wrist.origin);

        body.arm_length *= .5f;
        for (auto* side : {&body.left_leg, &body.right_leg})
            side->ik_parent_origin = Vector3(side->ankle.origin.x, body.root.origin.y, side->ankle.origin.z);

        for (auto i = 0; i < count; ++i)
        {
            auto& binding = bindings[i];
            binding.parent_inverse = binding.parent_inverse.inverse();
            if (binding.upstream)
                binding.offset = binding.joint.origin - binding.offset;
        }
    }

    struct FingerJoints
    {
        Joint first, second, third;
        Quaternion correction;
    };

    struct ArmJoints
    {
        Joint arm, forearm, elbow_skin, hand, collar, shoulder_skin, upper_arm_skin, forearm_skin, wrist_skin;
        FingerJoints thumb, index, middle, ring, little;
    };

    struct ArmFit
    {
        Quaternion upper, forearm, hand, skin;
        Vector3 target, spread;
    };

    static_assert(sizeof(ArmJoints) == 2864);
    static_assert(sizeof(ArmFit) == 88);

    Quaternion arm_rotation(const Vector3& direction, int side, float slope)
    {
        const float angle = Math::deg_to_rad(slope);
        return Quaternion(direction, Vector3(side * std::cos(angle), -std::sin(angle), 0));
    }

    int calibrate_arm(uint64_t id, ArmJoints& joints, int side, ArmFit& fit)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
        if (!rig)
            return 0;

        for (auto* joint : {&joints.arm, &joints.forearm, &joints.elbow_skin, &joints.hand, &joints.collar, &joints.shoulder_skin, &joints.upper_arm_skin, &joints.forearm_skin, &joints.wrist_skin})
        {
            if (!bind_joint(rig, *joint))
                return 0;
        }

        for (auto* finger : {&joints.thumb, &joints.index, &joints.middle, &joints.ring, &joints.little})
        {
            if (!bind_joint(rig, finger->first) || !bind_joint(rig, finger->second) || !bind_joint(rig, finger->third))
                return 0;
        }

        const auto& arm = joints.arm.origin;
        const auto& elbow = joints.forearm.origin;
        const auto& wrist = joints.hand.origin;
        const auto direction = (elbow - arm).normalized();
        fit.upper = arm_rotation(direction, side, 30);
        fit.forearm = arm_rotation((wrist - elbow).normalized(), side, 40);
        fit.skin = fit.upper.slerp(fit.forearm, .5f);
        fit.target = arm + arm_rotation(direction, side, 37).xform(wrist - arm);
        constexpr float slope = Math::deg_to_rad(41.f);
        constexpr float yaw = Math::deg_to_rad(2.f);
        const Vector3 along(side * std::cos(slope) * std::cos(yaw), -std::sin(slope) * std::cos(yaw), std::sin(yaw));
        const auto across = Vector3(0, 0, 1).slide(along).normalized().rotated(along, -side * Math::deg_to_rad(12.5f));
        const Basis palm(along, across, along.cross(across));
        fit.spread = palm.get_column(2) * static_cast<float>(side);
        const auto finger_direction = along.rotated(across, side * Math::deg_to_rad(5.f));
        fit.hand = fit.forearm;
        if (joints.index.first.index >= 0 && joints.middle.first.index >= 0 && joints.little.first.index >= 0)
        {
            const auto forward = (joints.middle.first.origin - wrist).normalized();
            const auto lateral = (joints.index.first.origin - joints.little.first.origin).slide(forward).normalized();
            const Basis native(forward, lateral, forward.cross(lateral));
            fit.hand = (palm * native.transposed()).get_rotation_quaternion();
        }

        for (auto* finger : {&joints.index, &joints.middle, &joints.ring, &joints.little})
        {
            if (finger->first.index < 0 || finger->second.index < 0 || finger->third.index < 0)
                continue;

            const auto axis = (finger->third.origin - finger->first.origin).normalized();
            finger->correction = Quaternion(fit.hand.xform(axis), finger_direction) * fit.hand;
        }

        return 1;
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
