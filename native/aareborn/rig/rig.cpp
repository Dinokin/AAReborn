#include <algorithm>
#include "rig.h"
#include "core/config/engine.h"
#include "core/object/callable_mp.h"
#include "scene/3d/mesh_instance_3d.h"
#include "scene/resources/3d/skin.h"
#include "servers/rendering/rendering_server.h"

void AACharacterRig::skin_changed(int64_t skin)
{
    for (auto& binding : bindings_)
    {
        if (binding.skin != ObjectID(skin))
            continue;

        binding.published = 0;
        return;
    }
}

void AACharacterRig::geometry_changed(int64_t mesh)
{
    // Deferred cloth can land after pose publication. Forward+ checks the skeleton version before skinning.
    const auto frame = Engine::get_singleton()->get_frames_drawn();
    for (auto& binding : bindings_)
    {
        if (binding.dynamic_meshes.empty() || binding.submitted_frame == frame || binding.transforms.empty())
            continue;
        if (std::find(binding.dynamic_meshes.begin(), binding.dynamic_meshes.end(), ObjectID(mesh)) == binding.dynamic_meshes.end())
            continue;

        RenderingServer::get_singleton()->skeleton_bone_set_transform(binding.palette, 0, binding.transforms.front());
        binding.submitted_frame = frame;
    }
}

bool AACharacterRig::upload(skin_binding& binding)
{
    auto skin = ObjectDB::get_instance<Skin>(binding.skin);
    if (!skin)
        return false;
    if (binding.published == pose_revision())
        return true;

    auto server = RenderingServer::get_singleton();
    const int count = skin->get_bind_count();
    bool resized = static_cast<int>(binding.transforms.size()) != count;
    if (resized)
    {
        binding.transforms.resize(count);
        server->skeleton_allocate_data(binding.palette, count);
        binding.published = 0;
    }

    int changed_begin = count;
    auto changed_end = 0;
    uint64_t changed_joints = 0;
    for (auto index = 0; index < count; ++index)
    {
        int joint = skin->get_bind_bone(index);
        if (joint < 0 || joint >= get_bone_count())
            joint = 0;
        if (!pose_changed(joint, binding.published))
            continue;

        auto palette_entry = aa::compose(get_bone_global_pose(joint), skin->get_bind_pose(index));
        if (!resized && binding.transforms[index] == palette_entry)
            continue;

        binding.transforms[index] = palette_entry;
        server->skeleton_bone_set_transform(binding.palette, index, binding.transforms[index]);
        if (!changed_end)
            changed_begin = index;
        changed_end = index + 1;
        changed_joints |= aa::joint_mask(index);
    }
    binding.published = pose_revision();
    if (changed_end)
    {
        binding.changed_begin = changed_begin;
        binding.changed_end = changed_end;
        binding.changed_joints = changed_joints;
        ++binding.generation;
        binding.submitted_frame = Engine::get_singleton()->get_frames_drawn();
    }

    return true;
}

const AACharacterRig::skin_binding* AACharacterRig::find_binding(const Skin& skin) const
{
    for (const auto& binding : bindings_)
    {
        if (binding.skin == skin.get_instance_id() && static_cast<int>(binding.transforms.size()) == skin.get_bind_count())
            return &binding;
    }

    return nullptr;
}

// Editing and contact tests need the palette published before the temporary modifier pose was restored.
const std::vector<Transform3D>& AACharacterRig::palette(Skin& skin, std::vector<Transform3D>& fallback)
{
    if (const auto* binding = find_binding(skin))
        return binding->transforms;

    fallback.resize(skin.get_bind_count());
    for (auto i = 0; i < skin.get_bind_count(); ++i)
    {
        int joint = skin.get_bind_bone(i);
        fallback[i] = joint >= 0 && joint < get_bone_count() ? aa::compose(get_bone_global_pose(joint), skin.get_bind_pose(i)) : Transform3D();
    }

    return fallback;
}

void AACharacterRig::place_mounts(bool display)
{
    for (const auto& mount : mounts)
    {
        if (display && mount.simulation_only)
            continue;

        auto node = ObjectDB::get_instance<Node3D>(ObjectID(mount.instance));
        if (node && mount.index >= 0 && mount.index < get_bone_count())
        {
            const auto& pose = get_bone_global_pose(mount.index);
            if (node->get_transform() != pose)
                node->set_transform(pose);
        }
    }
}

void AACharacterRig::publish()
{
    // Apply the neck correction after hair has sampled its live anchors.
    if (head_is_offset && head_frame == Engine::get_singleton()->get_process_frames())
        for (int bone = get_first_root(); bone >= 0; bone = get_bone_sibling(bone))
            set_bone_pose(bone, aa::compose(head_transform, get_bone_pose(bone)));

    place_mounts(true);

    if (!get_bone_count())
        return;

    for (size_t index = bindings_.size(); index-- > 0;)
    {
        if (upload(bindings_[index]))
            continue;

        RenderingServer::get_singleton()->free_rid(bindings_[index].palette);
        if (index != bindings_.size() - 1)
            bindings_[index] = std::move(bindings_.back());
        bindings_.pop_back();
    }
}

bool AACharacterRig::attach(uint64_t instance)
{
    auto mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(instance));
    if (!mesh || mesh->get_skin().is_null())
        return false;

    auto dynamic = false;
    const Ref<Mesh> geometry = mesh->get_mesh();
    if (geometry.is_valid())
        for (auto section = 0; section < geometry->get_surface_count(); ++section)
        {
            if (geometry->surface_get_format(section) & Mesh::ARRAY_FLAG_USE_DYNAMIC_UPDATE)
            {
                dynamic = true;
                break;
            }
        }

    if (dynamic && geometry->has_meta(SNAME("_aa_gpu_skinned")))
    {
        RenderingServer::get_singleton()->instance_attach_skeleton(mesh->get_instance(), RID());
        return true;
    }

    ObjectID skin = mesh->get_skin()->get_instance_id();
    auto server = RenderingServer::get_singleton();
    auto binding = std::find_if(bindings_.begin(), bindings_.end(), [skin](const skin_binding& entry)
    {
        return entry.skin == skin;
    });
    if (binding == bindings_.end())
    {
        bindings_.emplace_back();
        binding = bindings_.end() - 1;
        binding->skin = skin;
        binding->palette = server->skeleton_create();
        mesh->get_skin()->connect_changed(callable_mp(this, &AACharacterRig::skin_changed).bind(static_cast<int64_t>(skin)));
        if (get_bone_count())
            upload(*binding);
    }

    if (dynamic)
    {
        ObjectID id = geometry->get_instance_id();
        auto& meshes = binding->dynamic_meshes;
        if (std::find(meshes.begin(), meshes.end(), id) == meshes.end())
        {
            auto expired = std::remove_if(meshes.begin(), meshes.end(), [](ObjectID previous)
            {
                return !ObjectDB::get_instance(previous);
            });
            meshes.erase(expired, meshes.end());
            meshes.push_back(id);
            geometry->connect_changed(callable_mp(this, &AACharacterRig::geometry_changed).bind(static_cast<int64_t>(id)));
        }
    }

    server->instance_attach_skeleton(mesh->get_instance(), binding->palette);
    return true;
}

AACharacterRig::~AACharacterRig()
{
    for (auto& binding : bindings_)
        RenderingServer::get_singleton()->free_rid(binding.palette);
}
