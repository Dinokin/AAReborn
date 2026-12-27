namespace
{
    enum class Encoding : int32_t
    {
        Quaternion = 0,
        Basis = 1,
        Euler = 2
    };

    struct Segment
    {
        int32_t frame;
        int32_t lower;
        int32_t upper;
    };

    struct Track
    {
        int32_t offset;
        int32_t count;
        Encoding encoding;
        int32_t dense;
        int32_t destination;
        Segment current;
        Segment incoming;
    };

    struct Key
    {
        int32_t frame;
        Vector3 first;
        Vector3 second;
        Vector3 third;
        Vector3 fourth;
    };

    struct Sampling
    {
        const uint8_t* bytes;
        Track* tracks;
        Transform3D* poses;
        int32_t count;
        float frame;
        float incoming;
        float weight;
    };

    static_assert(sizeof(Key) == 52 && sizeof(Track) == 44 && sizeof(Sampling) == 40);

    // XA keys follow variable-length names and are not necessarily aligned.
    int32_t key_frame(const uint8_t* keys, int index)
    {
        int32_t frame;
        std::memcpy(&frame, keys + index * sizeof(Key), sizeof(frame));
        return frame;
    }

    void locate(const uint8_t* keys, int last, int frame, Segment& segment)
    {
        if (segment.frame == frame)
            return;

        if (segment.upper == segment.lower + 1 && key_frame(keys, segment.lower) < frame && frame + 1 < key_frame(keys, segment.upper))
        {
            segment.frame = frame;
            return;
        }

        segment.frame = frame;
        auto low = 0;
        int high = last;
        while (low + 1 < high)
        {
            int middle = (low + high) / 2;
            int stamp = key_frame(keys, middle);
            if (stamp == frame)
            {
                low = middle;
                high = middle;
                break;
            }

            if (stamp > frame)
                high = middle;
            else
                low = middle;
        }

        segment.lower = key_frame(keys, high) == frame ? high : low;
        low = 0;
        high = last;
        while (low + 1 < high)
        {
            int middle = (low + high) / 2;
            if (key_frame(keys, middle) > frame + 1)
                high = middle;
            else
                low = middle;
        }

        segment.upper = key_frame(keys, low) == frame + 1 ? low : high;
    }

    Quaternion rotation(const Key& key)
    {
        return Quaternion(key.first.x, key.first.y, key.first.z, key.second.x).normalized();
    }

    void locate_track(const uint8_t* keys, const Track& track, float frame, Segment& segment)
    {
        int last = track.count - 1;
        // Sparse selection probes the following integer frame even during extrapolation.
        constexpr int last_probe = INT32_MAX - 1;
        int whole = frame >= static_cast<float>(INT32_MAX) ? last_probe : static_cast<int>(frame);
        if (track.dense)
        {
            segment.lower = std::clamp(whole, 0, last);
            segment.upper = std::clamp(whole + 1, 0, last);
        }
        else
        {
            locate(keys, last, whole, segment);
        }
    }

    Transform3D evaluate(const uint8_t* keys, const Track& track, float frame, Segment& segment)
    {
        locate_track(keys, track, frame, segment);
        Key from;
        Key to;
        std::memcpy(&from, keys + segment.lower * sizeof(Key), sizeof(Key));
        std::memcpy(&to, keys + segment.upper * sizeof(Key), sizeof(Key));
        float blend = from.frame == to.frame ? 0 : (frame - from.frame) / (static_cast<float>(to.frame) - from.frame);

        switch (track.encoding)
        {
            case Encoding::Basis:
            {
                Transform3D start(Basis(from.first, from.second, from.third), Vector3());
                Transform3D end(Basis(to.first, to.second, to.third), Vector3());
                return start.interpolate_with(end, blend);
            }
            case Encoding::Euler:
            {
                Vector3 position = from.first.lerp(to.first, blend);
                Vector3 angles = from.second.lerp(to.second, blend);
                Vector3 scale = from.third.lerp(to.third, blend);
                Vector3 pivot = from.fourth.lerp(to.fourth, blend);
                Basis basis = Basis::from_euler(angles, EulerOrder::ZYX).scaled_local(scale);
                return Transform3D(basis, position + pivot - basis.xform(pivot));
            }
            case Encoding::Quaternion: default:
            {
                Quaternion orientation = rotation(from).slerp(rotation(to), blend).normalized();
                return Transform3D(Basis(orientation).scaled_local(from.fourth.lerp(to.fourth, blend)), from.third.lerp(to.third, blend));
            }
        }
    }

    enum class PoseResult : int
    {
        missing,
        sample,
        fallback
    };

    struct InitialTrack
    {
        int offset, count;
        Transform3D pose;
        PoseResult result;
    };

    static_assert(sizeof(InitialTrack) == 60);

    Transform3D initial_transform(const uint8_t* keys, int index)
    {
        Key key;
        std::memcpy(&key, keys + index * sizeof(Key), sizeof(Key));
        return Transform3D(Basis(rotation(key)).scaled_local(key.fourth), key.third);
    }

    void initial_pose(const uint8_t* bytes, InitialTrack* tracks, int count, float frame)
    {
        for (auto i = 0; i < count; ++i)
        {
            auto& track = tracks[i];
            const auto* keys = bytes + track.offset;
            int previous = -1;
            track.result = PoseResult::missing;
            for (auto j = 0; j < track.count; ++j)
            {
                const int current = key_frame(keys, j);
                if (current < frame)
                {
                    previous = current;
                    continue;
                }

                track.pose = initial_transform(keys, j);
                if (previous >= 0)
                    track.pose = initial_transform(keys, j - 1).interpolate_with(track.pose, (frame - previous) / (current - previous));

                track.result = PoseResult::sample;
                break;
            }

            if (track.result == PoseResult::missing && previous >= 0)
            {
                track.pose = initial_transform(keys, track.count - 1);
                track.result = PoseResult::fallback;
            }
        }
    }

    int bind_motion(const Sampling* request)
    {
        auto active = 0;
        for (auto i = 0; i < request->count; ++i)
        {
            auto track = request->tracks[i];
            const auto* keys = request->bytes + track.offset;
            track.current = track.incoming = {-1, 0, 0};
            if (track.count == 1)
            {
                track.dense = 1;
                request->poses[i] = evaluate(keys, track, 0, track.current);
                continue;
            }

            int32_t last;
            std::memcpy(&last, keys + (track.count - 1) * sizeof(Key), sizeof(last));
            track.dense = last < track.count;
            track.destination = i;
            request->tracks[active++] = track;
        }

        // Each track writes its original destination, so mixed encodings can share full packets.
        if (active >= static_cast<int>(simd::width))
            std::partition(request->tracks, request->tracks + active, [](const Track& track)
            {
                return track.encoding == Encoding::Quaternion;
            });

        return active;
    }

    void sample_quaternions(const Sampling& request, Track* tracks, bool incoming, Transform3D* output)
    {
        simd::pose_packet packet;
        float frame = incoming ? request.incoming : request.frame;

        for (unsigned i = 0; i < simd::width; ++i)
        {
            Track& track = tracks[i];
            Segment& segment = incoming ? track.incoming : track.current;
            const uint8_t* keys = request.bytes + track.offset;
            locate_track(keys, track, frame, segment);
            Key from, to;
            std::memcpy(&from, keys + segment.lower * sizeof(Key), sizeof(Key));
            std::memcpy(&to, keys + segment.upper * sizeof(Key), sizeof(Key));
            packet.weights.values[i] = from.frame == to.frame ? 0 : (frame - from.frame) / (static_cast<float>(to.frame) - from.frame);
            packet.first.set(i, Quaternion(from.first.x, from.first.y, from.first.z, from.second.x), from.third, from.fourth);
            packet.last.set(i, Quaternion(to.first.x, to.first.y, to.first.z, to.second.x), to.third, to.fourth);
        }

        packet.evaluate<true>(output);
    }

    void sample(const Sampling* request, const Scatter* output)
    {
        auto index = 0;
        while (index < request->count)
        {
            int end = index;
            while (end < request->count && request->tracks[end].encoding == Encoding::Quaternion)
                ++end;

            for (; end - index >= static_cast<int>(simd::width); index += simd::width)
            {
                Track* tracks = request->tracks + index;
                Transform3D poses[simd::width];
                sample_quaternions(*request, tracks, false, poses);

                if (request->incoming >= 0)
                {
                    Transform3D incoming[simd::width];
                    sample_quaternions(*request, tracks, true, incoming);

                    simd::pose_packet::crossfade(poses, incoming, request->weight);
                }

                for (unsigned slot = 0; slot < simd::width; ++slot)
                    request->poses[tracks[slot].destination] = poses[slot];
            }

            if (end < request->count)
                ++end;

            for (; index < end; ++index)
            {
                Track& track = request->tracks[index];
                const uint8_t* keys = request->bytes + track.offset;
                Transform3D pose = evaluate(keys, track, request->frame, track.current);

                if (request->incoming >= 0)
                    pose = pose.interpolate_with(evaluate(keys, track, request->incoming, track.incoming), request->weight);

                request->poses[track.destination] = pose;
            }
        }

        if (output)
            scatter(*output, request->poses);
    }
}
