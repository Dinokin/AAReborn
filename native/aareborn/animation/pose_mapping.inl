namespace
{
    using aa::pose::Frame;
    using aa::pose::LocalSlot;
    using aa::pose::Mapping;

    struct Scatter
    {
        const int32_t* slots;
        LocalSlot* output;
        const Frame* frames;
        const Basis* rotations;
        int32_t count, ribbon, alternate;
    };

    static_assert(sizeof(Scatter) == 48);

    void scatter(const Scatter& input, const Transform3D* samples)
    {
        for (auto i = 0; i < input.count; ++i)
            input.output[input.slots[i]] = {samples[i], 1};

        if (!input.rotations)
            return;

        auto rotate = [&](int index, const Basis& rotation)
        {
            if (index < 0)
                return;

            LocalSlot& slot = input.output[index];
            if (!slot.active)
                slot = {input.frames[index].rest, 1};

            slot.pose.basis *= rotation;
        };

        rotate(input.ribbon, input.rotations[0]);
        rotate(input.alternate, input.rotations[1]);
    }

    Transform3D resolve(const Frame* frames, const LocalSlot* locals, int index)
    {
        const Frame& frame = frames[index];
        const auto parent = frame.parent < 0 ? Transform3D() : resolve(frames, locals, frame.parent);
        if (frame.slot < 0)
            return parent;

        const LocalSlot& local = locals[frame.slot];

        return aa::compose(parent, local.active ? local.pose : frame.rest);
    }
}
