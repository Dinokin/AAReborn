using AAReborn.Gameplay;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private void FinishEncounterTerminal(bool returnToTitle)
    {
        const double endingFadeSeconds = 0.5;
        const double nextDayFadeSeconds = 1;
        const double nextDayRevealSeconds = 0.8;
        bool attackFade = _campus?.TerminalHasAttackFade == true;
        double dayRevealSeconds = _campus?.TerminalDayRevealSeconds ?? nextDayRevealSeconds;
        Color tint = attackFade && !returnToTitle ? _campus!.TerminalDayTint : Colors.Black;
        bool dayAdvanced = _campus?.TerminalDayAdvanced == true;

        double duration = returnToTitle ? endingFadeSeconds : attackFade ? 0 : nextDayFadeSeconds;
        double revealDuration = returnToTitle ? endingFadeSeconds : dayRevealSeconds;
        FadeWhenReady(Complete, null, tint, new FadeTiming(duration, revealDuration));

        void Complete()
        {
            if (returnToTitle)
            {
                ReturnFromBedroom();

                return;
            }

            ReturnFromCampus();

            if (dayAdvanced)
                return;

            GameSession.Instance.TrySleep();
            _bedroom!.RefreshRoom();
            PlayBedroomMusic();
        }
    }
}