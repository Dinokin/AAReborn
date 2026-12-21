#include "../jobs.h"
#include "../runtime_random.h"
#include "lanes.h"
#include "core/config/engine.h"
#include "slots.h"
#include "math.h"
#include <algorithm>
#include <cfloat>
#include <queue>
#include <type_traits>
#include <unordered_set>
#include "../rig.h"
#include "../transform_simd.h"
#include "scene/resources/mesh.h"
#include "scene/3d/mesh_instance_3d.h"
#include "scene/3d/physics/ray_cast_3d.h"
#include "scene/resources/3d/skin.h"
#include "servers/rendering/rendering_server.h"
#include "servers/rendering/rendering_device.h"
#include "surface.inl"
#include <Jolt/Physics/Collision/Shape/SphereShape.h>
#include "deformation.h"
#include "garment_gpu.h"
#include <Jolt/Core/JobSystemSingleThreaded.h>
#include <Jolt/Physics/Constraints/ConstraintPart/AngleConstraintPart.h>
#include <Jolt/Physics/Constraints/ConstraintPart/SpringPart.h>
#include <Jolt/Physics/Constraints/PointConstraint.h>
#include <Jolt/Physics/Constraints/SixDOFConstraint.h>
#include <Jolt/Physics/Collision/Shape/BoxShape.h>
#include <Jolt/Physics/Collision/Shape/CapsuleShape.h>
#include <Jolt/Physics/Collision/ContactListener.h>

namespace aa
{
    using point3 = motion_math::vector;
    using joint_matrix = motion_math::joint;

    struct surface_contact
    {
        point3 start;
        point3 end;
        float first_radius;
        float last_radius;
    };

    struct collider_fit
    {
        int bone;
        surface_contact shape;
    };

    struct collider_input
    {
        uint64_t skeleton;
        joint_matrix frame;
        int count;
    };

    namespace
    {
        point3 point(const Vector3& vector) { return {vector.x, vector.y, vector.z}; }

        joint_matrix transform(const Transform3D& source) { return {{point(source.basis[0]), point(source.basis[1]), point(source.basis[2])}, point(source.origin)}; }
    }

