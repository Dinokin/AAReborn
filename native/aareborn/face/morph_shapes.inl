enum class Side : int
{
    both,
    left,
    right
};

struct ShapeMesh
{
    Vector3 *positions, *normals;
    const Vector3 *first, *last, *first_normals, *last_normals;
    int count;
    float amount;
};

struct Mapping
{
    const uint16_t *vertices, *indices;
    const int* owners;
    const Vector3* fitted;
    int count, limit, channel;
    Side side;
};

static_assert(sizeof(ShapeMesh) == 56 && sizeof(Mapping) == 48);

bool includes(Side side, const Vector3* fitted, int vertex)
{
    return side == Side::both || (fitted[vertex].x >= 0) == (side == Side::left);
}

void interpolate_shape(const ShapeMesh& mesh, const Mapping& mapping)
{
    for (auto i = 0; i < mapping.count; ++i)
    {
        const int vertex = mapping.vertices[i];
        const int index = mapping.indices[i];
        if (vertex >= mesh.count || index >= mapping.limit || mapping.owners[vertex] != mapping.channel || !includes(mapping.side, mapping.fitted, vertex))
            continue;

        mesh.positions[vertex] = mesh.first == mesh.last ? mesh.first[index] : mesh.first[index].lerp(mesh.last[index], mesh.amount);
        if (mesh.normals)
            mesh.normals[vertex] = mesh.first_normals[index].lerp(mesh.last_normals[index], mesh.amount).normalized();
    }
}

struct shape_packet
{
    simd::lane chunks[3];

    static shape_packet side_mask(const Vector3* fitted, Side side)
    {
        using namespace simd;
        #if defined(__aarch64__) || defined(_M_ARM64)
        lane x = vld3q_f32(&fitted->x).val[0];
        #else
        lane x = _mm256_setr_ps(fitted[0].x, fitted[1].x, fitted[2].x, fitted[3].x, fitted[4].x, fitted[5].x, fitted[6].x, fitted[7].x);
        #endif
        lane active = greater_equal(x, zero_lane());
        if (side == Side::right)
            active = flip_bits(active, equal(zero_lane(), zero_lane()));

        // Replicate each vertex decision across its contiguous XYZ components.
        #if defined(__aarch64__) || defined(_M_ARM64)
        shape_packet mask; float32x4x3_t axes = {{active, active, active}}; vst3q_f32(reinterpret_cast<float*>(mask.chunks), axes); return mask;
        #else
        return {{_mm256_permutevar8x32_ps(active, _mm256_setr_epi32(0, 0, 0, 1, 1, 1, 2, 2)), _mm256_permutevar8x32_ps(active, _mm256_setr_epi32(2, 3, 3, 3, 4, 4, 4, 5)), _mm256_permutevar8x32_ps(active, _mm256_setr_epi32(5, 5, 6, 6, 6, 7, 7, 7))}};
        #endif
    }

    static bool any_changed(simd::lane mask)
    {
        using namespace simd;
        return !all_lanes(flip_bits(mask, equal(zero_lane(), zero_lane())));
    }

    template <bool both>
    static simd::lane apply(const Vector3* first, const Vector3* last, Vector3* output, const shape_packet& mask)
    {
        using namespace simd;
        shape_packet neutral, sampled;
        std::memcpy(neutral.chunks, first, sizeof(neutral));
        std::memcpy(sampled.chunks, last, sizeof(sampled));
        lane changed = zero_lane();
        for (auto chunk = 0; chunk < 3; ++chunk)
        {
            auto same = equal(neutral.chunks[chunk], sampled.chunks[chunk]);
            if constexpr (both)
            {
                changed = either(changed, flip_bits(same, equal(zero_lane(), zero_lane())));
            }
            else
            {
                changed = either(changed, clear_bits(same, mask.chunks[chunk]));
                sampled.chunks[chunk] = select(mask.chunks[chunk], sampled.chunks[chunk], neutral.chunks[chunk]);
            }
        }

        if (!both || output != last)
            std::memcpy(output, sampled.chunks, sizeof(sampled));

        return changed;
    }
};

static_assert(sizeof(shape_packet) == sizeof(Vector3) * simd::width);

