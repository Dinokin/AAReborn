using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions.Dialogue;

namespace AAReborn.Gameplay.Campus;

internal sealed record CampusPresentationCheckpoint(
    CampusAmbienceCheckpoint Ambience,
    CampusPopulationCheckpoint Population,
    CampusAvatarCheckpoint? Player,
    CampusSelectionCheckpoint Selection)
{
    internal CampusVoiceCueCheckpoint[] Voices { get; init; } = [];
    internal CampusStandaloneBubbleCheckpoint[] Captions { get; init; } = [];
}

internal sealed record CampusPopulationCheckpoint(
    double AnimationRemainder,
    IReadOnlyDictionary<int, CampusAvatarCheckpoint> Animations,
    IReadOnlyDictionary<int, float> StandingPhases,
    int[] ManualIdleSeats);

internal sealed record CampusSelectionCheckpoint(int? Seat, int Index, CampusHudCheckpoint Hud);

internal sealed record CampusHudCheckpoint(bool TargetShown, bool CommandMenuOpen, CampusHudFocus Focus, int CommandIndex)
{
    internal bool FocusHidden { get; init; }
}

internal enum CampusHudFocus
{
    None = 0,
    Map = 1,
    Roster = 2,
    Commands = 3,
    Advance = 4,
    CommandChoice = 5
}

internal sealed record CampusVoiceCueCheckpoint(CampusSpeechCue Cue, bool Background, float Offset);

internal sealed record CampusStandaloneBubbleCheckpoint(int Seat, string Text, double? Remaining);
