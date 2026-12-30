#include "character.h"
#include "../jobs.h"
#include "core/object/class_db.h"
#include "../playback/playback.h"
#include "../rendering/render_thread.h"
#include "../runtime_random.h"
#include "../simd/lanes.h"
#include "fixed_step.h"
#include "core/config/engine.h"
#include "slots.h"
#include "cloth/fit_math.h"
#include <algorithm>
#include <atomic>
#include <cfloat>
#include <queue>
#include <type_traits>
#include <unordered_set>
#include "../rig/rig.h"
#include "../simd/pose_simd.h"
#include "../rig/head_placement.h"
#include "../simd/transform_simd.h"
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
#include <Jolt/Jolt.h>
#include <Jolt/Core/TempAllocator.h>
#include <Jolt/Physics/PhysicsSystem.h>
#include <Jolt/Physics/Body/BodyCreationSettings.h>
#include <Jolt/Geometry/ClosestPoint.h>
#include <meshoptimizer.h>
#include <vector>
#include <Jolt/Physics/SoftBody/SoftBodyCreationSettings.h>
#include <Jolt/Physics/SoftBody/SoftBodyMotionProperties.h>
#include <Jolt/Physics/Collision/Shape/TaperedCapsuleShape.h>
#include <array>
#include <optional>
#include <cmath>
#include "cloth/surface_step.h"
#include <Jolt/Physics/Collision/Shape/SphereShape.h>
#include <Jolt/Core/JobSystemSingleThreaded.h>
#include <Jolt/Physics/Constraints/ConstraintPart/AngleConstraintPart.h>
#include <Jolt/Physics/Constraints/ConstraintPart/SpringPart.h>
#include <Jolt/Physics/Constraints/PointConstraint.h>
#include <Jolt/Physics/Constraints/SixDOFConstraint.h>
#include <Jolt/Physics/Collision/Shape/BoxShape.h>
#include <Jolt/Physics/Collision/Shape/CapsuleShape.h>
#include <Jolt/Physics/Collision/ContactListener.h>

using namespace JPH;

namespace
{
    Vec3 interpolate(Vec3Arg start, Vec3Arg end, float fraction)
    {
        return start + (end - start) * fraction;
    }

    Vector3 vector3(const Float3& point)
    {
        return {point.x, point.y, point.z};
    }

    Float3 float3(const Vector3& point)
    {
        return {point.x, point.y, point.z};
    }
}

#include "cloth/surface.inl"
#include "cloth/garment_gpu.h"

namespace aa
{
    namespace
    {
        #include "binding.inl"
        #include "rigid_body.inl"
        #include "liquid.inl"
        #include "hair.inl"
        #include "body/springs.inl"
        #include "body/fit.inl"
        #include "cloth/sheet_job.inl"
        #include "cloth/garment_fit.inl"
        #include "cloth/pattern_mesh.inl"
    }

    #include "cloth/garment_state.inl"

    // Owned by the detached rig until its actual pose and room colliders are available.
    struct campus_garment
    {
        garment_state state;
        std::vector<cloth::source_mesh> sources;
        std::vector<cloth::draw_group> groups;
    };

    namespace
    {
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
            body_springs::state body;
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

        #include "cloth/sheet.inl"
        #include "cloth/binding.inl"
        #include "cloth/garment.inl"
        #include "body/rig.inl"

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
                    return body_springs::bind(*character, input) ? 0 : -1;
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

        void set_wind(const Wind& wind, int gust, const WindTarget* targets, int count)
        {
            constexpr float gust_strength = 3;
            const Vector3 force = gust ? Vector3(0, gust_strength, 0) : wind.direction * wind.strength;
            const auto tick = Engine::get_singleton()->get_physics_frames();

            for (auto index = 0; index < count; ++index)
            {
                const auto& target = targets[index];
                if (!target.actor)
                    continue;

                if (auto* actor = scene ? scene->actors.find(target.actor) : nullptr)
                {
                    actor->wind = force;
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
                // Springs only read the live pose until apply(), so their advance can overlap the sheet workers.
                const bool garment_valid = character.held || garment_step(frame.actor, character, frame, rig);
                const bool springs = character.modes.running[static_cast<int>(simulation_part::body)];
                const auto world = springs && rig.detail ? Transform3D(Basis::from_scale(frame.world.basis.get_scale()), Vector3()) : frame.world;
                if (springs && !character.held)
                    body_springs::advance(character.body, rig, world, frame.seconds);

                if (!garment_valid)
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
                    body_springs::apply(character.body, rig, world);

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

            if (body)
                actor->warming = input.preparing || (frame.seconds == 0 && rig->detail && !node->is_visible_in_tree());

            if (!simulate(*actor, frame, *rig, input))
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
            decltype(&body_springs::prepare_springs) springs = body_springs::prepare_springs;
            decltype(&set_wind) wind = set_wind;
            decltype(&warming_garment) warming = warming_garment;
            decltype(&snapshot) transfer = snapshot;
        };

        static_assert(sizeof(runtime_interface) == 88);
        static_assert(sizeof(Float3) == 12 && sizeof(surface_pose) == 416);
    }

    const void* physics_api()
    {
        static constexpr runtime_interface api;
        return &api;
    }

    void flush_garments()
    {
        if (!scene)
            return;

        // Upload completed outfits while other characters' sheets are still solving.
        size_t waiting = 0;
        for (auto id : scene->pending)
        {
            auto actor = scene->actors.find(id);
            if (!actor)
                continue;

            auto& state = actor->garment;
            if ((actor->warming || scene->pending.size() > 1) && state.submitted && std::any_of(state.panels.begin(), state.panels.end(), [actor](const auto& panel)
            {
                auto& sheet = *actor->sheets.find(panel.sheet);
                if (sheet.pending)
                    sheet.pending = jobs->busy(sheet);

                return sheet.pending;
            }))
            {
                scene->pending[waiting++] = id;
                continue;
            }

            actor->queued = false;
            ERR_CONTINUE(!garment_flush(id, *actor));
        }

        size_t deferred = 0;
        for (size_t i = 0; i < waiting; ++i)
        {
            auto id = scene->pending[i];
            auto* actor = scene->actors.find(id);
            // Only hidden preparation can cross the frame boundary.
            if (actor->warming)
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
        rigid_body::rigid_work.reset();
        render_sync([]
        {
            garment_compute.release();
        });
    }
}
