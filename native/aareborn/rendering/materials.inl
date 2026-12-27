enum class MaterialWrite : int
{
    visibility = 0,
    scalar = 1,
    vector = 2,
    albedo_alpha = 3
};

struct ProjectionTarget
{
    uint64_t material, rig;
    int bone;
    Vector3 offset;
};

struct ProjectionParameters
{
    const char *mode, *reference, *center, *up_axis;
    float minimum_determinant;
    int fallback, projected;
};

static_assert(sizeof(ProjectionTarget) == 32 && sizeof(ProjectionParameters) == 48);

int submit_projections(ProjectionTarget* targets, int count, const ProjectionParameters& names, const Transform3D* initial)
{
    const StringName mode(names.mode), reference(names.reference), center(names.center), up_axis(names.up_axis);
    auto active = 0;
    for (auto i = 0; i < count; ++i)
    {
        const auto& target = targets[i];
        auto* material = ObjectDB::get_instance<ShaderMaterial>(ObjectID(target.material));
        if (!material)
            continue;

        const auto* frame = initial;
        if (!frame)
        {
            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(target.rig));
            if (!rig || static_cast<unsigned>(target.bone) >= static_cast<unsigned>(rig->get_bone_count()))
                continue;

            frame = &rig->get_bone_global_pose(target.bone);
        }

        if (active != i)
            targets[active] = target;

        ++active;
        if (!(std::abs(frame->basis.determinant()) > names.minimum_determinant))
        {
            material->set_shader_parameter(mode, names.fallback);
            continue;
        }

        const auto projection = frame->translated_local(target.offset);
        material->set_shader_parameter(mode, names.projected);
        material->set_shader_parameter(reference, projection.affine_inverse());
        material->set_shader_parameter(center, projection.origin);
        material->set_shader_parameter(up_axis, projection.basis.get_column(1).normalized());
    }

    return active;
}

struct MaterialParameters
{
    const char* scalar;
    const char* vector;
    const char* secondary;
};

struct MaterialUpdate
{
    uint64_t instance, material, secondary;
    int visible;
    MaterialWrite write;
    Vector4 color;
};

static_assert(sizeof(MaterialUpdate) == 48 && sizeof(MaterialParameters) == 24);

void submit_materials(const MaterialUpdate* updates, int count, const MaterialParameters& names)
{
    const StringName scalar(names.scalar);
    const StringName vector(names.vector);
    const StringName secondary(names.secondary);

    for (auto i = 0; i < count; ++i)
    {
        const auto& update = updates[i];
        auto* material = update.material ? ObjectDB::get_instance<Material>(ObjectID(update.material)) : nullptr;
        if (update.material && !material)
            continue;

        if (update.instance)
        {
            auto* mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(update.instance));
            if (!mesh)
                continue;

            mesh->set_visible(update.visible != 0);
        }

        switch (update.write)
        {
            case MaterialWrite::visibility:
                continue;
            case MaterialWrite::scalar:
                static_cast<ShaderMaterial*>(material)->set_shader_parameter(scalar, update.color.w);
                break;
            case MaterialWrite::vector:
                static_cast<ShaderMaterial*>(material)->set_shader_parameter(vector, update.color);
                break;
            case MaterialWrite::albedo_alpha:
            {
                auto* standard = static_cast<BaseMaterial3D*>(material);
                Color albedo = standard->get_albedo();
                albedo.a = update.color.w;
                standard->set_albedo(albedo);
                break;
            }
        }

        if (update.secondary)
            if (auto* shader = ObjectDB::get_instance<ShaderMaterial>(ObjectID(update.secondary)))
                shader->set_shader_parameter(secondary, update.color.w);
    }
}

struct ImageBuffer
{
    uint8_t* pixels;
    const uint8_t* mask;
    int64_t size;
};

ImageBuffer image_buffer(uint64_t image_id, uint64_t mask_id)
{
    auto* image = ObjectDB::get_instance<Image>(ObjectID(image_id));
    auto* mask = mask_id ? ObjectDB::get_instance<Image>(ObjectID(mask_id)) : nullptr;
    if (!image || image->is_empty() || image->get_format() != Image::FORMAT_RGBA8 || image->has_mipmaps())
        return {};

    if (mask_id && (!mask || mask->get_format() != Image::FORMAT_RGBA8 || mask->has_mipmaps() || mask->get_size() != image->get_size()))
        return {};

    return {image->ptrw(), mask ? mask->ptr() : nullptr, image->get_data_size()};
}
