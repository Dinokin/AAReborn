using Godot;

namespace AAReborn.Characters.Appearance;

internal enum AauModelRuleKind
{
    Frame,
    Bone,
    FrameAndBone,
    Outline,
    Shadow
}

internal sealed record AauModelRule(AauModelRuleKind Kind, string Model, string Frame, string Material)
{
    internal AauSrt Transform { get; init; }
    internal Color Color { get; init; }
    internal float Thickness { get; init; }
    internal float? Displacement { get; init; }
    internal float? Blur { get; init; }
}
