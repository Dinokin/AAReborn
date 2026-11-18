public sealed record ClassSave(
    string Id,
    long SavedAt,
    long PlaytimeMs,
    ClassData SavedClass);
public sealed record ClassCatalog(IReadOnlyList<ClassSave> Records, int Unreadable);
