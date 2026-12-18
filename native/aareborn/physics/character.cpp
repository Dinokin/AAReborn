#include "../jobs.h"
#include "slots.h"
#include "math.h"
#include <algorithm>
#include <cfloat>
#include <queue>
#include <unordered_set>
#include "../rig.h"
#include "scene/resources/mesh.h"
#include "scene/3d/mesh_instance_3d.h"
#include "scene/resources/3d/skin.h"
#include "servers/rendering/rendering_server.h"
#include "servers/rendering/rendering_device.h"
#include "surface.inl"
#include "deformation.h"
#include "garment_gpu.h"
#include "hair_draw.inl"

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
        joint_matrix head;
        int scalp;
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

        joint_matrix segment = input.head;
        int last = -1;
        for (auto index = 0; index < input.count; ++index)
        {
            auto& binding = fit[index];
            if (index >= input.scalp && binding.bone != last)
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
        enum class fiber_type : int32_t
        {
            cloth,
            hair
        };

        struct simulation_sheet : worker_job
        {
            garment_simulation simulation;
            std::vector<Float3> positions;
            std::unique_ptr<garment_gpu> gpu;
            std::vector<dynamic_draw> streams;
            std::vector<hair_draw> hair_draws;
            fiber_type fiber;
            surface_pose input;
            double elapsed = 0;
            bool pending = false;

            simulation_sheet(const surface_pattern& pattern, const surface_pose& initial, fiber_type type) : worker_job {execute}, simulation(pattern, initial, type == fiber_type::hair ? surface_material::hair : surface_material::cloth), positions(pattern.count), fiber(type), input(initial) {}

            static void execute(worker_job* job)
            {
                auto& sheet = *static_cast<simulation_sheet*>(job);
                sheet.simulation.advance(sheet.input, sheet.elapsed, sheet.positions.data());
                for (auto& draw : sheet.hair_draws)
                    draw.deform(sheet.positions);
                for (int i = 0; i < int(sheet.streams.size()); ++i)
                    aa_cloth_deform(&sheet.simulation, i, sheet.positions.data(), sheet.streams[i].output());
            }
        };

        #include "binding.h"
        #include "garment_fit.h"
        #include "hair_fit.h"
        #include "secondary_fit.h"

        struct character_state
        {
            uint64_t body_rig = 0;
            bool queued = false;
            simulation_modes modes;
            body_state body;
            garment_state garment;
            hair_state hair;
            slots<simulation_sheet> sheets;
            std::unique_ptr<secondary_world> contacts;
            slots<secondary> parts;
            std::vector<dynamic_part> bindings;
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

        handle create_sheet(handle actor, const surface_pattern& pattern, const surface_pose& initial, fiber_type type)
        {
            character_state* character = scene->actors.find(actor);
            if (!character || pattern.count <= 0 || pattern.index_count <= 0)
                return 0;

            return character->sheets.create(pattern, initial, type);
        }

        int bind_hair(handle actor, handle id, const surface_pattern& pattern, const hair_surface& surface)
        {
            simulation_sheet* sheet = lookup(actor, id);
            if (!sheet || sheet->fiber != fiber_type::hair || sheet->pending || pattern.count != int(sheet->positions.size()) || !pattern.particles)
                return -1;

            hair_draw draw;
            if (!draw.bind(pattern, surface))
                return -1;

            sheet->hair_draws.push_back(std::move(draw));
            return int(sheet->hair_draws.size()) - 1;
        }


        struct step_interval
        {
            double duration;
            uint32_t reset;
        };

        void finish_sheet(simulation_sheet& sheet)
        {
            if (sheet.pending && sheet.fiber == fiber_type::cloth)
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
                aa_hair_reset(&sheet->simulation, &pose);

            sheet->pending = true;
            sheet->particles = sheet->fiber == fiber_type::cloth ? sheet->simulation.render_count : 0;
            if (sheet->fiber == fiber_type::cloth)
                jobs->submit(*sheet);
            else
                simulation_sheet::execute(sheet);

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

        handle create_part(handle actor, const secondary_fit& shape, const secondary_frame& initial)
        {
            character_state* character = scene->actors.find(actor);
            if (!character)
                return 0;

            if (!character->contacts)
                character->contacts = std::make_unique<secondary_world>();
            auto& world = *character->contacts;
            for (auto slot = 0; slot < secondary_capacity; ++slot)
            {
                if (!world.used.test(slot))
                    return character->parts.create(world, shape, initial, static_cast<ObjectLayer>(slot));
            }

            return 0;
        }

        void destroy_part(handle actor, handle id)
        {
            character_state* character = scene->actors.find(actor);
            if (character)
                character->parts.erase(id);
        }

        #include "deformation.inl"
        #include "garment.inl"
        #include "hair.inl"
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
            body_change(actor, *character, {simulation_part::mount, change_action::release, 0});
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
                case simulation_part::mount:
                    return body_bind(actor, *character, input) ? 0 : -1;
                case simulation_part::garment:
                    return garment_bind(actor, *character, input) ? 0 : -1;
                case simulation_part::hair:
                    return hair_bind(actor, *character, input) ? 0 : -1;
                default:
                    return -1;
            }
        }

        int set_simulation(handle actor, const simulation_change& change)
        {
            auto character = scene ? scene->actors.find(actor) : nullptr;
            if (!character || change.action < change_action::run || change.action > change_action::prime || change.part < simulation_part::body || change.part > simulation_part::mount)
                return -1;

            if (change.action == change_action::prime)
            {
                if (change.part != simulation_part::body)
                    return -1;
            }
            else
            {
                switch (change.part)
                {
                    case simulation_part::body:
                    case simulation_part::mount:
                        if (!body_change(actor, *character, change))
                            return -1;
                        break;
                    case simulation_part::hair:
                        if (!hair_change(actor, *character, change))
                            return -1;
                        break;
                    case simulation_part::garment:
                        if (!garment_change(actor, *character, change))
                            return -1;
                        break;
                    default:
                        return -1;
                }
            }

            character->modes.apply(change);
            return 0;
        }

        int capture_garment(handle actor, const pose_output& output)
        {
            auto character = scene ? scene->actors.find(actor) : nullptr;
            return character ? garment_capture(actor, *character, output) : -1;
        }

        struct temporary_pose
        {
            AACharacterRig& rig;

            explicit temporary_pose(AACharacterRig& target) : rig(target) { rig.begin(); }

            ~temporary_pose() { rig.restore(); }
        };

        bool publish_simulation(character_state& character, const simulation_frame& frame, AACharacterRig& rig)
        {
            auto& modes = character.modes;
            if (frame.rig == character.body_rig)
            {
                if (modes.running[int(simulation_part::body)] && !body_step<false>(character, frame, rig))
                    return false;
                if (!garment_step(frame.actor, character, frame, rig))
                    return false;
            }
            else if (modes.running[int(simulation_part::hair)] && !hair_apply(frame.actor, character, frame))
            {
                return false;
            }

            rig.publish();
            return !modes.running[int(simulation_part::mount)] || body_swing(frame.actor, character, frame);
        }

        bool prime_body(character_state& character, const simulation_frame& frame, AACharacterRig& rig)
        {
            if (!character.modes.prime || !character.modes.running[int(simulation_part::body)])
                return true;

            temporary_pose prime(rig);
            auto initial = frame;
            initial.seconds = 0;
            body_step<true>(character, initial, rig);
            if (!body_step<false>(character, initial, rig))
                return false;

            character.modes.prime = false;
            return true;
        }

        bool simulate(character_state& character, const simulation_frame& frame)
        {
            auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(frame.rig));
            bool body = frame.rig == character.body_rig;
            if (!rig || (body && !prime_body(character, frame, *rig)))
                return false;

            temporary_pose scope(*rig);
            if (body && character.modes.running[int(simulation_part::body)])
                body_step<true>(character, frame, *rig);

            return publish_simulation(character, frame, *rig);
        }

        int run_frame(const simulation_frame& frame)
        {
            auto actor = scene ? scene->actors.find(frame.actor) : nullptr;
            if (!actor || !std::isfinite(frame.seconds))
                return -1;

            bool body = frame.rig == actor->body_rig;
            if (body && actor->garment.submitted && !garment_flush(frame.actor, *actor))
                return -1;

            if (!simulate(*actor, frame))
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

        struct runtime_interface
        {
            decltype(&create_actor) create_character = create_actor;
            decltype(&destroy_actor) destroy_character = destroy_actor;
            decltype(&bind_simulation) bind = bind_simulation;
            decltype(&set_simulation) change = set_simulation;
            decltype(&run_frame) run = run_frame;
            decltype(&capture_garment) capture = capture_garment;
        };

        static_assert(sizeof(runtime_interface) == 48);
        static_assert(sizeof(Float3) == 12 && sizeof(surface_pose) == 416 && sizeof(secondary_frame) == 44);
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
