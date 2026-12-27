struct ShapeUpdate
{
    uint64_t instance;
    int from_end;
    float weight;
};

static_assert(sizeof(ShapeUpdate) == 16);

void adjust_shapes(const ShapeUpdate* changes, int count)
{
    for (auto i = 0; i < count;)
    {
        const auto id = changes[i].instance;
        auto* mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(id));
        ERR_FAIL_NULL(mesh);
        const int slots = mesh->get_blend_shape_count();
        do
        {
            const auto& change = changes[i++];
            if (slots >= change.from_end)
                set_weight(*mesh, slots - change.from_end, change.weight);
        }
        while (i < count && changes[i].instance == id);
    }
}

void copy_shapes(MeshInstance3D& source, MeshInstance3D& destination)
{
    const int count = std::min(source.get_blend_shape_count(), destination.get_blend_shape_count());
    for (auto i = 0; i < count; ++i)
        set_weight(destination, i, source.get_blend_shape_value(i));
}

void copy_weights(uint64_t source, uint64_t destination)
{
    auto* from = ObjectDB::get_instance<MeshInstance3D>(ObjectID(source));
    auto* to = ObjectDB::get_instance<MeshInstance3D>(ObjectID(destination));
    if (from && to)
        copy_shapes(*from, *to);
}
