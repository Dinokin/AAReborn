namespace AAReborn.Characters.Appearance;

public sealed record CharacterAppearanceSettings
{
    public CharacterFileOverride[]? FileOverrides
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
