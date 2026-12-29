struct BrowKey
{
    int frame;
    Vector3 position;
};

struct Brow
{
    uint64_t rig;
    int bone;
    float openness, maximum;
    int expression;
};

static_assert(sizeof(Brow) == 24);

float brow_time(int expression, float openness, float maximum)
{
    constexpr auto first_fixed = 4;
    constexpr auto last_fixed = 7;
    return expression >= first_fixed && expression <= last_fixed ? std::min(maximum, openness_cap) : coordinate(openness, maximum, 0);
}

Vector3 brow_position(const BrowKey* keys, int count, const Brow* request)
{
    const float time = brow_time(request->expression, request->openness, request->maximum);
    auto index = 0;

    while (index < count && time > keys[index].frame)
        ++index;

    if (index == 0 || index == count)
        return keys[std::min(index, count - 1)].position;

    const BrowKey& first = keys[index - 1];
    const BrowKey& last = keys[index];

    return first.position.lerp(last.position, (time - first.frame) / (last.frame - first.frame));
}

void brow(const BrowKey* keys, int count, const Brow& request)
{
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(request.rig));
    if (!rig || static_cast<unsigned>(request.bone) >= static_cast<unsigned>(rig->get_bone_count()))
        return;

    auto pose = rig->rest(request.bone);
    if (count)
        pose.origin = brow_position(keys, count, &request);

    rig->set_bone_pose(request.bone, pose);
}

struct Blend
{
    int lower;
    float fraction;

    void write(float* weights, float amount) const
    {
        weights[lower] = amount * (1 - fraction);
        weights[lower + 1] = amount * fraction;
    }

    void write_transition(float* weights, float progress) const
    {
        float blend = std::clamp(progress, 0.f, 1.f);
        write(weights, 1 - blend);
        write(weights + samples, blend);
    }
};

Blend sample(float openness, const float* times)
{
    auto lower = 0;

    while (lower < samples - 2 && openness > times[lower + 1])
        ++lower;

    float range = times[lower + 1] - times[lower];
    return {lower, range > 0 ? (openness - times[lower]) / range : 0};
}

struct Morph
{
    float eyes, mouth, eye_blend, mouth_blend, brow_blend, right_eye;
};

void morph(const Morph* request, const float* eye_times, const float* mouth_times, float* weights)
{
    Blend eyes = sample(std::clamp(request->eyes, 0.f, maximum_openness), eye_times);
    Blend lips = sample(std::clamp(request->mouth, mouth_times[0], mouth_times[samples - 1]), mouth_times);
    std::fill_n(weights, samples * 8, 0.f);
    eyes.write_transition(weights, request->eye_blend);
    lips.write_transition(weights + samples * 2, request->mouth_blend);
    eyes.write_transition(weights + samples * 4, request->brow_blend);
    eyes.write(weights + samples * 6, 1);
    lips.write(weights + samples * 7, 1);
}

void photo(const Vector3* openness, const float* eye_times, const float* mouth_times, float* weights)
{
    std::fill_n(weights, samples * 3, 0.f);
    sample(openness->x, eye_times).write(weights, 1);
    sample(openness->y, eye_times).write(weights + samples, 1);
    // Timed XA mouths use absolute frame coordinates, even with independently posed eyelids.
    if (mouth_times[0] > maximum_openness)
    {
        sample(std::clamp(openness->z, mouth_times[0], mouth_times[samples - 1]), mouth_times).write(weights + samples * 2, 1);
        return;
    }

    sample(std::min(openness->z, maximum_openness), mouth_times).write(weights + samples * 2, 1);

    // Photo mode exaggerates the closed-to-open displacement beyond the authored track.
    if (openness->z > maximum_openness)
    {
        float amount = openness->z / maximum_openness;
        weights[samples * 2] = 1 - amount;
        weights[samples * 3 - 1] = amount;
    }
}

enum class SamplingMode : int
{
    unset = 0,
    playback = 1,
    photo = 2
};

struct WeightState
{
    Morph last;
    SamplingMode mode;
};

struct WeightRequest
{
    Morph openness;
    SamplingMode mode;
    const float *eyes, *mouth;
};

static_assert(sizeof(WeightState) == 28 && sizeof(WeightRequest) == 48);

int update_weights(WeightState& state, const WeightRequest& request, float* weights)
{
    const auto& pose = request.openness;
    const auto& last = state.last;
    if (state.mode == request.mode && pose.eyes == last.eyes && pose.mouth == last.mouth && pose.eye_blend == last.eye_blend && pose.mouth_blend == last.mouth_blend && pose.brow_blend == last.brow_blend && pose.right_eye == last.right_eye)
        return 0;

    switch (request.mode)
    {
        case SamplingMode::unset:
            return 0;
        case SamplingMode::photo:
        {
            const Vector3 openness(pose.eyes, pose.right_eye, pose.mouth);
            photo(&openness, request.eyes, request.mouth, weights);
            break;
        }
        case SamplingMode::playback:
            morph(&pose, request.eyes, request.mouth, weights);
            break;
    }

    state = {pose, request.mode};
    return 1;
}

struct Key
{
    int first, last;
    float fraction;
};

