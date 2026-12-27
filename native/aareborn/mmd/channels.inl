struct Channel
{
    Timeline<BoneKey> track;
    Pose pose;

    Pose at(float frame, float scale) const
    {
        return sample(track, frame).scene(scale);
    }
};

static_assert(sizeof(Channel) == 48);

// Only enqueue nonlinear curves. Rotation-only tracks can fill a batch across bones.
struct CurveBatch
{
    static constexpr int size = sizeof(simd::lane) / sizeof(double);
    double start[size], end[size], target[size];

    struct Results
    {
        static constexpr auto capacity = 4;
        const Curve* curves[capacity];
        float* weights[capacity];
        int count;

        void publish(float parameter) const
        {
            for (auto i = 0; i < count; ++i)
            {
                auto previous = 0;
                while (previous < i && (curves[i]->start_y != curves[previous]->start_y || curves[i]->end_y != curves[previous]->end_y))
                    ++previous;

                *weights[i] = previous < i ? *weights[previous] : curves[i]->evaluate(parameter);
            }
        }
    };

    Results results[size];
    int count = 0;

    void flush()
    {
        double parameter[size];
        // Midpoints are exact binary fractions. Freeze a lane on an exact hit.
        #if defined(__aarch64__) || defined(_M_ARM64)
        auto a = vld1q_f64(start); auto b = vld1q_f64(end); auto goal = vld1q_f64(target); auto t = vdupq_n_f64(.5); auto step = vdupq_n_f64(.25); for (int i = 0; i < curve_iterations; ++i)
        {
            auto u = vsubq_f64(vdupq_n_f64(1), t);
            auto square = vmulq_f64(t, t);
            auto first = vmulq_n_f64(vmulq_f64(vmulq_f64(a, vmulq_f64(u, u)), t), 3);
            auto second = vmulq_n_f64(vmulq_f64(vmulq_f64(b, u), square), 3);
            auto x = vaddq_f64(vaddq_f64(first, second), vmulq_n_f64(vmulq_f64(square, t), curve_maximum));
            t = vbslq_f64(vcltq_f64(x, goal), vaddq_f64(t, step), vbslq_f64(vcgtq_f64(x, goal), vsubq_f64(t, step), t));
            step = vmulq_n_f64(step, .5);
        } vst1q_f64(parameter, t);
        #else
        auto a = _mm256_loadu_pd(start);
        auto b = _mm256_loadu_pd(end);
        auto goal = _mm256_loadu_pd(target);
        auto t = _mm256_set1_pd(.5);
        auto step = _mm256_set1_pd(.25);
        for (auto i = 0; i < curve_iterations; ++i)
        {
            auto u = _mm256_sub_pd(_mm256_set1_pd(1), t);
            auto square = _mm256_mul_pd(t, t);
            auto first = _mm256_mul_pd(_mm256_mul_pd(_mm256_mul_pd(a, _mm256_mul_pd(u, u)), t), _mm256_set1_pd(3));
            auto second = _mm256_mul_pd(_mm256_mul_pd(_mm256_mul_pd(b, u), square), _mm256_set1_pd(3));
            auto x = _mm256_add_pd(_mm256_add_pd(first, second), _mm256_mul_pd(_mm256_mul_pd(square, t), _mm256_set1_pd(curve_maximum)));
            auto down = _mm256_and_pd(step, _mm256_cmp_pd(x, goal, _CMP_GT_OQ));
            auto up = _mm256_and_pd(step, _mm256_cmp_pd(x, goal, _CMP_LT_OQ));
            t = _mm256_add_pd(t, _mm256_sub_pd(up, down));
            step = _mm256_mul_pd(step, _mm256_set1_pd(.5));
        }
        _mm256_storeu_pd(parameter, t);
        #endif

        for (auto i = 0; i < size; ++i)
            results[i].publish(static_cast<float>(parameter[i]));

        count = 0;
    }

    void add(const Curve& curve, float fraction, float& weight)
    {
        if (curve.start_x == curve.start_y && curve.end_x == curve.end_y)
        {
            weight = fraction;
            return;
        }

        const double goal = static_cast<double>(fraction) * curve_maximum;
        int lane = count - 1;
        while (lane >= 0 && (target[lane] != goal || start[lane] != curve.start_x || end[lane] != curve.end_x || results[lane].count == Results::capacity))
            --lane;

        if (lane < 0)
        {
            if (count == size)
                flush();

            lane = count++;
            start[lane] = curve.start_x;
            end[lane] = curve.end_x;
            target[lane] = goal;
            results[lane].count = 0;
        }

        auto& group = results[lane];
        group.curves[group.count] = &curve;
        group.weights[group.count++] = &weight;
    }

    void finish()
    {
        if (count == size)
        {
            flush();
            return;
        }

        for (auto i = 0; i < count; ++i)
            results[i].publish(results[i].curves[0]->solve(target[i]));
    }
};

void sample_channels(Channel* channels, int count, float frame, float scale)
{
    struct Pending
    {
        const Pose* from;
        const Pose* to;
        Pose* output;
        Vector3 position;
        float rotation;
    };

    constexpr auto block = 32;
    Pending pending[block];
    for (auto base = 0; base < count; base += block)
    {
        CurveBatch batch;
        auto used = 0;
        for (int i = base; i < std::min(count, base + block); ++i)
        {
            auto& channel = channels[i];
            auto& track = channel.track;
            if (!track.count)
            {
                channel.pose = {};
                continue;
            }

            auto interval = track.locate_cached(frame);
            const Pose& from = track.keys[interval.start].sample.pose;
            if (interval.start == interval.end)
            {
                channel.pose = from.scene(scale);
                continue;
            }

            const auto& key = track.keys[interval.end].sample;
            Pending& item = pending[used++];
            item.from = &from;
            item.to = &key.pose;
            item.output = &channel.pose;
            item.position = Vector3();
            if (from.position.x != key.pose.position.x)
                batch.add(key.curves.x, interval.fraction, item.position.x);
            if (from.position.y != key.pose.position.y)
                batch.add(key.curves.y, interval.fraction, item.position.y);
            if (from.position.z != key.pose.position.z)
                batch.add(key.curves.z, interval.fraction, item.position.z);
            batch.add(key.curves.rotation, interval.fraction, item.rotation);
        }

        batch.finish();

        for (auto i = 0; i < used; ++i)
        {
            const Pending& item = pending[i];
            auto position = item.from->position + (item.to->position - item.from->position) * item.position;
            auto rotation = item.from->rotation.slerp(item.to->rotation, item.rotation);
            *item.output = Pose {position, rotation}.scene(scale);
        }
    }
}
