internal readonly record struct CampusMusicActivity(int Stage, int Action);

internal sealed partial class CampusAutonomy
{
    private const int ExecutingMusicStage = (int)CampusAiState.Executing;
    private const int InactiveMusicStage = (int)CampusAiState.Idle;

    internal CampusMusicActivity MusicActivity(int seat)
    {
        // Native major state7 means an executing interaction. Our Stage enum
        // has a different order; waiting/travel must not trigger fight music.
        var active = ActiveConversation(seat);
        if (active is not null)
        {
            return new(ExecutingMusicStage, active.MotionAction);
        }

        if (_routines.TryGetValue(seat, out var routine))
        {
            int stage = routine.Stage == Stage.Acting ? ExecutingMusicStage : InactiveMusicStage;

            return new(stage, routine.MotionAction);
        }

        return new(InactiveMusicStage, (int)CampusAction.None);
    }
}
