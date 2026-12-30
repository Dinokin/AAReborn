enum class snapshot_action : int32_t
{
    measure,
    save,
    restore,
    hold,
    resume
};

// Only fixed-size Jolt state for already bound components crosses this boundary.
// Body IDs, rig handles, scene pointers and allocation sizes come from the live fit.
struct pose_archive final : StateRecorder
{
    uint8_t* bytes;
    size_t capacity;
    size_t cursor = 0;
    bool reading;
    bool world_header = false;
    bool valid = true;

    pose_archive(uint8_t* storage, size_t length, bool restoring) : bytes(storage), capacity(length), reading(restoring) {}

    bool IsEOF() const override
    {
        return cursor >= capacity;
    }

    bool IsFailed() const override
    {
        return !valid;
    }

    void WriteBytes(const void* source, size_t count) override
    {
        if (count > capacity - cursor)
        {
            valid = false;
            return;
        }

        if (bytes && count)
            memcpy(bytes + cursor, source, count);
        cursor += count;
    }

    void ReadBytes(void* destination, size_t count) override
    {
        if (!valid || count > capacity - cursor)
        {
            valid = false;
            return;
        }

        if (count == 1 && bytes[cursor] > 1 && !world_header)
        {
            valid = false;
            return;
        }

        world_header = false;
        if (count)
            memcpy(destination, bytes + cursor, count);
        cursor += count;
    }

    template <typename T>
    void field(T& part)
    {
        static_assert(std::is_trivially_copyable_v<T>);
        if (reading)
            ReadBytes(&part, sizeof(part));
        else
            WriteBytes(&part, sizeof(part));
    }

    void expect(int32_t expected)
    {
        int32_t stored = expected;
        field(stored);
        valid &= stored == expected;
    }

    template <typename T>
    void samples(std::vector<T>& items)
    {
        static_assert(std::is_trivially_copyable_v<T>);
        expect(static_cast<int32_t>(items.size()));
        size_t size = items.size() * sizeof(T);
        if (reading)
            ReadBytes(items.data(), size);
        else
            WriteBytes(items.data(), size);
    }

    void phase(fixed_step& ticks)
    {
        field(ticks.phase);
        valid &= ticks.phase >= 0 && ticks.phase < 1;
    }

    void pose(surface_pose& input)
    {
        field(input.translation);
        field(input.rotation);
        field(input.contacts);
        field(input.wind);
        if (reading)
            valid &= Quat(input.rotation).IsNormalized();
    }

    void sheet(simulation_sheet& panel)
    {
        auto& cloth = panel.simulation;
        expect(static_cast<int>(cloth.fit));
        expect(cloth.staged != nullptr);
        expect(cloth.seat.has_value());
        auto& motion = *static_cast<SoftBodyMotionProperties*>(cloth.body->GetMotionProperties());
        expect(static_cast<int>(motion.GetVertices().size()));
        if (!valid)
            return;

        phase(panel.ticks);
        samples(panel.previous);
        samples(panel.current);
        pose(panel.inputs[panel.current_input]);
        pose(cloth.previous);
        field(cloth.calm_seconds);
        field(cloth.last_wind_acceleration);
        field(cloth.lower);
        field(cloth.upper);
        field(cloth.previous_lower);
        field(cloth.previous_upper);
        field(cloth.initial);
        if (reading)
        {
            motion.RestoreState(*this);
            if (!valid)
                return;

            const float fraction = panel.ticks.blend();
            for (size_t i = 0; i < panel.current.size(); ++i)
                interpolate(Vec3(panel.previous[i]), Vec3(panel.current[i]), fraction).StoreFloat3(&panel.positions[i]);

            for (auto i = 0; i < collider_count; ++i)
                cloth.place_contact(i, Vec3(cloth.previous.contacts[i].start), Vec3(cloth.previous.contacts[i].end));
        }
        else
        {
            motion.SaveState(*this);
        }
    }

    static constexpr auto hair_world = EStateRecorderState::Global | EStateRecorderState::Contacts;