template <bool both>
int compose_endpoint(const ShapeMesh& mesh, const Vector3* fitted, Side side)
{
    using namespace simd;
    lane changes = zero_lane();
    auto i = 0;
    for (; i <= mesh.count - static_cast<int>(width); i += width)
    {
        shape_packet mask {};
        if constexpr (!both)
            mask = shape_packet::side_mask(fitted + i, side);

        changes = either(changes, shape_packet::apply<both>(mesh.first + i, mesh.last + i, mesh.positions + i, mask));
        changes = either(changes, shape_packet::apply<both>(mesh.first_normals + i, mesh.last_normals + i, mesh.normals + i, mask));

        if (both && mesh.positions == mesh.last && mesh.normals == mesh.last_normals && shape_packet::any_changed(changes))
            return true;
    }

    bool changed = shape_packet::any_changed(changes);
    for (; i < mesh.count; ++i)
    {
        const bool active = both || includes(side, fitted, i);
        mesh.positions[i] = active ? mesh.last[i] : mesh.first[i];
        mesh.normals[i] = active ? mesh.last_normals[i] : mesh.first_normals[i];
        changed |= active && (mesh.positions[i] != mesh.first[i] || mesh.normals[i] != mesh.first_normals[i]);
    }

    return changed;
}

int compose_shape(const ShapeMesh& mesh, const Vector3* fitted, Side side)
{
    if (mesh.amount == 0)
    {
        if (mesh.positions != mesh.first)
            std::copy_n(mesh.first, mesh.count, mesh.positions);
        if (mesh.normals != mesh.first_normals)
            std::copy_n(mesh.first_normals, mesh.count, mesh.normals);

        return false;
    }

    if (mesh.amount == 1)
        return side == Side::both ? compose_endpoint<true>(mesh, fitted, side) : compose_endpoint<false>(mesh, fitted, side);

    auto changed = false;
    for (auto i = 0; i < mesh.count; ++i)
    {
        if (!includes(side, fitted, i))
        {
            mesh.positions[i] = mesh.first[i];
            mesh.normals[i] = mesh.first_normals[i];
            continue;
        }

        mesh.positions[i] = mesh.first[i].lerp(mesh.last[i], mesh.amount);
        mesh.normals[i] = mesh.first_normals[i].lerp(mesh.last_normals[i], mesh.amount).normalized();
        changed |= mesh.positions[i] != mesh.first[i] || mesh.normals[i] != mesh.first_normals[i];
    }

    return changed;
}


struct AdjustmentBasis
{
    const Vector3 *positions, *normals;
    Side side;
    int corner, measure_lips;
};

struct AdjustmentResult
{
    int changed;
    LipGap lips;
};

static_assert(sizeof(AdjustmentBasis) == 32 && sizeof(AdjustmentResult) == 16);

// Normalized shapes are absolute. Transfer only the XA displacement onto the active mesh basis.
AdjustmentResult adjustment_shape(const ShapeMesh& mesh, const AdjustmentBasis& basis)
{
    AdjustmentResult result {};
    float lowest = 0;
    float highest = 0;
    for (auto i = 0; i < mesh.count; ++i)
    {
        mesh.positions[i] = basis.positions[i];
        mesh.normals[i] = basis.normals[i];
        if (!includes(basis.side, mesh.first, i))
            continue;

        auto offset = mesh.last[i] - mesh.first[i];
        if (basis.measure_lips)
        {
            // All expression meshes for this surface share the same XA vertex indices.
            if (i == 0 || offset.y < lowest)
            {
                lowest = offset.y;
                result.lips.lower = i;
            }
            if (i == 0 || offset.y > highest)
            {
                highest = offset.y;
                result.lips.upper = i;
            }
        }

        if (basis.corner)
        {
            // Fade the smile into the centre seam and keep the existing vowel and jaw opening.
            constexpr auto corner_distance = .12f;
            constexpr auto corner_lift = .03f;
            const float influence = Math::smoothstep(0.f, corner_distance, Math::abs(mesh.first[i].x));
            offset = Vector3(0, std::clamp(offset.y, -corner_lift, corner_lift) * influence, 0);
        }
        if (offset == Vector3())
            continue;

        result.changed = 1;
        mesh.positions[i] += offset;
        if (!basis.corner)
            mesh.normals[i] = (basis.normals[i] + (mesh.last_normals[i] - mesh.first_normals[i])).normalized();
    }

    if (highest - lowest > CMP_EPSILON)
        result.lips.inverse_range = 1.f / (highest - lowest);

    return result;
}
