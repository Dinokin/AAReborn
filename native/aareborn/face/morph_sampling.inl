Vector3 read_vector(const Vector3* samples, int index)
{
    // Packed XA keys may begin at an unaligned byte offset.
    Vector3 point;
    std::memcpy(&point, reinterpret_cast<const uint8_t*>(samples) + index * sizeof(Vector3), sizeof(point));
    return point;
}

template <class Target>
void write_vertices(Target* target, const Mapping& mapping, const ShapeMesh& mesh)
{
    for (auto i = 0; i < mapping.count; ++i)
    {
        const int vertex = mapping.vertices[i];
        const int index = mapping.indices[i];
        if (vertex >= mesh.count || index >= mapping.limit)
            continue;

        const auto position = read_vector(mesh.first, index);
        target[vertex].position = mesh.first == mesh.last ? position : position.lerp(read_vector(mesh.last, index), mesh.amount);
        if (mesh.first_normals)
        {
            const auto normal = read_vector(mesh.first_normals, index);
            target[vertex].normal = mesh.first_normals == mesh.last_normals ? normal : normal.lerp(read_vector(mesh.last_normals, index), mesh.amount);
        }
    }
}

void sample_times(float* times, float maximum, float minimum, const Vector2* cycle)
{
    auto count = 0;
    if (cycle)
    {
        times[count++] = cycle->x;
        times[count++] = cycle->x + cycle->y * .5f;
        times[count++] = cycle->x + cycle->y;
    }
    else
    {
        const float range = std::min(maximum, openness_cap) - minimum;
        times[count++] = 0;
        times[count++] = maximum_openness;
        if (range != 0)
            for (auto i = 1; i < samples - 1; ++i)
            {
                const float time = (i - minimum) * maximum_openness / range;
                if (time > 0 && time < maximum_openness)
                    times[count++] = time;
            }

        std::sort(times, times + count);
        count = static_cast<int>(std::unique(times, times + count) - times);
    }

    while (count < samples)
    {
        auto largest = 0;
        for (auto i = 1; i < count - 1; ++i)
        {
            if (times[i + 1] - times[i] > times[largest + 1] - times[largest])
                largest = i;
        }

        const float midpoint = (times[largest] + times[largest + 1]) * .5f;
        std::move_backward(times + largest + 1, times + count, times + count + 1);
        times[largest + 1] = midpoint;
        ++count;
    }
}


void select_key(const int* times, int count, float time, Key* selection)
{
    for (auto i = 0; i + 1 < count; ++i)
    {
        if (time >= times[i] && time <= times[i + 1])
        {
            *selection = {i, i + 1, (time - times[i]) / (times[i + 1] - times[i])};
            return;
        }
    }

    const int index = time >= times[count - 1] ? count - 1 : 0;
    *selection = {index, index, 0};
}


enum class ExpressionMode : int
{
    current = 0,
    previous = 1,
    baked = 2,
    palette = 3,
    timed = 4
};

enum class MorphChannel : int
{
    none = -1,
    eyes = 0,
    mouth = 1,
    brows = 2
};

struct ExpressionSource
{
    int eyes, previous_eyes, mouth, previous_mouth, brow, previous_brow, style;
    float eye_limit, mouth_limit, mouth_minimum, start;
    float cycle;
};

struct ChannelExpression
{
    int current, previous;
    float maximum, minimum;
};

struct ExpressionSelection
{
    ChannelExpression eyes, mouth, brows;
};

struct ExpressionRequest
{
    ChannelExpression channel;
    float openness;
    ExpressionMode mode;
    MorphChannel kind;
    int style;
};

static_assert(sizeof(ExpressionRequest) == 32 && sizeof(ExpressionSource) == 48 && sizeof(ExpressionSelection) == 48);
constexpr auto brows_per_style = 7;

