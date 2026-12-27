using AAReborn.Characters;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;
using AAReborn.Ui.Campus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const uint CampusDepartureMusicFadeMilliseconds = 300;
    private const string CampusScene = "res://game/scenes/CampusScreen.tscn";
    private CampusScreen? _campus;
    private CampusScreen? _campusAwaitingReveal;
    private CampusScreen? _departingCampus;

    private void DepartForCampus()
    {
        GameSession saves = GameSession.Instance;

        if (!saves.CanLeaveBedroom || _fade.Visible)
            return;

        ClassData? details = saves.ActiveDetails();

        if (_bedroom is null || details is null || !details.Roster.TryGetValue(details.PlayerSeat, out RosterMember? player))
            return;

        // The native departure button starts the campus music fade before the room transition (0x447050).
        _music.Request(CampusMusicRules.DefaultTrack, CampusDepartureMusicFadeMilliseconds);
        PlayClick(_confirmSound);
        Tween tween = BeginFade(Colors.Black, 0);
        PrepareCampus(details, player, null);
        tween.TweenProperty(_fade, "color:a", 1.0, CampusEvents.PreparationSeconds);
        tween.TweenCallback(Callable.From(RevealDeparture));
    }

    private void PrepareCampus(ClassData details, RosterMember player, ClassSaveResume? resume)
    {
        _departingCampus = CreateCampus(details, player, resume);
        _departingCampus.PrepareDeparture(resume is not null);
        AddChild(_departingCampus);
    }

    private void RevealDeparture()
    {
        if (_departingCampus is not { } campus)
            return;

        if (!campus.DepartureReady)
        {
            campus.DeparturePrepared += RevealDeparture;

            return;
        }

        campus.DeparturePrepared -= RevealDeparture;
        _departingCampus = null;
        _campus = campus;
        campus.FinishDeparture();

        if (campus.RestoredSnapshot)
            campus.ProcessMode = ProcessModeEnum.Disabled;

        FinishOpeningCampus(campus.Resuming);
        Reveal(CreateTween(), CampusEvents.RevealSeconds);
    }

    private void OpenCampus(ClassSaveResume resume)
    {
        ClassData? details = GameSession.Instance.ActiveDetails();

        if (_bedroom is null || details is null || !details.Roster.TryGetValue(details.PlayerSeat, out RosterMember? player))
        {
            PlayBedroomMusic();

            return;
        }

        if (GameSettings.Instance.HighPolyCampus)
        {
            PrepareCampus(details, player, resume);

            return;
        }

        _campus = CreateCampus(details, player, resume);

        if (resume.Snapshot is not null && _fade.Visible)
            _campus.ProcessMode = ProcessModeEnum.Disabled;

        AddChild(_campus);
        FinishOpeningCampus(true);
    }

    private CampusScreen CreateCampus(ClassData details, RosterMember player, ClassSaveResume? resume = null)
    {
        CampusScreen campus = Instantiate<CampusScreen>(CampusScene);
        int? pregnancyExpulsion = resume is null ? GameSession.Instance.Social.PregnancyExpulsionSubject() : null;
        campus.Configure(details, player, pregnancyExpulsion, resume);
        campus.HomeRequested += ReturnFromCampusTransition;
        campus.PeriodStarted += SaveOnPeriodChange;
        campus.NoticeRequested += _notifications.ShowNotice;

        campus.CueRequested += PlayCampusCue;
        campus.RosterRequested += () => FadeTo(OpenRoster, _listSound, timing: MenuFade);
        campus.StatueRequested += () => FadeTo(OpenStatueRoster, _listSound, timing: MenuFade);
        campus.EncountersRequested += OpenEncounter;
        campus.EncounterInterruptionResolved += ContinueCampusEncounterInterruption;
        campus.EncounterTerminalFinished += FinishEncounterTerminal;
        campus.ReadMusicPlayback = MusicPlayback;
        campus.MusicRequested += RequestCampusMusic;

        return campus;
    }

    private void FinishOpeningCampus(bool resuming)
    {
        CampusScreen campus = _campus!;

        if (!campus.RoomAvailable || !GameSession.Instance.TryLeaveBedroom(campus.HasPregnancyExpulsion || resuming))
        {
            DiscardCampus();
            PlayBedroomMusic();
            ShowSaveError("The original campus data could not be loaded.");

            return;
        }

        _submenuButton = null;
        campus.MenuButton.Pressed += OpenGameplayMenu;
        _bedroom!.Hide();
        _bedroom.ProcessMode = ProcessModeEnum.Disabled;

        if (campus.RestoredSnapshot)
        {
            if (_fade.Visible)
                _campusAwaitingReveal = campus;
            else
                campus.ResumeRestoredPresentation();

            return;
        }

        // DEVIATION: original starts this track during bedroom departure; now campus resumes start it during loading. Reason: direct loads skip departure.
        if (resuming)
            _music.Request(CampusMusicRules.DefaultTrack, 0);

        campus.RefreshMusic();

        if (!campus.HasPregnancyExpulsion && !resuming)
            SaveOnPeriodChange(CampusPeriod.BeforeClass);
    }

    private void ReturnFromCampusTransition()
    {
        // Campus has already reached full black; reveal the bedroom directly.
        Tween tween = BeginFade(Colors.Black, 1);

        if (_campus?.ContinuePeriodBell(this) == true)
            tween.SetIgnoreTimeScale();

        ReturnFromCampus();
        SaveOnPeriodChange(CampusPeriod.Home);
        Reveal(tween, CampusScreen.PeriodRevealSeconds);
    }

    private void ReturnFromCampus()
    {
        DiscardCampus();
        GameSession.Instance.ReturnFromCampus();

        _submenuButton = null;

        if (_bedroom is not null)
        {
            _bedroom.RefreshRoom();
            _bedroom.ProcessMode = ProcessModeEnum.Inherit;
            _bedroom.Show();
        }

        PlayBedroomMusic();
    }

    private void DiscardCampus()
    {
        ClearPendingSaves();
        _campusAwaitingReveal = null;
        _departingCampus?.QueueFree();
        _departingCampus = null;
        _campus?.Autonomy?.FinalizePendingEncounters();
        _campus?.Hide();
        _campus?.QueueFree();
        _campus = null;
    }
}