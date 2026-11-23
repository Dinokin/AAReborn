using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Encounter;

namespace AAReborn.Ui.Menus;

public partial class Title
{
    private const string EncounterMusic = "Bgm09.ogg";
    private const double EncounterRevealSeconds = 0.8;
    private const double IncomingSpecialDoorFadeSeconds = 0.6;
    private const double EncounterInterruptionFadeSeconds = 0.5;
    private const double EncounterInterruptionRevealSeconds = 0.8;

    private void OpenEncounter(IReadOnlyList<CampusEncounterRequest> requests)
    {
        var saves = GameSession.Instance;
        if (_campus is not { } campus || (!campus.Visible && !campus.HasActiveEncounter) ||
            !campus.CanProcess() || saves.ActiveDetails() is not { } details)
        {
            foreach (var request in requests)
            {
                if (request.AauScripted)
                    saves.Modules?.RejectScriptedEncounter();
            }

            return;
        }

        IReadOnlyList<EncounterStyle> styles;
        try
        {
            styles = OriginalEncounterCatalog.LoadStyles(Assets.Instance.ReadMember);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            string tableLoadWarning = $"Could not load the original encounter tables. {error.Message}";
            GD.PushWarning(tableLoadWarning);
            campus.ShowNotice("This encounter scene is unavailable.");
            foreach (var request in requests)
            {
                RejectEncounter(campus, request);
            }

            return;
        }

        bool skip = GameSettings.Instance.GetValue("additional", "skip_intimate_scene").AsBool();
        foreach (var request in requests)
        {
            if (!details.Roster.TryGetValue(request.InitiatorSeat, out var initiator) ||
                !details.Roster.TryGetValue(request.RecipientSeat, out var recipient))
            {
                RejectEncounter(campus, request);
                continue;
            }
            var mode = CampusEncounterLaunch.SelectMode(request, details, CampusSocialRules.AdditionalFlag("pc_auto_mode"), skip);
            if (mode == CampusEncounterMode.Npc)
            {
                if (campus.BeginNpcEncounter(request, styles))
                    campus.EncounterFinished(request);
                else
                    RejectEncounter(campus, request);
            }
            else if (mode == CampusEncounterMode.Skipped)
            {
                var session = saves.Social.SimulateEncounterSession(request, details.CycleDay, styles);
                if (session is not null)
                {
                    campus.EncounterFinished(request);
                    campus.ShowEncounterEnding(session);
                }
                else
                {
                    RejectEncounter(campus, request);
                }
            }
            else if (!campus.HasActiveEncounter && !_fade.Visible && saves.Social.BeginEncounter(request, details.CycleDay) is { } session)
            {
                session.UsesEncounterAi = CampusEncounterLaunch.UseEncounterAi(request, details.PlayerSeat);
                ShowEncounter(
                    campus,
                    request,
                    initiator,
                    recipient,
                    details.PlayerSeat,
                    session,
                    styles);
            }
            else
            {
                RejectEncounter(campus, request);
            }
        }
    }

    private static void RejectEncounter(CampusScreen campus, CampusEncounterRequest request)
    {
        if (request.AauScripted)
            GameSession.Instance.Modules?.RejectScriptedEncounter();

        campus.EncounterFinished(request);
    }