void select_channels(const ExpressionSource& source, ExpressionSelection& selection, float* eyes, float* mouth_times)
{
    if (eyes)
        sample_times(eyes, source.eye_limit, 0, nullptr);
    if (mouth_times)
    {
        const Vector2 cycle(source.start, source.cycle);
        sample_times(mouth_times, source.mouth_limit, source.mouth_minimum, source.cycle ? &cycle : nullptr);
    }

    const int brow = source.style * brows_per_style;
    selection.eyes = {source.eyes, source.previous_eyes < 0 ? source.eyes : source.previous_eyes, source.eye_limit, 0};
    selection.brows = {brow + source.brow, brow + (source.previous_brow < 0 ? source.brow : source.previous_brow), source.eye_limit, 0};
    selection.mouth = source.cycle ? ChannelExpression {0, 0, source.start, 0} : ChannelExpression {source.mouth, source.previous_mouth < 0 ? source.mouth : source.previous_mouth, source.mouth_limit, source.mouth_minimum};
}

Key expression_block(const int* times, int count, int expression, float openness)
{
    const auto* first = std::lower_bound(times, times + count, expression, [](int time, int index)
    {
        return time / samples < index;
    });
    if (first == times + count || *first / samples != expression)
        return {-1, -1, 0};

    const auto* last = first + 1;
    while (last < times + count && *last / samples == expression)
        ++last;

    Key key;
    select_key(first, static_cast<int>(last - first), static_cast<float>(expression) * samples + openness, &key);
    key.first += static_cast<int>(first - times);
    key.last += static_cast<int>(first - times);

    return key;
}

void resolve_expression(const int* times, int count, const ExpressionRequest& request, Key& result)
{
    if (!count)
    {
        result = {-1, -1, 0};
        return;
    }

    const auto& channel = request.channel;
    const int neutral = request.kind == MorphChannel::brows ? request.style * brows_per_style : 0;
    float position = request.openness;
    switch (request.mode)
    {
        case ExpressionMode::timed:
            select_key(times, count, position, &result);
            return;
        case ExpressionMode::palette:
            result = expression_block(times, count, neutral + channel.current, coordinate(position, maximum_openness, 0));
            return;
        case ExpressionMode::baked:
            position = coordinate(position, channel.maximum, channel.minimum);
            break;
        case ExpressionMode::current:
        case ExpressionMode::previous:
            break;
    }

    result = expression_block(times, count, channel.current, position);
    if (result.first < 0)
    {
        if (request.mode == ExpressionMode::baked)
            position = request.kind == MorphChannel::mouth ? 0 : coordinate(maximum_openness, maximum_openness, 0);

        result = expression_block(times, count, neutral, position);
    }

    if (request.mode != ExpressionMode::previous || result.first < 0 || channel.current == channel.previous)
        return;

    // The previous pair shares the current expression's interpolation fraction.
    const Key old = expression_block(times, count, channel.previous, position);
    if (old.first >= 0)
    {
        result.first = old.first;
        result.last = old.last;
    }
}

struct MorphSource
{
    const Vector3* positions;
    int count;
};

struct ChannelSampling
{
    const int* times;
    const MorphSource* keys;
    const float* openness;
    ExpressionRequest request;
    int count, first, length;
};

static_assert(sizeof(MorphSource) == 16 && sizeof(ChannelSampling) == 72);

void sample_channel(const ChannelSampling& channel, Key* selection, ShapeMesh* target, Mapping* mapping)
{
    for (auto i = 0; i < channel.length; ++i)
    {
        const int index = channel.first + i;
        Key key {index, index, 0};
        if (channel.times)
        {
            auto request = channel.request;
            if (channel.openness)
            {
                const float openness = channel.openness[index % samples];
                if (request.mode == ExpressionMode::timed)
                {
                    request.openness = openness;
                }
                else
                {
                    request.mode = index < samples ? ExpressionMode::previous : ExpressionMode::current;
                    request.openness = coordinate(openness, request.channel.maximum, request.channel.minimum);
                }
            }

            resolve_expression(channel.times, channel.count, request, key);
        }

        if (selection)
        {
            selection[i] = key;
            continue;
        }
        if (key.first < 0)
            continue;

        const auto& lower = channel.keys[key.first];
        const auto& upper = channel.keys[key.last];
        mapping->limit = std::min(lower.count, upper.count);
        if (!mapping->limit)
            continue;

        auto mesh = *target;
        mesh.positions += i * mesh.count;
        if (mesh.normals)
            mesh.normals += i * mesh.count;
        mesh.first = lower.positions;
        mesh.last = upper.positions;
        mesh.first_normals = lower.positions + lower.count;
        mesh.last_normals = upper.positions + upper.count;
        mesh.amount = key.fraction;
        interpolate_shape(mesh, *mapping);
    }
}

