#include "../jobs.h"
#include "core/object/class_db.h"
#include "../playback.h"
#include "../runtime_random.h"
#include "lanes.h"
#include "fixed_step.h"
#include "core/config/engine.h"
#include "slots.h"
#include "math.h"
#include <algorithm>
#include <cfloat>
#include <queue>
#include <type_traits>
#include <unordered_set>
#include "../rig.h"
#include "../pose_simd.h"
#include "../encounter.h"
#include "../transform_simd.h"
#include "scene/resources/mesh.h"
#include "scene/3d/mesh_instance_3d.h"
#include "scene/3d/physics/collision_shape_3d.h"
#include "scene/resources/3d/concave_polygon_shape_3d.h"
#include "scene/resources/3d/capsule_shape_3d.h"
#include "scene/resources/3d/world_3d.h"
#include "scene/main/scene_tree.h"
#include "core/math/triangle_mesh.h"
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
        point3 point(const Vector3& vector)
        {
            return {vector.x, vector.y, vector.z};
        }

        joint_matrix transform(const Transform3D& source)
        {
            return {{point(source.basis[0]), point(source.basis[1]), point(source.basis[2])}, point(source.origin)};
        }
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
            fixed_step ticks;
            std::vector<Float3> positions, previous, current;
            surface_pose inputs[2];
            unsigned current_input = 0;
            std::unique_ptr<garment_gpu> gpu;
            std::vector<dynamic_draw> streams;
            double elapsed = 0;
            bool pending = false;
            std::optional<surface_drape> redrape;

            simulation_sheet(const surface_pattern& pattern, const surface_pose& initial) : worker_job {execute}, simulation(pattern, initial), positions(pattern.count), previous(pattern.count), current(pattern.count), inputs {initial, initial} {}

            void update()
            {
                const auto& input = inputs[current_input];
                bool initial = simulation.initial;
                if (initial)
                    ticks = {};

                ticks.advance(elapsed);
                if (!ticks.count && initial)
                {
                    simulation.advance(input, 0, current.data(), previous.data());
                    previous = current;
                }

                for (auto tick = 0; tick < ticks.count; ++tick)
                {
                    previous.swap(current);
                    float weight = ticks.sample(tick);
                    if (initial || weight == 1)
                        simulation.advance(input, fixed_step::seconds, current.data(), previous.data());
                    else
                        simulation.advance(input.between(inputs[current_input ^ 1], weight), fixed_step::seconds, current.data(), previous.data());

                    if (initial)
                    {
                        previous = current;
                        initial = false;
                    }
                }

                // Only the particle prefix is ours. The scene thread owns the palette suffix.
                const float blend = ticks.blend();
                if (blend == 0)
                {
                    std::memcpy(positions.data(), previous.data(), previous.size() * sizeof(Float3));

                    return;
                }

                // Three unaligned packets span exactly one SIMD width of packed XYZ vertices.
                const auto weight = simd::splat(blend);
                size_t i = 0;
                for (; i + simd::width <= previous.size(); i += simd::width)
                {
                    simd::lane from[3], to[3];
                    static_assert(sizeof(from) == simd::width * sizeof(Float3));
                    std::memcpy(from, previous.data() + i, sizeof(from));
                    std::memcpy(to, current.data() + i, sizeof(to));
                    for (auto packet = 0; packet < 3; ++packet)
                        from[packet] = simd::sum(from[packet], simd::product_of(simd::difference(to[packet], from[packet]), weight));
                    std::memcpy(positions.data() + i, from, sizeof(from));
                }

                for (; i < previous.size(); ++i)
                    interpolate(Vec3(previous[i]), Vec3(current[i]), blend).StoreFloat3(&positions[i]);
            }

            static void execute(worker_job* job)
            {
                auto& sheet = *static_cast<simulation_sheet*>(job);
                if (sheet.redrape)
                    sheet.simulation.redrape(*sheet.redrape, sheet.inputs[sheet.current_input]);

                sheet.update();
                sheet.deform_streams();
            }

            void deform_streams()
            {
                for (auto i = 0; i < static_cast<int>(streams.size()); ++i)
                    aa_cloth_deform(&simulation, i, positions.data(), streams[i].output());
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
    }

    // Owned by the detached rig until its actual pose and room colliders are available.
    struct campus_garment
    {
        garment_state state;
        std::vector<cloth::source_mesh> sources;
        std::vector<cloth::draw_group> groups;
    };

    namespace
    {
        #include "hair.inl"
        #include "secondary.inl"

        // DEVIATION: the animated legs used to lead the displayed cloth by one tick.
        // Keep the live pose for solver input and delay only the published skeleton.
        struct display_pose
        {
            fixed_step ticks;
            uint64_t frame = UINT64_MAX;

            static pose_components blend(const pose_components& from, const pose_components& to, float weight)
            {
                if (weight == 1)
                    return to;

                return {simd::interpolate_rotation(from.rotation, to.rotation, weight), from.scale.lerp(to.scale, weight), from.origin.lerp(to.origin, weight)};
            }

            void reset()
            {
                frame = UINT64_MAX;
                ticks = {};
            }

            void apply(AACharacterRig& rig, const simulation_frame& sample)
            {
                if (sample.seconds <= 0 || sample.seconds > fixed_step::maximum_delta)
                {
                    rig.reset_history(false);
                    reset();
                    return;
                }

                if (frame == UINT64_MAX || sample.frame != frame + 1 || !rig.tracking())
                {
                    rig.reset_history(true);
                    ticks = {};
                }

                frame = sample.frame;
                ticks.advance(sample.seconds);
                auto& joints = rig.history();
                if (joints.empty())
                    return;

                const float previous_weight = ticks.count > 1 ? ticks.sample(ticks.count - 2) : 0;
                const float current_weight = ticks.count ? ticks.sample(ticks.count - 1) : 0;
                const float fraction = ticks.blend();
                size_t slot = 0;
                while (slot < joints.size())
                {
                    auto& history = joints[slot];
                    const auto& local = rig.poses[history.index];
                    const pose_components input {local.rotation, local.scale, local.local.origin};

                    if (ticks.count)
                    {
                        // Both displayed endpoints must have caught up before a held joint can leave the list.
                        if (history.input == input && (ticks.count > 1 || history.current == input))
                        {
                            rig.retire_history(slot);
                            continue;
                        }

                        history.previous = ticks.count == 1 ? history.current : blend(history.input, input, previous_weight);
                        history.current = blend(history.input, input, current_weight);
                    }

                    history.input = input;
                    rig.set_components(history.index, fraction ? blend(history.previous, history.current, fraction) : history.previous);
                    ++slot;
                }
            }
        };

        struct character_state
        {
            uint64_t body_rig = 0;
            uint64_t wind_tick = 0;
            Vector3 wind;
            bool queued = false;
            bool warming = false;
            bool head_interpolated = false;
            bool held = false;
            bool resuming = false;
            uint64_t resumed_frame = UINT64_MAX;
            simulation_modes modes;
            display_pose display;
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
            std::optional<surface_drape> redrape;
        };

        void finish_sheet(simulation_sheet& sheet)
        {
            if (sheet.pending)
                jobs->finish(sheet);
        }

        void submit(simulation_sheet& sheet, const surface_pose& pose, const step_interval& interval)
        {
            finish_sheet(sheet);
            sheet.current_input ^= 1;
            sheet.inputs[sheet.current_input] = pose;
            sheet.elapsed = interval.duration;
            sheet.redrape = interval.redrape;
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

            explicit temporary_pose(AACharacterRig& target) : rig(target)
            {
                rig.begin();
            }

            ~temporary_pose()
            {
                rig.restore();
            }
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
            if (character->body_rig)
                if (auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(character->body_rig)))
                    rig->reset_history(false);

            scene->actors.erase(actor);
        }

        int bind_simulation(handle actor, const binding_input& input)
        {
            if (!actor && input.part == simulation_part::garment)
                return garment_bind(0, nullptr, input) ? 0 : -1;

            auto character = scene ? scene->actors.find(actor) : nullptr;
            if (!character || !input.payload || input.size <= 0)
                return -1;

            switch (input.part)
            {
                case simulation_part::body:
                    return tty::bind(*character, input) ? 0 : -1;
                case simulation_part::garment:
                    return garment_bind(actor, character, input) ? 0 : -1;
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
                    {
                        character->display.reset();
                        character->body.reset();
                    }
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

            character->display.reset();
            character->body.reset();
            hair::change(character->hair_chains, hair_action);
            if (invalidate_garment)
                garment_change(actor, *character, {simulation_part::garment, change_action::invalidate});

            return 1;
        }

        int capture_garment(handle actor, const pose_output& output)
        {
            auto character = scene ? scene->actors.find(actor) : nullptr;
            return character ? garment_capture(actor, *character, output) : -1;
        }

        struct FrameInput
        {
            handle actor;
            uint64_t rig, body;
            double seconds;
            uint64_t wardrobe_frame;
            int32_t preparing, piece_count;
            const HeadBinding* head;
            const HeadPiece* pieces;
        };

        static_assert(sizeof(FrameInput) == 64 && offsetof(FrameInput, head) == 48);

        void align_head(const FrameInput& input, const Transform3D* offset, const Transform3D& placement, uint64_t frame)
        {
            for (auto i = 0; i < input.piece_count; ++i)
            {
                const auto& piece = input.pieces[i];
                if (piece.kind != HeadPieceKind::Rig)
                {
                    place_head(placement, &piece, 1, false);
                }
                else if (offset)
                {
                    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(piece.instance));
                    if (rig)
                    {
                        rig->head_frame = frame;
                        rig->head_transform = *offset;
                        rig->head_is_offset = true;
                    }
                }
            }
        }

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

            for (const auto& target : {first, second})
            {
                if (!target.actor)
                    continue;

                if (auto* actor = scene ? scene->actors.find(target.actor) : nullptr)
                {
                    actor->wind = direction * strength;
                    actor->wind_tick = tick;
                    if (actor->hair_chains)
                        actor->hair_chains->wind_enabled = target.hair != 0;
                }
            }
        }

        bool simulate(character_state& character, const simulation_frame& frame, AACharacterRig& rig, const FrameInput& input)
        {
            temporary_pose scope(rig);
            if (frame.rig == character.body_rig)
            {
                const bool springs = character.modes.running[static_cast<int>(simulation_part::body)];
                const auto world = springs && rig.detail ? Transform3D(Basis::from_scale(frame.world.basis.get_scale()), Vector3()) : frame.world;
                if (springs && !character.held)
                    tty::advance(character.body, rig, world, frame.seconds);

                if (!character.held && !garment_step(frame.actor, character, frame, rig))
                    return false;

                const int neck = input.head ? input.head->neck : -1;
                const auto live = neck >= 0 ? rig.get_bone_global_pose(neck) : Transform3D();
                if (character.held)
                {
                    float fraction = character.display.ticks.blend();
                    for (auto& history : rig.history())
                        rig.set_components(history.index, fraction ? display_pose::blend(history.previous, history.current, fraction) : history.previous);
                }
                else
                {
                    character.display.apply(rig, frame);
                }
                if (springs)
                    tty::apply(character.body, rig, world);

                if (neck >= 0)
                {
                    const auto& displayed = rig.get_bone_global_pose(neck);
                    const bool interpolated = live != displayed;
                    // Rigid nodes retain the last placement after the per-frame rig correction expires.
                    const bool animated = rig.head_frame == frame.frame && !rig.head_is_offset;
                    if (interpolated)
                    {
                        // A fitted neck can differ from the authored pose. Correct rigid attachments just like the face.
                        const auto offset = compose(displayed, live.affine_inverse());
                        const auto placement = animated ? compose(offset, rig.head_transform) : compose(displayed, input.head->inverse_neck);
                        align_head(input, &offset, placement, frame.frame);
                    }
                    else if (character.head_interpolated && !animated)
                    {
                        align_head(input, nullptr, compose(displayed, input.head->inverse_neck), frame.frame);
                    }

                    character.head_interpolated = interpolated;
                }

                if (!publish_garment(frame.actor, character.garment, rig))
                    return false;
            }
            else if (character.modes.running[static_cast<int>(simulation_part::hair)] && character.hair_chains && !character.hair_chains->apply(frame, rig, character.body_rig))
            {
                return false;
            }

            rig.publish();

            return true;
        }

        int run_frame(const FrameInput& input)
        {
            auto* actor = scene ? scene->actors.find(input.actor) : nullptr;
            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
            auto* node = ObjectDB::get_instance<Node3D>(ObjectID(input.body));
            if (!actor || !rig || !node || !std::isfinite(input.seconds))
                return -1;

            auto* engine = Engine::get_singleton();
            simulation_frame frame {input.actor, input.rig, node->get_global_transform(), actor->held ? 0 : input.seconds, engine->get_process_frames(), {}};

            // A blocking wardrobe swap can stretch the next frame enough to reset otherwise continuous motion.
            if (input.wardrobe_frame != 0 && input.wardrobe_frame == frame.frame && frame.seconds > fixed_step::maximum_delta)
                frame.seconds = fixed_step::maximum_delta;

            if (actor->wind_tick == engine->get_physics_frames())
                frame.wind = actor->wind;

            bool body = frame.rig == actor->body_rig;
            if (actor->resuming && !actor->held)
            {
                // A save can complete after drawing, before the engine advances its frame counter.
                actor->resuming = false;
                actor->display.frame = frame.frame - 1;
                actor->garment.advanced = frame.frame - 1;
                actor->resumed_frame = frame.frame;
            }

            // The hair rigs are published in separate calls during this same frame.
            if (actor->resumed_frame == frame.frame)
                frame.seconds = std::min(frame.seconds, fixed_step::maximum_delta);

            if (body && actor->garment.submitted && !garment_flush(frame.actor, *actor))
                return -1;

            if (!simulate(*actor, frame, *rig, input))
            {
                actor->sheets.for_each(finish_sheet);
                return -1;
            }

            if (body && actor->garment.submitted)
            {
                if (!RenderingDevice::get_singleton())
                    return garment_flush(frame.actor, *actor) ? 0 : -1;

                actor->warming = input.preparing || (frame.seconds == 0 && rig->detail && !node->is_visible_in_tree());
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
            {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, -0.10471976f, 0.0f, 0.07f, 0.0f, -0.03f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, -0.10471976f, -0.13962634f, 0.07f, 0.08f, -0.03f, -0.04f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, -0.08726647f, 0.0f, 0.06f, 0.0f, -0.05f},
            {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, -0.08726647f, -0.12217305f, 0.06f, 0.1f, -0.05f, -0.1f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, -0.12217305f, 0.0f, 0.13f, 0.0f, -0.05f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, -0.12217305f, -0.17453294f, 0.13f, 0.14f, -0.05f, -0.03f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f},
            {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f},
            {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.2f, 1.0f, 0.9f, 1.0f, 0.9f, 1.1f, 1.15f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.15f, 0.9f, 0.9f, 0.9f, 0.9f, 1.15f, 1.05f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.15f, 1.0f, 0.95f, 1.0f, 0.95f, 1.1f, 1.15f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f},
            {1.0f, 1.0f, 1.0f, 1.0f, 1.15f, 1.15f, 0.95f, 0.95f, 0.95f, 0.95f, 1.15f, 1.1f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.25f, 1.0f, 0.95f, 1.0f, 0.95f, 1.1f, 1.1f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.25f, 1.1f, 0.95f, 0.95f, 0.95f, 0.95f, 1.1f, 1.15f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.05f, 1.05f, 1.0f, 1.0f, 1.4f, 1.4f, 0.7f, 0.7f, 0.7f, 0.7f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f},
            {1.05f, 1.1f, 1.0f, 1.05f, 1.4f, 1.3f, 0.7f, 0.7f, 0.7f, 0.7f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.1f, 1.1f, 1.1f, 1.05f, 1.4f, 1.5f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.1f, 1.1f, 1.05f, 1.1f, 1.5f, 1.45f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.05f, 1.0f, 1.05f, 1.4f, 1.5f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f},
            {1.05f, 1.05f, 1.05f, 1.05f, 1.5f, 1.45f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}
        };

        constexpr float ControlCurves[][28] = {
            {0.10471976f, 0.296706f, 0.10471976f, 0.17453294f, 0.0f, 0.0f, -0.10471976f, -0.296706f, -0.10471976f, -0.17453294f, 0.0f, -0.17453294f, -0.15707964f, -0.17453294f, -0.06f, -0.08f, 0.15707964f, 0.43633232f, 0.12f, 0.16f, -0.09f, -0.3f, 0.15f, 0.3f, -0.03f, -0.1f, 0.03f, 0.1f},
            {0.296706f, 0.31415927f, 0.17453294f, 0.22689281f, 0.0f, 0.0f, -0.296706f, -0.31415927f, -0.17453294f, -0.22689281f, -0.17453294f, -0.22689281f, -0.17453294f, -0.2617994f, -0.08f, -0.18f, 0.43633232f, 0.43633232f, 0.16f, 0.12f, -0.3f, -0.3f, 0.3f, 0.3f, -0.1f, -0.15f, 0.1f, 0.15f},
            {0.15707964f, 0.34906587f, 0.10471976f, 0.2617994f, 0.0f, 0.0f, -0.15707964f, -0.27925268f, -0.10471976f, -0.20943952f, 0.0f, -0.20943952f, -0.20943952f, -0.17453294f, -0.08f, -0.12f, 0.20943952f, 0.43633232f, 0.16f, 0.24f, -0.12f, -0.35f, 0.2f, 0.35f, -0.05f, -0.2f, 0.05f, 0.2f},
            {0.34906587f, 0.2617994f, 0.2617994f, 0.34906587f, 0.0f, 0.0f, -0.27925268f, -0.20943952f, -0.20943952f, -0.27925268f, -0.20943952f, -0.20943952f, -0.17453294f, -0.20943952f, -0.12f, -0.18f, 0.43633232f, 0.34906587f, 0.24f, 0.12f, -0.35f, -0.3f, 0.35f, 0.3f, -0.2f, -0.2f, 0.2f, 0.2f},
            {0.15707964f, 0.34906587f, 0.10471976f, 0.2617994f, 0.0f, 0.0f, -0.15707964f, -0.34906587f, -0.10471976f, -0.2617994f, 0.0f, -0.2617994f, -0.20943952f, -0.17453294f, -0.06f, -0.12f, 0.20943952f, 0.43633232f, 0.12f, 0.24f, -0.08f, -0.35f, 0.2f, 0.35f, -0.05f, -0.2f, 0.05f, 0.2f},
            {0.34906587f, 0.296706f, 0.2617994f, 0.2617994f, 0.0f, 0.0f, -0.34906587f, -0.296706f, -0.2617994f, -0.2617994f, -0.2617994f, -0.2617994f, -0.17453294f, -0.2617994f, -0.12f, -0.18f, 0.43633232f, 0.43633232f, 0.24f, 0.12f, -0.35f, -0.3f, 0.35f, 0.3f, -0.2f, -0.2f, 0.2f, 0.2f}
        };

        constexpr float TipDepths[][2] = {{0.198f, 0.27f}, {0.198f, 0.27f}, {0.198f, 0.27f}, {0.198f, 0.27f}, {0.198f, 0.27f}, {0.198f, 0.27f}, {0.195f, 0.24f}, {0.19f, 0.25f}, {0.195f, 0.24f}, {0.195f, 0.23f}, {0.195f, 0.23f}, {0.19f, 0.23f}};

        enum class spring_shape : int32_t
        {
            preset = 0,
            curved = 1,
            directional = 2
        };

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

        enum class chest_chain : int
        {
            root,
            middle,
            tip,
            end
        };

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

            if (static_cast<unsigned>(fit.shape_curve) >= std::size(ShapeCurves) || static_cast<unsigned>(fit.control_curve) >= std::size(ControlCurves) || static_cast<unsigned>(fit.tip_curve) >= std::size(TipDepths))
                return 0;

            constexpr auto tip_weight = .3f;
            const auto& depths = TipDepths[fit.tip_curve];
            const float tip_depth = depths[0] + (depths[1] - depths[0]) * tip_weight;
            for (auto i = 0; i < batch.count; ++i)
            {
                auto& chain = batch.chains[i];
                const auto& helper = batch.helpers[i];
                if (static_cast<unsigned>(helper.parent_source) >= static_cast<unsigned>(rig->get_bone_count()))
                    return 0;

                chain.parent = rig->get_bone_parent(helper.parent_source);
                if (chain.side)
                    continue;

                if (static_cast<unsigned>(helper.group) >= tty::chest_chains)
                    return 0;

                const auto& range = batch.endpoints[helper.group];
                tty::blend_chain(chain, range.lower, range.upper, fit.weight);
                if (fit.mode != spring_shape::preset)
                    configure_chest(fit, chain.spring, static_cast<chest_chain>(helper.group));

                if (helper.blend_anchor)
                    chain.anchor = chain.anchor.interpolate_with(helper.anchor_upper, fit.blend);
                if (helper.blend_output)
                    chain.output = chain.output.interpolate_with(helper.output_upper, fit.blend);
                if (helper.group == static_cast<int>(chest_chain::end))
                    chain.tip_depth = tip_depth;
            }

            return 1;
        }

        int warming_garment(handle actor)
        {
            auto* character = scene->actors.find(actor);

            return character && character->warming && character->garment.submitted;
        }

        #include "snapshot.inl"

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
            decltype(&warming_garment) warming = warming_garment;
            decltype(&snapshot) transfer = snapshot;
        };

        static_assert(sizeof(runtime_interface) == 88 && sizeof(chest_fit) == 44);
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

        size_t deferred = 0;
        for (auto id : scene->pending)
        {
            auto actor = scene->actors.find(id);
            if (!actor)
                continue;

            // A hidden campus outfit can settle across frames. The next visible step joins the job before reading it.
            auto& state = actor->garment;
            if (actor->warming && state.submitted && std::any_of(state.panels.begin(), state.panels.end(), [actor](const auto& panel)
            {
                return jobs->busy(*actor->sheets.find(panel.sheet));
            }))
            {
                scene->pending[deferred++] = id;
                continue;
            }

            actor->queued = false;
            ERR_CONTINUE(!garment_flush(id, *actor));
        }

        scene->pending.resize(deferred);
    }

    void shutdown_simulation()
    {
        scene.reset();
        rigid_work.reset();
        garment_compute.release();
    }
}