    // Validate variable-length Jolt contact records before the allocator sees them.
    // Hair has only simple shapes and discrete collision detection.
    bool check_contacts(const hair::chains& chains)
    {
        size_t start = cursor;
        if (!valid || capacity - cursor < 1 || bytes[cursor++] != static_cast<uint8_t>(hair_world))
            return false;

        float step = 0;
        Float3 gravity;
        field(step);
        field(gravity);
        if (!(step >= 0 && step <= fixed_step::maximum_delta))
            return false;

        uint32_t pairs = 0;
        field(pairs);
        const auto limit = std::max<size_t>(64, chains.segments.size());
        if (!valid || pairs > limit * 8)
            return false;

        for (uint32_t i = 0; i < pairs; ++i)
        {
            BodyPair pair;
            Float3 position, rotation;
            field(pair);
            field(position);
            field(rotation);
            uint32_t manifolds = 0;
            field(manifolds);
            if (!valid || manifolds > 1 || pair.mBodyA == pair.mBodyB)
                return false;

            for (auto body : {pair.mBodyA, pair.mBodyB})
            {
                if (body.GetIndex() >= chains.segments.size() || chains.segments[body.GetIndex()].body->GetID() != body)
                    return false;
            }

            if (!manifolds)
                continue;

            SubShapeIDPair key;
            field(key);
            uint16_t points = 0;
            field(points);
            if (!valid || points > 4 || key.GetBody1ID() != pair.mBodyA || key.GetBody2ID() != pair.mBodyB)
                return false;

            constexpr size_t manifold_bytes = sizeof(Float3) + sizeof(JPH::Vector<2>) + sizeof(float);
            constexpr size_t point_bytes = 2 * sizeof(Float3) + sizeof(float);
            size_t size = manifold_bytes + points * point_bytes;
            if (size > capacity - cursor)
                return false;
            cursor += size;
        }

        expect(0);
        cursor = start;
        world_header = true;
        return valid;
    }

    void strands(hair::chains& chains)
    {
        phase(chains.ticks);
        field(chains.reset);
        if (chains.reset)
            return;

        field(chains.origin);
        field(chains.head);
        field(chains.mount);
        samples(chains.targets);
        samples(chains.forces);
        samples(chains.translations);
        // Output is sorted by live rig ID. Resolve each saved rotation by its persistent segment index.
        expect(static_cast<int>(chains.output.size()));
        std::vector<int> slots;
        if (reading)
        {
            slots.resize(chains.segments.size(), -1);
            for (auto i = 0; i < static_cast<int>(chains.output.size()); ++i)
                slots[chains.output[i].index] = i;
        }

        for (size_t i = 0; i < chains.output.size(); ++i)
        {
            int segment = chains.output[i].index;
            field(segment);
            if (reading)
            {
                if (!valid || static_cast<size_t>(segment) >= slots.size() || slots[segment] < 0)
                {
                    valid = false;
                    return;
                }

                field(chains.rotations[slots[segment]]);
                slots[segment] = -1;
            }
            else
            {
                field(chains.rotations[i]);
            }
        }

        expect(static_cast<int>(chains.segments.size()));
        auto& bodies = chains.physics.GetBodyInterfaceNoLock();
        for (const auto& segment : chains.segments)
        {
            expect(segment.binding.bone);
            expect(segment.binding.flags);
            auto& body = *segment.body;
            auto position = body.GetPosition();
            auto rotation = body.GetRotation();
            auto linear = body.GetLinearVelocity();
            auto angular = body.GetAngularVelocity();
            field(position);
            field(rotation);
            field(linear);
            field(angular);
            if (!valid)
                return;

            if (reading)
            {
                if (!rotation.IsNormalized() || !(position.LengthSq() < 1.e16f && linear.LengthSq() < 1.e16f && angular.LengthSq() < 1.e16f))
                {
                    valid = false;
                    return;
                }

                bodies.SetPositionRotationAndVelocity(body.GetID(), position, rotation, linear, angular);
            }
        }

        if (reading)
        {
            if (!check_contacts(chains) || !chains.physics.RestoreState(*this))
            {
                valid = false;
                return;
            }
        }
        else
        {
            chains.physics.SaveState(*this, hair_world);
        }

        expect(static_cast<int>(chains.constraints.size()));
        for (auto& joint : chains.constraints)
        {
            if (reading)
                joint->RestoreState(*this);
            else
                joint->SaveState(*this);
        }
    }