    private void ShowEncounter(
        CampusScreen campus,
        CampusEncounterRequest request,
        RosterMember initiator,
        RosterMember recipient,
        int playerSeat,
        CampusEncounterSession session,
        IReadOnlyList<EncounterStyle> styles,
        bool coveredByFade = false)
    {
        if (!campus.BeginEncounterWorld(request))
        {
            if (request.AauScripted)
                RejectEncounter(campus, request);

            return;
        }

        void LoadEncounter()
        {
            EncounterScreen screen;
            try
            {
                global::AAReborn.Gameplay.Encounters.CampusEncounterRequest encounterRequest = request;
                global::AAReborn.Characters.RosterMember initiatorMember = initiator;
                global::AAReborn.Characters.RosterMember recipientMember = recipient;
                int playerSeatArgument = playerSeat;
                global::Godot.Control encounterBackdrop = campus.EncounterBackdrop(request);
                screen = EncounterScreen.Build(
                    encounterRequest,
                    initiatorMember,
                    recipientMember,
                    playerSeatArgument,
                    encounterBackdrop,
                    session,
                    styles,
                    campus.EncounterPeriod);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                string encounterLoadWarning = $"Could not load the original encounter data. {error.Message}";
                GD.PushWarning(encounterLoadWarning);
                campus.EndEncounterWorld(request);
                campus.ShowNotice("This encounter scene is unavailable.");
                RejectEncounter(campus, request);

                return;
            }

            campus.UpdateEncounterIntro(screen.InitiatorIsPrimary);
            campus.Hide();
            string encounterTrackName = request.ActionId == (int)CampusAction.ForceEncounter ? "Bgm08.ogg" : EncounterMusic;
            FadeEncounterMusic(encounterTrackName);
            screen.SelectCueRequested += () => PlayClick(_listSound);
            screen.PositionChanged += (style, initiatorIsPrimary) =>
            {
                campus.UpdateEncounterStyle(style, initiatorIsPrimary);
                campus.ApplyEncounterStyleCost(style, session);
            };
            screen.ThreeCharacterEncounterStarted += campus.BeginThreeCharacterEncounter;
            screen.PublicReactionStopsEncounter = delta => !_fade.Visible && campus.PublicReactionStopsEncounter(session, delta);
            bool closing = false;
            campus.EncounterInterruptionRequested += PresentInterruption;

            void PresentInterruption(CampusEncounterInterruption interruption)
            {
                if (closing || _fade.Visible || !screen.PrepareForInterruption())
                {
                    campus.CompleteEncounterInterruption();

                    return;
                }
                // 43BEC0 leaves the detailed view under a 500ms cover;
                // 43B7B0 reveals the interruption dialogue over 800ms.
                FadeTo(
                    () =>
                {
                    var activeDetails = GameSession.Instance.ActiveDetails()!;
                    var encounterPeriod = campus.EncounterPeriod;
                    if (!screen.PresentInterruption(
                        interruption,
                        activeDetails,
                        encounterPeriod,
                        interruptionResult =>
                        {
                            if (closing)
                            {
                                return;
                            }

                            closing = true;
                            campus.EncounterInterruptionRequested -= PresentInterruption;
                            FinishEncounterInterruption(
                                campus,
                                screen,
                                request,
                                interruptionResult,
                                styles);
                        }))
                    {
                        campus.CompleteEncounterInterruption();
                    }
                },
                    null,
                    duration: EncounterInterruptionFadeSeconds,
                    revealDuration: EncounterInterruptionRevealSeconds);
            }
            screen.EndRequested += () =>
            {
                if (closing)
                {
                    return;
                }

                closing = true;
                campus.EncounterInterruptionRequested -= PresentInterruption;
                FadeTo(
                    () =>
                {
                    GameSession.Instance.Social.RecordEncounterExit(request, screen.Session);
                    screen.Hide();
                    screen.QueueFree();
                    campus.EndEncounterWorld(request);
                    campus.Show();
                    campus.EncounterFinished(request);
                    campus.RefreshMusic();
                    campus.ShowEncounterEnding(screen.Session);
                },
                    _cancelSound,
                    revealDuration: EncounterRevealSeconds);
            };
            AddChild(screen);
            screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            campus.EnableEncounterInterruptions(
                () => !_fade.Visible);
        }
        if (coveredByFade)
        {
            LoadEncounter();
        }
        else
        {
            // DEVIATION: original 5ABE90 reveals the transferred pair in the private campus room before the encounter; now the same fade reveals the private backdrop in the encounter view. Reason: the private rooms are loaded by the shared encounter controller.
            bool incomingSpecialDoor = request.ActionId == (int)CampusAction.SpecialDoorEncounter && request.RecipientSeat == playerSeat;
            FadeTo(
                LoadEncounter,
                null,
                duration: incomingSpecialDoor ? IncomingSpecialDoorFadeSeconds : FadeSeconds);
        }
    }

}
