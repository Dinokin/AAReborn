internal readonly record struct CampusMusicActivity(int AiState, int ActionId);

internal sealed partial class CampusAutonomy
{
    private const int ExecutingMusicAiState = (int)CampusAiState.Executing;
    private const int IdleMusicAiState = (int)CampusAiState.Idle;

    internal CampusMusicActivity MusicActivity(int seat)
    {
        // Native major state7 means an executing interaction. Our Stage enum
        // has a different order; waiting/travel must not trigger fight music.
        var active = ActiveConversation(seat);
        if (active is not null)
        {
            return new(ExecutingMusicAiState, active.MotionActionId);
        }

        if (_routines.TryGetValue(seat, out var routine))
        {
            int musicAiState = routine.Stage == RoutineStage.Acting ? ExecutingMusicAiState : IdleMusicAiState;

            return new(musicAiState, routine.MotionActionId);
        }

        return new(IdleMusicAiState, (int)CampusAction.None);
    }
}
