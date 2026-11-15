public sealed record CharacterAppearanceSettings
{
    public string? SkinTable
    {
        get; init;
    }
    public string? BodyStyle
    {
        get; init;
    }
    public string? CampusSkinTable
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

public sealed record CharacterMeshVisibilityOverride(string Model, string Frame, bool Visible)
{
    public WardrobeSlot UseCase
    {
        get; init;
    } = WardrobeSlot.Uniform;
}