    int update_contacts(const collider_input& input, const collider_fit* fit, surface_contact* output)
    {
        auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.skeleton));
        if (!rig)
            return 0;

        joint_matrix segment {};
        int last = -1;
        for (auto index = 0; index < input.count; ++index)
        {
            auto& binding = fit[index];
            if (index == 0 || binding.bone != last)
            {
                if (binding.bone < 0 || binding.bone >= rig->get_bone_count())
                    return 0;

                last = binding.bone;
                auto local = transform(rig->get_bone_global_pose(last));
                segment = {input.frame.basis * local.basis, input.frame.basis * local.origin + input.frame.origin};
            }

            auto& shape = binding.shape;
            output[index] = {segment.basis * shape.start + segment.origin, segment.basis * shape.end + segment.origin, shape.first_radius, shape.last_radius};
        }

        return 1;
    }

    namespace
    {
        struct simulation_sheet : worker_job
        {
            garment_simulation simulation;
            std::vector<Float3> positions;
            std::unique_ptr<garment_gpu> gpu;
            std::vector<dynamic_draw> streams;
            surface_pose input;
            double elapsed = 0;
            bool pending = false;

            simulation_sheet(const surface_pattern& pattern, const surface_pose& initial) : worker_job {execute}, simulation(pattern, initial), positions(pattern.count), input(initial) {}

            static void execute(worker_job* job)
            {
                auto& sheet = *static_cast<simulation_sheet*>(job);
                sheet.simulation.advance(sheet.input, sheet.elapsed, sheet.positions.data());
                for (auto i = 0; i < static_cast<int>(sheet.streams.size()); ++i)
                    aa_cloth_deform(&sheet.simulation, i, sheet.positions.data(), sheet.streams[i].output());
            }
        };

        #include "binding.h"
        #include "liquid.inl"
        #include "garment_fit.h"
        #include "hair.inl"
        #include "secondary.inl"

        struct character_state
        {
            uint64_t body_rig = 0;
            uint64_t wind_tick = 0;
            Vector3 wind;
            bool queued = false;
            simulation_modes modes;
            tty::state body;
            garment_state garment;
            std::unique_ptr<hair::chains> hair_chains;
            std::unique_ptr<liquid::world> liquid_world;
            slots<simulation_sheet> sheets;
        };

        struct simulation_scene
        {
            slots<character_state> actors;
            std::vector<handle> pending;
        };

        std::unique_ptr<simulation_scene> scene;

        handle create_actor(uint64_t rig = 0)
        {
            if (!scene)
                scene = std::make_unique<simulation_scene>();

            auto actor = scene->actors.create();
            scene->actors.find(actor)->body_rig = rig;
            return actor;
        }

        simulation_sheet* lookup(handle actor, handle id)
        {
            character_state* character = scene->actors.find(actor);
            return character ? character->sheets.find(id) : nullptr;
        }

        handle create_sheet(handle actor, const surface_pattern& pattern, const surface_pose& initial)
        {
            character_state* character = scene->actors.find(actor);
            if (!character || pattern.count <= 0 || pattern.index_count <= 0)
                return 0;

            return character->sheets.create(pattern, initial);
        }

        struct step_interval
        {
            double duration;
            uint32_t reset;
        };

        void finish_sheet(simulation_sheet& sheet)
        {
            if (sheet.pending)
                jobs->finish(sheet);
        }

        int submit(handle actor, handle id, const surface_pose& pose, const step_interval& interval)
        {
            simulation_sheet* sheet = lookup(actor, id);
            if (!sheet)
                return 0;

            finish_sheet(*sheet);
            sheet->input = pose;
            sheet->elapsed = interval.duration;
            if (interval.reset)
            {
                sheet->simulation.previous = pose;
                sheet->simulation.initial = true;
            }

            sheet->pending = true;
            sheet->particles = sheet->simulation.render_count;
            jobs->submit(*sheet);

            return 1;
        }

        const Float3* complete(handle actor, handle id)
        {
            simulation_sheet* sheet = lookup(actor, id);
            if (!sheet)
                return nullptr;

            finish_sheet(*sheet);
            sheet->pending = false;
            return sheet->positions.data();
        }

        void destroy_sheet(handle actor, handle id)
        {
            character_state* character = scene->actors.find(actor);
            if (character)
            {
                complete(actor, id);
                character->sheets.erase(id);
            }
        }

        struct temporary_pose
        {
            AACharacterRig& rig;

            explicit temporary_pose(AACharacterRig& target) : rig(target) { rig.begin(); }

            ~temporary_pose() { rig.restore(); }
        };

        #include "deformation.inl"
        #include "garment.inl"
        #include "body.inl"

        void destroy_actor(handle actor)
        {
            if (!scene)
                return;

            auto* character = scene->actors.find(actor);
            if (!character)
                return;

            // Only surface jobs may outlive the call that submitted them.
            character->sheets.for_each(finish_sheet);
            scene->actors.erase(actor);
        }

        int bind_simulation(handle actor, const binding_input& input)
        {
            auto character = scene ? scene->actors.find(actor) : nullptr;
            if (!character || !input.payload || input.size <= 0)
                return -1;

            switch (input.part)
            {
                case simulation_part::body:
                    return tty::bind(*character, input) ? 0 : -1;
                case simulation_part::garment:
                    return garment_bind(actor, *character, input) ? 0 : -1;
                case simulation_part::hair:
                    return hair::bind(character->hair_chains, input) ? 0 : -1;
                case simulation_part::liquid:
                    return liquid::bind(character->liquid_world, input) ? 0 : -1;
                default:
                    return -1;
            }
        }

        int set_simulation(handle actor, const simulation_change& change)
        {
            auto character = scene ? scene->actors.find(actor) : nullptr;
            if (!character || change.action < change_action::run || change.action > change_action::invalidate || change.part < simulation_part::body || change.part > simulation_part::hair)
                return -1;

            switch (change.part)
            {
                case simulation_part::body:
                    if (change.action != change_action::run)
                        character->body.reset();
                    break;
                case simulation_part::hair:
                    if (!hair::change(character->hair_chains, change.action))
                        return -1;
                    break;
                case simulation_part::garment:
                    if (!garment_change(actor, *character, change))
                        return -1;
                    break;
                default:
                    return -1;
            }

            character->modes.apply(change);
            return 0;
        }

        int capture_garment(handle actor, const pose_output& output)
        {
            auto character = scene ? scene->actors.find(actor) : nullptr;
            return character ? garment_capture(actor, *character, output) : -1;
        }

        bool publish_simulation(character_state& character, const simulation_frame& frame, AACharacterRig& rig)
        {
            auto& modes = character.modes;
            if (frame.rig == character.body_rig)
            {
                if (!garment_step(frame.actor, character, frame, rig))
                    return false;
            }
            else
                if (modes.running[static_cast<int>(simulation_part::hair)] && character.hair_chains && !character.hair_chains->apply(frame, rig)) { return false; }

            rig.publish();
            return true;
        }

        struct FrameInput
        {
            handle actor;
            uint64_t rig, body;
            double seconds;
            uint64_t ray, node;
            int hip;
            float length;
        };

        static_assert(sizeof(FrameInput) == 56);

        void set_wind(handle id, const Vector3& direction, float strength)
        {
            if (auto* actor = scene ? scene->actors.find(id) : nullptr)
            {
                actor->wind = direction * strength;
                actor->wind_tick = Engine::get_singleton()->get_physics_frames();
            }
        }

        void stage_contact(const FrameInput& input, AACharacterRig& rig, simulation_frame& frame)
        {
            auto* ray = ObjectDB::get_instance<RayCast3D>(ObjectID(input.ray));
            auto* node = ObjectDB::get_instance<Node3D>(ObjectID(input.node));
            if (!ray || !node)
                return;

            const auto world = node->get_global_transform();
            ray->set_global_position(world.xform(rig.get_bone_global_pose(input.hip).origin));
            ray->set_target_position(Vector3(0, -world.basis.get_column(1).length() * input.length, 0));
            ray->force_raycast_update();
            if (ray->is_colliding())
            {
                frame.stage_point = world.affine_inverse().xform(ray->get_collision_point());
                frame.stage_normal = ray->get_collision_normal();
            }
        }

        bool simulate(character_state& character, const simulation_frame& frame, AACharacterRig* rig)
        {
            temporary_pose scope(*rig);
            if (frame.rig == character.body_rig && character.modes.running[static_cast<int>(simulation_part::body)])
                tty::apply(character.body, *rig, frame.world, 0);

            return publish_simulation(character, frame, *rig);
        }

        int run_frame(const FrameInput& input)
        {
            auto* actor = scene ? scene->actors.find(input.actor) : nullptr;
            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
            auto* node = ObjectDB::get_instance<Node3D>(ObjectID(input.body));
            if (!actor || !rig || !node || !std::isfinite(input.seconds))
                return -1;

            auto* engine = Engine::get_singleton();
            simulation_frame frame{ input.actor, input.rig, node->get_global_transform(), input.seconds, engine->get_process_frames(), {}, {}, {} };
            if (actor->wind_tick == engine->get_physics_frames())
                frame.wind = actor->wind;

            if (input.ray)
                stage_contact(input, *rig, frame);

            bool body = frame.rig == actor->body_rig;
            if (body && actor->garment.submitted && !garment_flush(frame.actor, *actor))
                return -1;

            if (!simulate(*actor, frame, rig))
            {
                actor->sheets.for_each(finish_sheet);
                return -1;
            }

            if (body && actor->garment.submitted)
            {
                if (!RenderingDevice::get_singleton())
                    return garment_flush(frame.actor, *actor) ? 0 : -1;

                if (!actor->queued)
                {
                    scene->pending.push_back(frame.actor);
                    actor->queued = true;
                }
            }

            return 0;
        }

        // AA2Play shape, control, tip and helper tables (54E790, 54DC60, 54F830, 54AFD0).
        constexpr float ShapeCurves[][18] = {
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, -0.10471976f, 0.0f, 0.07f, 0.0f, -0.03f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, -0.10471976f, -0.13962634f, 0.07f, 0.08f, -0.03f, -0.04f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, -0.08726647f, 0.0f, 0.06f, 0.0f, -0.05f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, -0.08726647f, -0.12217305f, 0.06f, 0.1f, -0.05f, -0.1f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, -0.12217305f, 0.0f, 0.13f, 0.0f, -0.05f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, -0.12217305f, -0.17453294f, 0.13f, 0.14f, -0.05f, -0.03f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.2f, 1.0f, 0.9f, 1.0f, 0.9f, 1.1f, 1.15f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.15f, 0.9f, 0.9f, 0.9f, 0.9f, 1.15f, 1.05f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.15f, 1.0f, 0.95f, 1.0f, 0.95f, 1.1f, 1.15f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.15f, 1.15f, 0.95f, 0.95f, 0.95f, 0.95f, 1.15f, 1.1f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.25f, 1.0f, 0.95f, 1.0f, 0.95f, 1.1f, 1.1f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.0f, 1.0f, 1.0f, 1.25f, 1.1f, 0.95f, 0.95f, 0.95f, 0.95f, 1.1f, 1.15f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.05f, 1.05f, 1.0f, 1.0f, 1.4f, 1.4f, 0.7f, 0.7f, 0.7f, 0.7f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.05f, 1.1f, 1.0f, 1.05f, 1.4f, 1.3f, 0.7f, 0.7f, 0.7f, 0.7f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.1f, 1.1f, 1.1f, 1.05f, 1.4f, 1.5f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.1f, 1.1f, 1.05f, 1.1f, 1.5f, 1.45f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.0f, 1.05f, 1.0f, 1.05f, 1.4f, 1.5f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f },
            { 1.05f, 1.05f, 1.05f, 1.05f, 1.5f, 1.45f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }
        };

        constexpr float ControlCurves[][28] = {
            { 0.10471976f, 0.296706f, 0.10471976f, 0.17453294f, 0.0f, 0.0f, -0.10471976f, -0.296706f, -0.10471976f, -0.17453294f, 0.0f, -0.17453294f, -0.15707964f, -0.17453294f, -0.06f, -0.08f, 0.15707964f, 0.43633232f, 0.12f, 0.16f, -0.09f, -0.3f, 0.15f, 0.3f, -0.03f, -0.1f, 0.03f, 0.1f },
            { 0.296706f, 0.31415927f, 0.17453294f, 0.22689281f, 0.0f, 0.0f, -0.296706f, -0.31415927f, -0.17453294f, -0.22689281f, -0.17453294f, -0.22689281f, -0.17453294f, -0.2617994f, -0.08f, -0.18f, 0.43633232f, 0.43633232f, 0.16f, 0.12f, -0.3f, -0.3f, 0.3f, 0.3f, -0.1f, -0.15f, 0.1f, 0.15f },
            { 0.15707964f, 0.34906587f, 0.10471976f, 0.2617994f, 0.0f, 0.0f, -0.15707964f, -0.27925268f, -0.10471976f, -0.20943952f, 0.0f, -0.20943952f, -0.20943952f, -0.17453294f, -0.08f, -0.12f, 0.20943952f, 0.43633232f, 0.16f, 0.24f, -0.12f, -0.35f, 0.2f, 0.35f, -0.05f, -0.2f, 0.05f, 0.2f },
            { 0.34906587f, 0.2617994f, 0.2617994f, 0.34906587f, 0.0f, 0.0f, -0.27925268f, -0.20943952f, -0.20943952f, -0.27925268f, -0.20943952f, -0.20943952f, -0.17453294f, -0.20943952f, -0.12f, -0.18f, 0.43633232f, 0.34906587f, 0.24f, 0.12f, -0.35f, -0.3f, 0.35f, 0.3f, -0.2f, -0.2f, 0.2f, 0.2f },
            { 0.15707964f, 0.34906587f, 0.10471976f, 0.2617994f, 0.0f, 0.0f, -0.15707964f, -0.34906587f, -0.10471976f, -0.2617994f, 0.0f, -0.2617994f, -0.20943952f, -0.17453294f, -0.06f, -0.12f, 0.20943952f, 0.43633232f, 0.12f, 0.24f, -0.08f, -0.35f, 0.2f, 0.35f, -0.05f, -0.2f, 0.05f, 0.2f },
            { 0.34906587f, 0.296706f, 0.2617994f, 0.2617994f, 0.0f, 0.0f, -0.34906587f, -0.296706f, -0.2617994f, -0.2617994f, -0.2617994f, -0.2617994f, -0.17453294f, -0.2617994f, -0.12f, -0.18f, 0.43633232f, 0.43633232f, 0.24f, 0.12f, -0.35f, -0.3f, 0.35f, 0.3f, -0.2f, -0.2f, 0.2f, 0.2f }
        };

        constexpr float TipDepths[][2] = {
            { 0.198f, 0.27f },
            { 0.198f, 0.27f },
            { 0.198f, 0.27f },
            { 0.198f, 0.27f },
            { 0.198f, 0.27f },
            { 0.198f, 0.27f },
            { 0.195f, 0.24f },
            { 0.19f, 0.25f },
            { 0.195f, 0.24f },
            { 0.195f, 0.23f },
            { 0.195f, 0.23f },
            { 0.19f, 0.23f }
        };

        constexpr uint8_t HelperSlots[][12] = {
            { 23, 22, 7, 6, 21, 20, 7, 6, 21, 20, 7, 6 },
            { 22, 24, 6, 8, 20, 22, 6, 8, 20, 22, 6, 8 },
            { 18, 17, 2, 0, 18, 17, 2, 0, 18, 17, 2, 0 },
            { 17, 19, 0, 3, 17, 19, 0, 3, 17, 19, 0, 3 },
            { 28, 27, 12, 11, 24, 23, 12, 11, 24, 23, 12, 11 },
            { 27, 29, 11, 13, 23, 25, 11, 13, 23, 25, 11, 13 },
            { 23, 25, 7, 9, 21, 20, 7, 9, 21, 20, 7, 9 },
            { 25, 26, 9, 10, 20, 22, 9, 10, 20, 22, 9, 10 },
            { 18, 20, 2, 4, 18, 17, 2, 4, 18, 17, 2, 4 },
            { 20, 21, 4, 5, 17, 19, 4, 10, 17, 19, 4, 10 },
            { 28, 30, 12, 14, 24, 23, 12, 14, 24, 23, 12, 14 },
            { 30, 31, 14, 15, 23, 23, 14, 10, 23, 23, 14, 10 }
        };

        struct chest_presets
        {
            int baseline, lower, upper, key;
            float weight;
        };

        static_assert(sizeof(chest_presets) == 20);

        void select_presets(int figure, int size, int clothed, chest_presets& presets)
        {
            constexpr int midpoint = 50;
            constexpr int bank_size = 5;
            constexpr int banks_per_figure = 2;
            constexpr int keys_per_figure = 3;
            constexpr int first_baseline = 1;
            constexpr int first_size = 3;
            size = std::min(size, midpoint * 2);
            const int half = size > midpoint;
            const int lower = first_size + half + bank_size * (clothed + banks_per_figure * figure);
            presets = { first_baseline + bank_size * clothed, lower, lower + 1, keys_per_figure * figure + half, float(size - half * midpoint) / midpoint };
        }

        struct chest_fit
        {
            const uint8_t* slots;
            float depth, blend;
            int shape, control;
            uint8_t fields[8];

            float interpolate(const float* endpoints, int column) const
            {
                return endpoints[column] + (endpoints[column + 1] - endpoints[column]) * blend;
            }

            float evaluate(int field, int low, int high) const
            {
                const float centered = std::min(int(fields[field]), 100) * .01f - .5f;
                return interpolate(ControlCurves[control], centered < 0 ? low : high) * (2 * std::abs(centered));
            }
        };

        void fit_chest(int figure, int clothed, const uint8_t* fields, chest_fit* fit)
        {
            std::copy_n(fields, 8, fit->fields);
            constexpr int figures = 3;
            constexpr int midpoint = 50;
            const int size = std::min(int(fields[0]), 100);
            const int half = size > midpoint;
            const int shape = fields[2] < 4 ? fields[2] : 2;
            fit->blend = (size - half * midpoint) * .02f;
            fit->shape = (figure + figures * shape) * 2 + half;
            fit->control = figure * 2 + half;
            fit->slots = HelperSlots[fit->control + (clothed ? figures * 2 : 0)];
            const auto& depth = TipDepths[figure + figures * (clothed ? 1 : shape)];
            fit->depth = depth[0] + (depth[1] - depth[0]) * .3f;
        }

        enum class chest_chain : int { root, middle, tip };

        void configure_chest(const chest_fit& fit, float* group, chest_chain chain)
        {
            const auto* shape = ShapeCurves[fit.shape];
            const bool directional = fit.fields[2] != 0;
            switch (chain)
            {
                case chest_chain::root:
                    group[12] = fit.evaluate(4, 0, 6);
                    group[13] = fit.evaluate(6, 12, 16);
                    group[14] = 0;
                    group[15] = fit.evaluate(6, 14, 18);
                    group[16] = fit.evaluate(5, 20, 22);
                    group[17] = fit.evaluate(7, 24, 26);
                    group[18] = 1;
                    group[19] = 1 + (1.3f - 1) * fit.fields[3] * .01f;
                    group[20] = 1;
                    break;
                case chest_chain::middle:
                    group[12] = fit.evaluate(4, 2, 8);
                    group[13] = 0;
                    group[14] = 0;
                    group[18] = fit.interpolate(shape, 0);
                    group[19] = fit.interpolate(shape, 2);
                    group[20] = fit.interpolate(shape, 4);
                    break;
                case chest_chain::tip:
                    group[12] = directional ? fit.evaluate(4, 4, 10) : 0;
                    group[13] = directional ? 0 : fit.interpolate(shape, 14);
                    group[14] = directional ? 0 : fit.interpolate(shape, 16);
                    group[15] = fit.interpolate(shape, 12);
                    group[16] = 0;
                    group[17] = 0;
                    group[18] = fit.interpolate(shape, 6);
                    group[19] = fit.interpolate(shape, 8);
                    group[20] = fit.interpolate(shape, 10);
                    break;
                default:
                    return;
            }
        }

        void blend_helper(Transform3D& lower, const Transform3D& upper, float blend)
        {
            lower = lower.interpolate_with(upper, blend);
        }

        struct runtime_interface
        {
            decltype(&create_actor) create_character = create_actor;
            decltype(&destroy_actor) destroy_character = destroy_actor;
            decltype(&bind_simulation) bind = bind_simulation;
            decltype(&set_simulation) change = set_simulation;
            decltype(&run_frame) run = run_frame;
            decltype(&capture_garment) capture = capture_garment;
            decltype(&fit_chest) fit = fit_chest;
            decltype(&configure_chest) configure = configure_chest;
            decltype(&blend_helper) helper = blend_helper;
            decltype(&liquid::anchor) anchor = liquid::anchor;
            decltype(&liquid::prepare_body) prepare_body = liquid::prepare_body;
            decltype(&liquid::prepare_link) prepare_link = liquid::prepare_link;
            decltype(&liquid::prepare_particle) prepare_particle = liquid::prepare_particle;
            decltype(&tty::blend_chain) blend = tty::blend_chain;
            decltype(&select_presets) presets = select_presets;
            decltype(&set_wind) wind = set_wind;
        };

        static_assert(sizeof(runtime_interface) == 128 && sizeof(chest_fit) == 32);
        static_assert(sizeof(Float3) == 12 && sizeof(surface_pose) == 416);
    }

    const void* simulation_api()
    {
        static constexpr runtime_interface api;
        return &api;
    }

    void flush_garments()
    {
        if (!scene)
            return;

        for (auto id : scene->pending)
        {
            auto actor = scene->actors.find(id);
            if (!actor)
                continue;

            actor->queued = false;
            ERR_CONTINUE(!garment_flush(id, *actor));
        }

        scene->pending.clear();
    }

    void shutdown_simulation()
    {
        scene.reset();
        garment_compute.release();
    }
}