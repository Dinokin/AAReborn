simulation_sheet* lookup(handle actor, handle id)
{
    character_state* character = scene->actors.find(actor);
    return character ? character->sheets.find(id) : nullptr;
}

handle create_sheet(handle actor, const surface_pattern& pattern, const surface_pose& initial)
{
    character_state* character = scene->actors.find(actor);
    if (!character || pattern.count <= 0 || pattern.index_count <= 0)
        return 0;

    return character->sheets.create(pattern, initial);
}

const Float3* complete(handle actor, handle id)
{
    simulation_sheet* sheet = lookup(actor, id);
    if (!sheet)
        return nullptr;

    finish_sheet(*sheet);
    sheet->pending = false;
    return sheet->positions.data();
}

void destroy_sheet(handle actor, handle id)
{
    character_state* character = scene->actors.find(actor);
    if (character)
    {
        complete(actor, id);
        character->sheets.erase(id);
    }
}

bool deform(handle actor, handle id)
{
    simulation_sheet* sheet = lookup(actor, id);
    if (!sheet)
        return false;

    if (sheet->pending)
        complete(actor, id);

    if (sheet->gpu)
        return sheet->gpu->dispatch(sheet->positions, sheet->simulation);

    for (const auto& stream : sheet->streams)
    {
        if (!stream.upload())
            return false;
    }

    return true;
}
