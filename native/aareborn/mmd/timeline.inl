Vector3 operator*(const Transform3D& transform, const Vector3& point)
{
    return transform.xform(point);
}

Vector3 operator*(const Basis& basis, const Vector3& point)
{
    return basis.xform(point);
}

Vector3 operator*(const Quaternion& rotation, const Vector3& point)
{
    return rotation.xform(point);
}

struct Pose
{
    Vector3 position;
    Quaternion rotation;

    Transform3D around(Vector3 pivot) const
    {
        return Transform3D(Basis(rotation), position + pivot - rotation * pivot);
    }

    Pose operator*(const Pose& child) const
    {
        return {position + rotation * child.position, rotation * child.rotation};
    }

    Pose scene(float scale) const
    {
        return {Vector3(position.x, position.y, -position.z) * scale, Quaternion(-rotation.x, -rotation.y, rotation.z, rotation.w)};
    }
};

struct CameraPose
{
    Vector3 target, rotation;
    float distance, fov;
    bool perspective;
};

constexpr float curve_maximum = 127;
constexpr auto curve_iterations = 18;

struct Curve
{
    uint8_t start_x, start_y, end_x, end_y;

    float solve(double target) const
    {
        double low = 0;
        double high = 1;

        for (auto iteration = 0; iteration < curve_iterations; ++iteration)
        {
            double parameter = (low + high) * 0.5;
            double x = Math::bezier_interpolate(0.0, start_x, end_x, static_cast<double>(curve_maximum), parameter);

            if (x == target)
                return static_cast<float>(parameter);

            if (x < target)
                low = parameter;
            else
                high = parameter;
        }

        return static_cast<float>((low + high) * 0.5);
    }

    float evaluate(float parameter) const
    {
        return Math::bezier_interpolate(0.f, start_y, end_y, curve_maximum, parameter) / curve_maximum;
    }

    float map(float fraction) const
    {
        if (start_x == start_y && end_x == end_y)
            return fraction;

        return evaluate(solve(static_cast<double>(fraction) * curve_maximum));
    }

    float interpolate(float from, float to, float fraction) const
    {
        return from == to ? from : Math::lerp(from, to, map(fraction));
    }
};

struct Curves
{
    Curve x, y, z, rotation;

    Vector3 position(Vector3 from, Vector3 to, float fraction) const
    {
        return Vector3(x.interpolate(from.x, to.x, fraction), y.interpolate(from.y, to.y, fraction), z.interpolate(from.z, to.z, fraction));
    }
};

struct BoneKey
{
    Pose pose;
    Curves curves;
};

struct CameraKey
{
    CameraPose pose;
    Curves curves;
    Curve distance, fov;
};

template <typename T>
struct Key
{
    int frame;
    T sample;
};

static_assert(sizeof(Key<BoneKey>) == 48 && sizeof(Key<CameraKey>) == 64 && sizeof(Key<bool>) == 8 && sizeof(Key<float>) == 8);

struct Interval
{
    int start, end;
    float fraction;
};

template <typename T>
struct Timeline
{
    const Key<T>* keys;
    int count;

    int cursor;

    Interval locate_cached(double frame)
    {
        if (keys[cursor].frame <= frame)
        {
            if (cursor + 1 == count || keys[cursor + 1].frame > frame)
                return interval(frame, cursor);

            if (cursor + 2 == count || keys[cursor + 2].frame > frame)
            {
                ++cursor;
                return interval(frame, cursor);
            }
        }

        const auto result = locate(frame);
        cursor = result.start;

        return result;
    }

    int previous(double frame) const
    {
        auto low = 0;
        int high = count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (keys[middle].frame <= frame)
                low = middle + 1;
            else
                high = middle;
        }

        return low - 1;
    }

    Interval locate(double frame) const
    {
        return interval(frame, previous(frame));
    }

    Interval interval(double frame, int start) const
    {
        if (start < 0)
            return {0, 0, 0};

        int first = keys[start].frame;
        if (start == count - 1 || first == frame)
            return {start, start, 0};

        return {start, start + 1, static_cast<float>((frame - first) / (keys[start + 1].frame - first))};
    }
};

Pose sample(const Timeline<BoneKey>& track, float frame)
{
    if (!track.count)
        return {};

    auto [start, end, fraction] = track.locate(frame);
    const Pose& from = track.keys[start].sample.pose;
    if (start == end)
        return from;

    const BoneKey& to = track.keys[end].sample;

    return {to.curves.position(from.position, to.pose.position, fraction), from.rotation.slerp(to.pose.rotation, to.curves.rotation.map(fraction))};
}

float morph(const Timeline<float>& track, Interval interval)
{
    return Math::lerp(track.keys[interval.start].sample, track.keys[interval.end].sample, interval.fraction);
}

template <typename T>
bool matches_keys(const Timeline<T>& keys, const Timeline<T>& other)
{
    int previous = -1;
    for (auto i = 0; i < keys.count; ++i)
    {
        const auto& key = keys.keys[i];
        const double frame = static_cast<float>(key.frame);
        while (previous + 1 < other.count && other.keys[previous + 1].frame <= frame)
            ++previous;

        if constexpr (std::is_same_v<T, float>)
        {
            // Match GodotSharp Mathf.IsEqualApprox, whose epsilon differs from native CMP_EPSILON.
            constexpr auto epsilon = 1e-6f;
            const float sample = morph(other, other.interval(frame, previous));
            if (key.sample != sample && !(std::abs(key.sample - sample) < std::max(epsilon, epsilon * std::abs(key.sample))))
                return false;
        }
        else if (key.sample != (previous < 0 || other.keys[previous].sample))
        {
            return false;
        }
    }

    return true;
}

template <typename T>
int same_track(const Timeline<T>& left, const Timeline<T>& right)
{
    if (!left.count || !right.count)
        return left.count == right.count;

    return matches_keys(left, right) && matches_keys(right, left);
}

struct Switches
{
    const int* changes;
    int count;

    float weight(float frame) const
    {
        if (!changes)
            return 1.f;

        constexpr auto handoff = 3.f;
        constexpr float infinity = std::numeric_limits<float>::infinity();
        const int* first = changes + 1;
        const int* next = std::upper_bound(first, first + count, static_cast<double>(frame));
        if (static_cast<bool>(changes[0]) == ((next - first) % 2 == 0))
            return 1.f;

        float since = next > first ? frame - next[-1] : infinity;
        float until = next < first + count ? *next - frame : infinity;
        float width = std::min(handoff, (since + until) * 0.5f);

        return 1.f - Math::smoothstep(0.f, width, std::min(since, until));
    }
};
