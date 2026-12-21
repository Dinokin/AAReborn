#include "../jobs.h"
#include "core/object/class_db.h"
#include "../playback.h"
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
        joint_matrix frame;
        int count;
    };

    namespace
    {
        point3 point(const Vector3& vector) { return {vector.x, vector.y, vector.z}; }

        joint_matrix transform(const Transform3D& source) { return {{point(source.basis[0]), point(source.basis[1]), point(source.basis[2])}, point(source.origin)}; }
    }

    int update_contacts(AACharacterRig& rig, const collider_input& input, const collider_fit* fit, surface_contact* output)
    {
        joint_matrix segment {};
        int last = -1;
        for (auto index = 0; index < input.count; ++index)
        {
            auto& binding = fit[index];
            if (index == 0 || binding.bone != last)
            {
                if (binding.bone < 0 || binding.bone >= rig.get_bone_count())
                    return 0;

                last = binding.bone;
                auto local = transform(rig.get_bone_global_pose(last));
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

        // Hair and liquid step synchronously. Cloth workers have independent storage.
        struct rigid_workspace
        {
            // A 128 KiB pair queue plus 1024 contacts (~480 KiB), step arrays and islands.
            static constexpr uint scratch_bytes = 768 * 1024;
            JobSystemSingleThreaded jobs {cMaxPhysicsJobs};
            TempAllocatorImplWithMallocFallback scratch {scratch_bytes};
        };

        thread_local std::unique_ptr<rigid_workspace> rigid_work;

        bool step_rigid(PhysicsSystem& physics, float seconds, int steps)
        {
            if (!rigid_work)
                rigid_work = std::make_unique<rigid_workspace>();

            return physics.Update(seconds, steps, &rigid_work->scratch, &rigid_work->jobs) == EPhysicsUpdateError::None;
        }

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

        void submit(simulation_sheet& sheet, const surface_pose& pose, const step_interval& interval)
        {
            finish_sheet(sheet);
            sheet.input = pose;
            sheet.elapsed = interval.duration;
            if (interval.reset)
            {
                sheet.simulation.previous = pose;
                sheet.simulation.initial = true;
            }

            sheet.pending = true;
            sheet.particles = sheet.simulation.render_count;
            jobs->submit(sheet);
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
                    return tty::bind(actor, *character, input) ? 0 : -1;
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

        int reset_springs(handle actor, change_action hair_action, int invalidate_garment)
        {
            auto* character = scene ? scene->actors.find(actor) : nullptr;
            if (!character)
                return 0;

            character->body.reset();
            hair::change(character->hair_chains, hair_action);
            if (invalidate_garment)
                garment_change(actor, *character, { simulation_part::garment, change_action::invalidate });

            return 1;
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
        };

        static_assert(sizeof(FrameInput) == 32);

        struct WindTarget
        {
            handle actor;
            int hair;
        };

        static_assert(sizeof(WindTarget) == 16);

        void set_wind(const Wind& wind, int gust, const WindTarget& first, const WindTarget& second)
        {
            constexpr float gust_strength = 3;
            const Vector3 direction = gust ? Vector3(0, 1, 0) : wind.direction;
            float strength = gust ? gust_strength : wind.strength;
            auto tick = Engine::get_singleton()->get_physics_frames();

            for (const auto& target : { first, second })
            {
                if (!target.actor)
                    continue;

                if (auto* actor = scene ? scene->actors.find(target.actor) : nullptr)
                {
                    actor->wind = direction * strength;
                    actor->wind_tick = tick;
                    if (target.hair && actor->hair_chains)
                        actor->hair_chains->apply_wind(direction, strength);
                }
            }
        }

        void stage_contact(const garment_state& garment, AACharacterRig& rig, simulation_frame& frame)
        {
            auto* ray = ObjectDB::get_instance<RayCast3D>(ObjectID(garment.stage_ray));
            if (!ray)
                return;

            const auto& world = frame.world;
            ray->set_global_position(world.xform(rig.get_bone_global_pose(garment.hip).origin));
            ray->set_target_position(Vector3(0, -world.basis.get_column(1).length() * garment.stage_length, 0));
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

            const auto& garment = actor->garment;
            if (garment.stage_ray && garment.rig == input.rig && !garment.panels.empty() && !garment.dirty && actor->modes.running[static_cast<int>(simulation_part::garment)] && garment.advances(frame))
                stage_contact(garment, *rig, frame);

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

        // AA2Play shape, control and tip tables (54E790, 54DC60, 54F830).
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

        enum class spring_shape : int32_t { preset = 0, curved = 1, directional = 2 };

        struct chest_fit
        {
            spring_shape mode;
            int32_t shape_curve, control_curve, tip_curve;
            float weight, blend, roundness, direction, height, spacing, depth;

            float interpolate(const float* endpoints, int column) const
            {
                return endpoints[column] + (endpoints[column + 1] - endpoints[column]) * blend;
            }

            float evaluate(float slider, int low, int high) const
            {
                return interpolate(ControlCurves[control_curve], slider < 0 ? low : high) * std::abs(slider);
            }
        };

        enum class chest_chain : int { root, middle, tip, end };

        void configure_chest(const chest_fit& fit, tty::parameters& group, chest_chain chain)
        {
            const auto* shape = ShapeCurves[fit.shape_curve];
            const bool directional = fit.mode == spring_shape::directional;
            switch (chain)
            {
                case chest_chain::root:
                    group.angles.x = fit.evaluate(fit.direction, 0, 6);
                    group.angles.y = fit.evaluate(fit.spacing, 12, 16);
                    group.angles.z = 0;
                    group.translation.x = fit.evaluate(fit.spacing, 14, 18);
                    group.translation.y = fit.evaluate(fit.height, 20, 22);
                    group.translation.z = fit.evaluate(fit.depth, 24, 26);
                    group.scale.x = 1;
                    group.scale.y = 1 + (1.3f - 1) * fit.roundness * .01f;
                    group.scale.z = 1;
                    break;
                case chest_chain::middle:
                    group.angles.x = fit.evaluate(fit.direction, 2, 8);
                    group.angles.y = 0;
                    group.angles.z = 0;
                    group.scale.x = fit.interpolate(shape, 0);
                    group.scale.y = fit.interpolate(shape, 2);
                    group.scale.z = fit.interpolate(shape, 4);
                    break;
                case chest_chain::tip:
                    group.angles.x = directional ? fit.evaluate(fit.direction, 4, 10) : 0;
                    group.angles.y = directional ? 0 : fit.interpolate(shape, 14);
                    group.angles.z = directional ? 0 : fit.interpolate(shape, 16);
                    group.translation.x = fit.interpolate(shape, 12);
                    group.translation.y = 0;
                    group.translation.z = 0;
                    group.scale.x = fit.interpolate(shape, 6);
                    group.scale.y = fit.interpolate(shape, 8);
                    group.scale.z = fit.interpolate(shape, 10);
                    break;
                case chest_chain::end:
                    return;
            }
        }

        struct chain_fit
        {
            Transform3D anchor_upper, output_upper;
            int parent_source, group, blend_anchor, blend_output;
        };

        struct spring_range
        {
            tty::endpoint lower, upper;
        };

        struct spring_batch
        {
            tty::chain* chains;
            const chain_fit* helpers;
            const spring_range* endpoints;
            int count;
        };

        static_assert(sizeof(chain_fit) == 112 && sizeof(spring_range) == 336 && sizeof(spring_batch) == 32);

        int prepare_springs(uint64_t skeleton, const chest_fit& fit, const spring_batch& batch)
        {
            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(skeleton));
            if (!rig || !batch.chains || !batch.helpers || !batch.endpoints)
                return 0;

            if (unsigned(fit.shape_curve) >= std::size(ShapeCurves) || unsigned(fit.control_curve) >= std::size(ControlCurves) || unsigned(fit.tip_curve) >= std::size(TipDepths))
                return 0;

            constexpr float tip_weight = .3f;
            const auto& depths = TipDepths[fit.tip_curve];
            const float tip_depth = depths[0] + (depths[1] - depths[0]) * tip_weight;
            for (int i = 0; i < batch.count; ++i)
            {
                auto& chain = batch.chains[i];
                const auto& helper = batch.helpers[i];
                if (unsigned(helper.parent_source) >= unsigned(rig->get_bone_count()))
                    return 0;

                chain.parent = rig->get_bone_parent(helper.parent_source);
                if (chain.side)
                    continue;

                if (unsigned(helper.group) >= tty::chest_chains)
                    return 0;

                const auto& range = batch.endpoints[helper.group];
                tty::blend_chain(chain, range.lower, range.upper, fit.weight);
                if (fit.mode != spring_shape::preset)
                    configure_chest(fit, chain.spring, static_cast<chest_chain>(helper.group));

                if (helper.blend_anchor)
                    chain.anchor = chain.anchor.interpolate_with(helper.anchor_upper, fit.blend);
                if (helper.blend_output)
                    chain.output = chain.output.interpolate_with(helper.output_upper, fit.blend);
                if (helper.group == int(chest_chain::end))
                    chain.tip_depth = tip_depth;
            }

            return 1;
        }

        struct runtime_interface
        {
            decltype(&create_actor) create_character = create_actor;
            decltype(&destroy_actor) destroy_character = destroy_actor;
            decltype(&bind_simulation) bind = bind_simulation;
            decltype(&set_simulation) change = set_simulation;
            decltype(&run_frame) run = run_frame;
            decltype(&reset_springs) reset = reset_springs;
            decltype(&capture_garment) capture = capture_garment;
            decltype(&prepare_springs) springs = prepare_springs;
            decltype(&set_wind) wind = set_wind;
        };

        static_assert(sizeof(runtime_interface) == 72 && sizeof(chest_fit) == 44);
        static_assert(sizeof(Float3) == 12 && sizeof(surface_pose) == 416);
    }

    void register_body_playback()
    {
        GDREGISTER_INTERNAL_CLASS(tty::AABodyPlayback);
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
        rigid_work.reset();
        garment_compute.release();
    }
}