public partial class Title
{
    private void FinishEncounterTerminal(bool returnToTitle)
    {
        const double endingFadeSeconds = 0.5;
        const double nextDayFadeSeconds = 1;
        const double nextDayRevealSeconds = 0.8;
        const float coveredAlpha = 0.999f;

        void Complete()
        {
            if (returnToTitle)
            {
                ReturnFromBedroom();

                return;
            }

            ReturnFromCampus();
            ClassSaves.Instance.TrySleep();
            _bedroom!.RefreshRoom();
            PlayBedroomMusic();
        }

        void Transition()
        {
            double duration = returnToTitle ? endingFadeSeconds : nextDayFadeSeconds;
            double revealDuration = returnToTitle ? endingFadeSeconds : nextDayRevealSeconds;
            FadeTo(
                Complete,
                null,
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
