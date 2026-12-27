constexpr auto density = 0.32f;
constexpr auto stretch_compliance = .072000004f;
constexpr auto shear_compliance = .044f;
constexpr auto bend_compliance = 480.f;
constexpr auto seated_travel = .04f;
constexpr auto free_travel = 2.f;
constexpr auto stride_stiffness = .9f;

struct surface_particle
{
    Float3 rest;
    float freedom;
};

enum class surface_drape : int32_t
{
    normal = 0,
    seated = 3,
    pivot = 4,
    hanging = 5,
    stride = 6
};

struct surface_pattern
{
    const surface_particle* particles;
    const uint32* indices;
    int count;
    int index_count;
    bool waist_only = false;
    surface_drape drape = surface_drape::normal;
    surface_settings* prepared = nullptr;
};

float panel_depth(const surface_pattern& pattern)
{
    if (pattern.waist_only)
        return 0;

    float depth = 0;
    for (auto i = 0; i < pattern.count; ++i)
        depth = std::max(depth, -pattern.particles[i].rest.y);

    return depth;
}

JPH::Ref<surface_settings> build_surface(const surface_pattern& pattern, bool preview_seat)
{
    JPH::Ref<surface_settings> surface = new surface_settings();
    surface->mVertices.reserve(pattern.count);
    surface->mSkinnedConstraints.reserve(pattern.count);
    surface->mFaces.reserve(pattern.index_count / 3);
    surface->mInvBindMatrices.emplace_back(0, Mat44::sIdentity());
    // Use the folded pose as the travel reference while seated. Free cloth can fold back through twice its seam distance.
    float travel_scale = preview_seat ? seated_travel : free_travel;
    for (auto i = 0; i < pattern.count; ++i)
    {
        const surface_particle& particle = pattern.particles[i];
        surface->mVertices.emplace_back(particle.rest, Float3(0, 0, 0), 0);
        float travel = travel_scale * particle.freedom;
        surface->mSkinnedConstraints.emplace_back(i, travel, FLT_MAX, 0);
        surface->mSkinnedConstraints.back().mWeights[0] = surface_settings::SkinWeight(0, 1);
    }

    for (auto i = 0; i < pattern.index_count; i += 3)
    {
        const uint32* face = pattern.indices + i;
        surface->AddFace(surface_settings::Face(face[0], face[1], face[2]));
        Vec3 a(pattern.particles[face[0]].rest);
        Vec3 b(pattern.particles[face[1]].rest);
        Vec3 c(pattern.particles[face[2]].rest);
        float mass = (b - a).Cross(c - a).Length() * (density / 6);
        for (auto corner = 0; corner < 3; ++corner)
            surface->mVertices[face[corner]].mInvMass += mass;
    }

    for (auto i = 0; i < pattern.count; ++i)
    {
        float& mass = surface->mVertices[i].mInvMass;
        mass = pattern.particles[i].freedom > 0 && mass > 0 ? 1 / mass : 0;
    }

    return surface;
}

surface_settings::VertexAttributes material(bool folded, float blend)
{
    // The short, folded panels have no free skirt chains and otherwise behave like a rigid shell.
    constexpr auto folded_stretch = .012f;
    constexpr auto folded_shear = .04f;
    constexpr auto folded_bend = 600.f;
    surface_settings::VertexAttributes fabric(stretch_compliance, shear_compliance, bend_compliance);
    if (folded)
    {
        fabric = surface_settings::VertexAttributes(folded_stretch, folded_shear, folded_bend);
    }
    else if (blend > 0)
    {
        // DEVIATION: original long panels stretched and buckled on sharp turns. Resist bending more than stretching.
        constexpr auto stiffness_blend = .33f;
        constexpr auto bend_blend = .85f;
        constexpr auto stiff_stretch = .000003f;
        constexpr auto stiff_shear = .00004f;
        constexpr auto stiff_bend = 12.f;
        float exponent = blend * stiffness_blend;
        fabric = surface_settings::VertexAttributes(stretch_compliance * std::pow(stiff_stretch / stretch_compliance, exponent), shear_compliance * std::pow(stiff_shear / shear_compliance, exponent), bend_compliance * std::pow(stiff_bend / bend_compliance, blend * bend_blend));
    }

    return fabric;
}

float bend_scale(Vec3Arg start, Vec3Arg end, Vec3Arg left, Vec3Arg right)
{
    // A sliver has a much larger angular gradient than a broad fold.
    constexpr auto reference_altitude = 0.025f;
    Vec3 axis = (end - start).Normalized();
    float first = axis.Cross(left - start).LengthSq();
    float second = axis.Cross(right - start).LengthSq();
    float ratio = Square(reference_altitude) / std::max(1e-9f, std::min(first, second));

    return std::max(1.0f, ratio * ratio);
}

void constrain_surface(surface_settings& surface, const surface_pattern& pattern, float blend)
{
    auto fabric = material(pattern.waist_only, blend);
    surface.CreateConstraints(&fabric, 1, surface_settings::EBendType::Dihedral);
    const auto* rest = pattern.particles;
    for (auto& bend : surface.mDihedralBendConstraints)
    {
        const uint* ids = bend.mVertex;
        bend.mCompliance *= bend_scale(Vec3(rest[ids[0]].rest), Vec3(rest[ids[1]].rest), Vec3(rest[ids[2]].rest), Vec3(rest[ids[3]].rest));
    }

    surface.Optimize();
}

float panel_blend(float depth)
{
    constexpr auto short_depth = .34f;
    constexpr auto long_depth = .66f;

    return std::clamp((depth - short_depth) / (long_depth - short_depth), 0.f, 1.f);
}

JPH::Ref<surface_settings> free_surface(const surface_pattern& pattern, float blend)
{
    auto settings = build_surface(pattern, false);
    // A high knee can trap a soft pleat between the thighs. Keep the short panel's collisions and stiffen only its constraints.
    const bool stride = pattern.drape == surface_drape::stride && !pattern.waist_only && blend == 0;
    constrain_surface(*settings, pattern, stride ? stride_stiffness : blend);

    return settings;
}