void accumulate(const Key* keys, const float* channel, float* weights)
{
    for (auto index = 0; index < samples * 2; ++index)
    {
        float weight = channel[index];

        if (weight == 0 || keys[index].first < 0)
            continue;

        const Key& key = keys[index];
        weights[key.first] += (1 - key.fraction) * weight;
        weights[key.last] += key.fraction * weight;
    }
}

struct PaletteBinding
{
    uint64_t instance, geometry;
    int offset, count;
};

struct PaletteBatch
{
    const PaletteBinding* bindings;
    const int* slots;
    int count;
};

static_assert(sizeof(PaletteBinding) == 24 && sizeof(PaletteBatch) == 24);

void apply_preview_blink(float* clock, float delta, const uint64_t* meshes, int count)
{
    const float closure = preview_blink(clock, delta);
    for (auto i = 0; i < count; ++i)
        set_weights(meshes[i], 0, &closure, 1);
}

void apply_palette(const PaletteBatch& batch, const float* weights, int length)
{
    for (auto i = 0; i < batch.count; ++i)
    {
        const auto& binding = batch.bindings[i];
        auto* instance = ObjectDB::get_instance<MeshInstance3D>(ObjectID(binding.instance));
        if (!instance)
            continue;

        const auto geometry = instance->get_mesh();
        if (geometry.is_null() || geometry->get_instance_id() != ObjectID(binding.geometry))
            continue;

        const int slots = std::min(binding.count, instance->get_blend_shape_count());
        for (auto slot = 0; slot < slots; ++slot)
        {
            const int source = batch.slots[binding.offset + slot];
            set_weight(*instance, slot, source < length ? weights[source] : 0.f);
        }
    }
}

struct WeightBinding
{
    uint64_t mesh;
    int offset, source, count, tracks;
};

struct WeightTrack
{
    int channel;
    Key keys[samples * 2];
};

struct WeightBatch
{
    const WeightBinding* bindings;
    const WeightTrack* tracks;
    float* scratch;
    int count;
};

static_assert(sizeof(WeightBinding) == 24 && sizeof(WeightTrack) == 244 && sizeof(WeightBatch) == 32);

void apply_weights(WeightState& state, const WeightRequest& request, const WeightBatch& batch)
{
    const WeightState previous = state;
    float pose[samples * 8];
    if (!update_weights(state, request, pose))
        return;

    // Each channel occupies two sample spans. A mode or layout change invalidates the entire binding set.
    constexpr int channel_size = samples * 2;
    const bool reset = previous.mode != state.mode;
    const bool eyes = reset || previous.last.eyes != state.last.eyes || previous.last.right_eye != state.last.right_eye;
    const bool mouth = reset || previous.last.mouth != state.last.mouth;
    const bool changed[] = {eyes || previous.last.eye_blend != state.last.eye_blend, mouth || previous.last.mouth_blend != state.last.mouth_blend, eyes || previous.last.brow_blend != state.last.brow_blend, eyes || mouth};

    uint64_t current = 0;
    MeshInstance3D* mesh = nullptr;
    auto slots = 0;
    for (auto index = 0; index < batch.count; ++index)
    {
        const auto& binding = batch.bindings[index];
        if (binding.tracks < 0)
        {
            if (!changed[binding.source / channel_size])
                continue;
        }
        else if (binding.tracks > 0)
        {
            // Mixed tracks accumulate into the same slots, so recompute all of them when any input changes.
            auto track = 0;
            while (track < binding.tracks && !changed[batch.tracks[binding.source + track].channel / channel_size])
                ++track;
            if (track == binding.tracks)
                continue;
        }

        if (current != binding.mesh)
        {
            current = binding.mesh;
            mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(current));
            slots = mesh ? mesh->get_blend_shape_count() : 0;
        }

        if (!mesh)
            continue;

        if (binding.tracks < 0)
        {
            const int count = std::min(binding.count, slots - binding.offset);
            for (auto i = 0; i < count; ++i)
                set_weight(*mesh, binding.offset + i, pose[binding.source + i]);

            continue;
        }

        std::fill_n(batch.scratch, binding.count, 0.f);
        for (auto track = 0; track < binding.tracks; ++track)
        {
            const auto& mapping = batch.tracks[binding.source + track];
            accumulate(mapping.keys, pose + mapping.channel, batch.scratch);
        }
        const int count = std::min(binding.count, slots);
        for (auto i = 0; i < count; ++i)
            set_weight(*mesh, i, batch.scratch[i]);
    }
}

struct FaceFrame
{
    Brow brow;
    const BrowKey* keys;
    ExpressionState* transition;
    double delta;
    MouthTiming timing;
    int key_count;
};

static_assert(sizeof(FaceFrame) == 64);

void apply_frame(WeightState& state, WeightRequest& request, const WeightBatch& batch, const FaceFrame& frame)
{
    if (frame.transition)
    {
        auto& transition = *frame.transition;
        advance_expression(transition, frame.delta, frame.timing);
        request.openness.mouth = transition.mouth_sample;
        if (request.mode == SamplingMode::playback)
        {
            request.openness.eye_blend = transition.eye_weight;
            request.openness.mouth_blend = transition.mouth_weight;
            request.openness.brow_blend = transition.brow_weight;
        }
    }

    apply_weights(state, request, batch);
    if (frame.brow.bone >= 0)
        brow(frame.keys, frame.key_count, frame.brow);
}
