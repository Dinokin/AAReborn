using Godot;
using AAReborn.Gameplay;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private void FinishEncounterTerminal(bool returnToTitle)
    {
        const double endingFadeSeconds = 0.5;
        const double nextDayFadeSeconds = 1;
        const double nextDayRevealSeconds = 0.8;
        const float coveredAlpha = 0.999f;
        bool attackFade = _campus?.TerminalHasAttackFade == true;
        double dayRevealSeconds = _campus?.TerminalDayRevealSeconds ?? nextDayRevealSeconds;
        Color tint = attackFade && !returnToTitle ? _campus!.TerminalDayTint : Colors.Black;
        bool dayAdvanced = _campus?.TerminalDayAdvanced == true;

        void Complete()
        {
            if (returnToTitle)
            {
                ReturnFromBedroom();

                return;
            }

            ReturnFromCampus();
            if (!dayAdvanced)
            {
                GameSession.Instance.TrySleep();
            }
            _bedroom!.RefreshRoom();
            PlayBedroomMusic();
        }

        void Transition()
        {
            double duration = returnToTitle ? endingFadeSeconds : attackFade ? 0 : nextDayFadeSeconds;
            double revealDuration = returnToTitle ? endingFadeSeconds : dayRevealSeconds;
            FadeTo(
                Complete,
                null,
                tint: tint,
                duration: duration,
                revealDuration: revealDuration);
        }

        if (!_fade.Visible)
        {
            Transition();
        }
        else if (_fade.Color.A >= coveredAlpha)
        {
            Complete();
        }
        else
        {
            void WhenRevealed()
            {
                if (_fade.Visible)
                {
                    return;
                }

                _fade.VisibilityChanged -= WhenRevealed;
                Transition();
            }

            _fade.VisibilityChanged += WhenRevealed;
        }
    }
}
