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
