namespace
{
    using Key = aa::keyframe;
    static_assert(sizeof(Key) == 44);

    struct AppearanceSampler
    {
        float coordinate;
        int next = 1;

        Transform3D sample(const Key* keys, int count)
        {
            const Key* last = keys + count - 1;

            if (coordinate <= keys->frame)
            {
                last = keys;
            }
            else if (coordinate <= last->frame)
            {
                if (next >= count || keys[next - 1].frame >= coordinate || keys[next].frame < coordinate)
                    next = static_cast<int>(std::lower_bound(keys + 1, last, coordinate, [](const Key& key, float frame)
                    {
                        return key.frame < frame;
                    }) - keys);

                const Key& upper = keys[next];
                const Key& lower = keys[next - 1];
                float weight = (coordinate - lower.frame) / (upper.frame - lower.frame);
                Basis rotation(lower.rotation.slerp(upper.rotation, weight));

                return Transform3D(rotation.scaled_local(lower.scale.lerp(upper.scale, weight)), lower.position.lerp(upper.position, weight));
            }

            return Transform3D(Basis(last->rotation).scaled_local(last->scale), last->position);
        }
    };

    void place_item(uint64_t id, const Transform3D* fallback, const aa::AppearanceMotion* motion)
    {
        auto* node = ObjectDB::get_instance<Node3D>(ObjectID(id));
        if (!node)
            return;

        if (motion)
            node->set_transform(AppearanceSampler {motion->coordinate}.sample(motion->keys + motion->tracks->first, motion->tracks->count));
        else if (fallback)
            node->set_transform(*fallback);

        node->set_visible(motion || fallback);
    }
}

void aa::sample_appearance(const AppearanceMotion& request)
{
    AppearanceSampler sampler {request.coordinate};
    for (auto i = 0; i < request.count; ++i)
    {
        const auto& track = request.tracks[i];
        request.output[i] = sampler.sample(request.keys + track.first, track.count);
    }
}
