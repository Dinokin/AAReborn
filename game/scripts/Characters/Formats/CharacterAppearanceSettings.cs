public sealed record CharacterAppearanceSettings
{
    public string? SourceCardPath
    {
        get; init;
    }
    public CharacterFileOverride[]? FileOverrides
    {
        get; init;
    }
    public string? SkinTable
    {
        get; init;
    }
    public string? BodyStyle
    {
        get; init;
    }
    public string? Tan
    {
        get; init;
    }
    public uint? TanColor
    {
        get; init;
    }
    public CharacterMeshVisibilityOverride[]? MeshVisibility
    {
        get; init;
    }
}

public sealed record CharacterFileOverride(string InputPath, string OutputPath);

public sealed record CharacterMeshVisibilityOverride(string Model, string Frame, bool Visible)
{
    public WardrobeSlot UseCase
    {
        get; init;
    } = WardrobeSlot.Uniform;
}