    bool transfer(handle actor, character_state& character, AACharacterRig& rig)
    {
        constexpr auto layout = 3;
        expect(layout);
        expect(rig.get_bone_count());
        phase(character.display.ticks);
        auto& history = rig.history();
        auto count = static_cast<int>(history.size());
        field(count);
        if (!valid || count < 0 || count > rig.get_bone_count())
            return false;

        if (reading)
        {
            rig.reset_history(true);
            history.reserve(count);
            for (auto i = 0; i < count; ++i)
            {
                joint_history entry {};
                field(entry);
                if (!valid || static_cast<unsigned>(entry.index) >= static_cast<unsigned>(rig.get_bone_count()) || !entry.previous.rotation.is_normalized() || !entry.current.rotation.is_normalized() || !entry.input.rotation.is_normalized())
                    return false;
                history.push_back(entry);
            }
            if (!rig.restore_tracking())
                return false;
        }
        else
        {
            WriteBytes(history.data(), history.size() * sizeof(joint_history));
        }

        phase(character.body.ticks);
        expect(static_cast<int>(character.body.springs.size()));
        for (auto& spring : character.body.springs)
        {
            field(spring.last_anchor);
            field(spring.displacement);
            field(spring.previous);
            field(spring.rendered);
            field(spring.velocity);
            field(spring.contact_direction);
            field(spring.last_pressure);
            field(spring.sampled);
            field(spring.clearance);
            field(spring.pressure);
            field(spring.history);
            field(spring.seeded);
        }

        expect(character.hair_chains != nullptr);
        if (character.hair_chains && valid)
            strands(*character.hair_chains);

        auto& garment = character.garment;
        expect(static_cast<int>(garment.panels.size()));
        if (!valid)
            return false;

        if (garment.panels.empty())
            return valid && (!bytes || cursor == capacity);

        field(garment.has_pose);
        field(garment.reset);
        if (garment.has_pose && valid)
        {
            field(garment.origin);
            field(garment.orientation);
            for (auto& part : garment.panels)
            {
                auto* panel = lookup(actor, part.sheet);
                if (!panel || !valid)
                    return false;

                sheet(*panel);
                if (!reading || !valid)
                    continue;

                if (panel->gpu)
                {
                    // A held pose may publish without another simulation tick.
                    panel->gpu->invalidate_upload();
                }
                else
                {
                    panel->deform_streams();
                    if (!deform(actor, part.sheet))
                        return false;
                }
            }
        }

        return valid && (!bytes || cursor == capacity);
    }
};

int snapshot(handle actor, snapshot_action action, uint8_t* bytes, int length)
{
    auto* character = scene ? scene->actors.find(actor) : nullptr;
    if (!character || length < 0 || !garment_flush(actor, *character))
        return -1;

    switch (action)
    {
        case snapshot_action::hold:
            character->held = true;
            return 0;
        case snapshot_action::resume:
            if (character->held)
            {
                character->resuming = true;
                character->held = false;
            }
            return 0;
        case snapshot_action::measure:
        case snapshot_action::save:
        case snapshot_action::restore:
            break;
        default:
            return -1;
    }

    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(character->body_rig));
    if (!rig || (action != snapshot_action::measure && !bytes))
        return -1;

    pose_archive archive(bytes, action == snapshot_action::measure ? INT32_MAX : length, action == snapshot_action::restore);
    return archive.transfer(actor, *character, *rig) ? static_cast<int>(archive.cursor) : -1;
}
