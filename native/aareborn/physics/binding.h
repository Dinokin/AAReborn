#pragma once
enum class simulation_part : int32_t
{
    body = 0,
    garment = 1,
    hair = 2,
    liquid = 4
};

enum class change_action : int32_t
{
    run = 0,
    suspend = 1,
    reset = 2,
    release = 3,
    invalidate = 4,
    prime = 5
};

struct binding_input
{
    uint64_t rig;
    void* payload;
    int32_t size;
    int32_t operation;
    simulation_part part;
};

struct simulation_change
{
    simulation_part part;
    change_action action;
};

struct simulation_modes
{
    bool running[3] = {true, true, true};
    bool prime = false;

    void apply(const simulation_change& change)
    {
        switch (change.action)
        {
            case change_action::run:
            case change_action::suspend:
                running[static_cast<int>(change.part)] = change.action == change_action::run;
                break;
            case change_action::prime:
                prime = true;
                break;
            case change_action::release:
            case change_action::reset:
            case change_action::invalidate:
                break;
        }
    }
};

static_assert(sizeof(binding_input) == 32 && offsetof(binding_input, part) == 24);
static_assert(sizeof(simulation_change) == 8);

struct simulation_frame
{
    handle actor;
    uint64_t rig;
    Transform3D world;
    double seconds;
    uint64_t frame;
    Vector3 stage_point, stage_normal, wind;
};

struct joint_offset
{
    int32_t index;
    Vector3 offset;
};

struct pose_output
{
    uint64_t rig;
    joint_offset* joints;
    int32_t capacity;
};

static_assert(sizeof(simulation_frame) == 120 && offsetof(simulation_frame, seconds) == 64);
static_assert(sizeof(joint_offset) == 16 && sizeof(pose_output) == 24 && offsetof(pose_output, capacity) == 16);

Vector3 vector3(const Float3& point) { return {point.x, point.y, point.z}; }

Float3 float3(const Vector3& point) { return {point.x, point.y, point.z}; }

struct fit_surface
{
    ::Array arrays;
    PackedVector3Array vertices, normals;
    PackedFloat32Array weights, tangents;
    PackedInt32Array bones, indices;
    int stride = 0;

    bool read(const Mesh& mesh, int surface, int bind_count)
    {
        arrays = mesh.surface_get_arrays(surface);
        if (arrays.size() < Mesh::ARRAY_MAX)
            return false;

        vertices = arrays[Mesh::ARRAY_VERTEX];
        normals = arrays[Mesh::ARRAY_NORMAL];
        weights = arrays[Mesh::ARRAY_WEIGHTS];
        tangents = arrays[Mesh::ARRAY_TANGENT];
        bones = arrays[Mesh::ARRAY_BONES];
        indices = arrays[Mesh::ARRAY_INDEX];
        if (vertices.is_empty() || weights.size() != bones.size() || (!normals.is_empty() && normals.size() != vertices.size()) || (!tangents.is_empty() && tangents.size() != vertices.size() * 4))
            return false;

        stride = static_cast<int>(bones.size() / vertices.size());
        if ((stride != 0 && stride != 4 && stride != 8) || bones.size() != stride * vertices.size())
            return false;

        for (int bone : bones)
        {
            if (static_cast<unsigned>(bone) >= static_cast<unsigned>(bind_count))
                return false;
        }
        for (int index : indices)
        {
            if (static_cast<unsigned>(index) >= static_cast<unsigned>(vertices.size()))
                return false;
        }

        return true;
    }
};

bool fit_skin(AACharacterRig& rig, const Skin& skin, std::vector<Transform3D>& fitted)
{
    auto valid = false;
    fitted.resize(skin.get_bind_count());
    for (auto i = 0; i < skin.get_bind_count(); ++i)
    {
        int bone = skin.get_bind_bone(i);
        if (static_cast<unsigned>(bone) < static_cast<unsigned>(rig.get_bone_count()))
        {
            fitted[i] = rig.world<true>(bone) * skin.get_bind_pose(i);
            valid = true;
        }
        else { fitted[i] = Transform3D(); }
    }

    return valid;
}