struct VertexSeries
{
    MorphVertex* output;
    int count, normals;
};

void sample_vertices(const ChannelSampling& channel, Mapping& mapping, const VertexSeries& series)
{
    const bool mouth_track = channel.request.kind == MorphChannel::mouth;
    for (auto i = 0; i < channel.length; ++i)
    {
        const int index = channel.first + i;
        auto request = channel.request;
        if (mouth_track)
            request.openness = index < samples ? 0.f : channel.openness[index - samples];
        else
            request.openness = index < samples ? channel.openness[index] : maximum_openness;

        Key key;
        resolve_expression(channel.times, channel.count, request, key);
        if (key.first < 0)
            continue;

        const auto& lower = channel.keys[key.first];
        const auto& upper = channel.keys[key.last];
        mapping.limit = std::min(lower.count, upper.count);
        if (!mapping.limit)
            continue;

        ShapeMesh mesh {};
        mesh.count = series.count;
        mesh.first = lower.positions;
        mesh.last = upper.positions;
        mesh.first_normals = series.normals ? lower.positions + lower.count : nullptr;
        mesh.last_normals = upper.positions + upper.count;
        mesh.amount = key.fraction;
        write_vertices(series.output + i * series.count, mapping, mesh);
    }
}

enum class AppearanceMode : int
{
    timed = 1,
    eyes = 3,
    alternate = 4,
    mouth = 5,
    brows = 6
};

struct Appearance
{
    AppearanceMode mode;
    int style, eyes, mouth, brow;
    float eye_opening, eye_limit, mouth_opening, mouth_limit, mouth_minimum;
};

struct AppearanceKey
{
    int time, available;
};

struct AppearanceSelection
{
    int first = -1, last = -1;
    float blend = 0;
    int closed = -1;
    float eye_coordinate = 0;
};

static_assert(sizeof(Appearance) == 40 && sizeof(AppearanceSelection) == 20);

void select_appearance(const AppearanceKey* keys, int count, const Appearance& source, AppearanceSelection& result)
{
    result = {};
    if (!count)
        return;

    const float eyes = coordinate(source.eye_opening, source.eye_limit, 0);
    int neutral;
    float time;
    switch (source.mode)
    {
        case AppearanceMode::eyes:
        case AppearanceMode::alternate:
            neutral = samples - 1;
            time = source.eyes * samples + eyes;
            break;
        case AppearanceMode::mouth:
            neutral = 0;
            time = source.mouth * samples + coordinate(source.mouth_opening, source.mouth_limit, source.mouth_minimum);
            break;
        case AppearanceMode::brows:
            neutral = source.style * brows_per_style * samples + samples - 1;
            time = (source.style * brows_per_style + source.brow) * samples + eyes;
            break;
        case AppearanceMode::timed: default:
            return;
    }

    const auto block = static_cast<int>(std::floor(time / samples));
    const int closed = source.eyes * samples;
    int first = -1, last = -1, fallback = -1;
    const bool blink = source.mode == AppearanceMode::eyes || source.mode == AppearanceMode::alternate;
    for (auto i = 0; i < count; ++i)
    {
        const auto& key = keys[i];
        if (key.time == neutral && key.available)
            fallback = key.time;

        if (blink && (key.time == 0 || key.time == closed))
            result.closed = key.available ? key.time : -1;

        if (key.time / samples != block)
            continue;

        if (first < 0)
            first = i;

        last = i;
    }

    if (first < 0)
    {
        result.first = result.last = fallback;
        return;
    }

    for (int i = first; i < last; ++i)
    {
        if (time < keys[i].time || time > keys[i + 1].time || !keys[i].available || !keys[i + 1].available)
            continue;

        result.first = keys[i].time;
        result.last = keys[i + 1].time;
        result.blend = (time - result.first) / (result.last - result.first);
        result.eye_coordinate = eyes;

        return;
    }

    const auto& endpoint = keys[time <= keys[first].time ? first : last];
    if (endpoint.available)
        result.first = result.last = endpoint.time;
}
