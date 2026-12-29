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
            aa_cloth_deform(simulation.draws[i], positions.data(), streams[i].output());
    }
};

struct step_interval
{
    double duration;
    uint32_t reset;
    std::optional<surface_drape> redrape;
    uint64_t frame;
    bool warming;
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
    sheet.submission_frame = interval.frame;
    sheet.warming = interval.warming;
    jobs->submit(sheet);
}
