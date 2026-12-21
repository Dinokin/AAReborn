using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay;

internal readonly record struct CampusEncounterLaunchContext(ClassData Details, IReadOnlyList<EncounterStyle> Styles, bool Skip, bool CanPresent);
internal sealed record CampusEncounterActors(RosterMember Initiator, RosterMember Recipient, int PlayerSeat);
internal sealed record CampusEncounterLaunchResult(CampusEncounterMode? Mode, CampusEncounterSession? Session = null, CampusEncounterActors? Actors = null);
internal sealed record CampusEncounterContinuation(CampusEncounterRequest Request, ClassData Details, CampusEncounterActors Actors, bool Restart);

public partial class GameSession
{
    private const int ModuleEncounterStaminaBonus = 100;
    internal event Action<CampusEncounterRequest>? ModuleEncounterRequested;

    internal void RequestModuleEncounter(int initiator, int recipient, int? routeFlags)
    {
        if (initiator == recipient || ModuleMemberAt(initiator) is null || ModuleMemberAt(recipient) is null || Social.SchoolDay is not { } schoolDay || !schoolDay.HasStudent(initiator) || !schoolDay.HasStudent(recipient))
            return;

        int room = schoolDay.Room(initiator);

        if (room >= 0)
            ModuleEncounterRequested?.Invoke(new CampusEncounterRequest((int)CampusAction.InviteToEncounter, initiator, recipient, room, CampusEncounterRoute.Invitation)
            {
                ModuleStarted = true,
                ModuleRoute = routeFlags is { } flags ? Social.BindModuleEncounterRoute(initiator, recipient, flags) : null
            });
    }

    internal CharacterAppearanceState BeginModuleHighDetail(int seat, Guid character, CharacterAppearanceState appearance)
    {
        if (Modules is not { } modules || ModuleMemberAt(seat)?.CharacterId != character)
            return appearance;

        modules.BeginHighDetailAppearance(seat);

        var context = new AauHighDetailContext(seat)
        {
            Clothing = (int)appearance.Clothing
        };

        modules.Dispatch(new AauTriggerEvent(AauEventId.HighDetailInitializing, seat, context));

        return appearance with
        {
            Clothing = (ClothingPreviewState)context.Clothing,
            Style = ModuleMemberAt(seat)?.ActiveAauAppearance,
            UseStoredStyle = false
        };
    }

    internal void ModuleHighDetailLoaded(int seat, Guid character, AauConversationActors? actors = null)
    {
        if (ModuleMemberAt(seat)?.CharacterId == character)
            Modules?.Dispatch(new AauTriggerEvent(AauEventId.HighDetailLoaded, seat, actors));
    }

    internal void EndModuleHighDetail(int seat, Guid character)
    {
        if (ModuleMemberAt(seat)?.CharacterId != character || Modules is not { } modules)
            return;

        modules.Dispatch(new AauTriggerEvent(AauEventId.HighDetailDespawning, seat));
        modules.EndHighDetailAppearance(seat);
    }

    internal CampusEncounterLaunchResult LaunchCampusEncounter(CampusEncounterRequest request, CampusEncounterLaunchContext context, CampusAutonomy? autonomy)
    {
        ClassData details = context.Details;

        if (details.Roster.TryGetValue(request.InitiatorSeat, out RosterMember? initiator) && details.Roster.TryGetValue(request.RecipientSeat, out RosterMember? recipient) && HasEncounterIdentities(request, initiator.CharacterId, recipient.CharacterId))
            switch (CampusEncounterLaunch.SelectMode(request, details, EffectiveAutoPlayer, context.Skip))
            {
                case CampusEncounterMode.Npc:
                    if (autonomy?.BeginNpcEncounter(request, context.Styles) == true)
                        return new CampusEncounterLaunchResult(CampusEncounterMode.Npc);

                    break;
                case CampusEncounterMode.Skipped:
                    if (SimulatePlayerEncounter(Social.BeginEncounter(request, details.CycleDay), context.Styles) is { } simulated)
                        return new CampusEncounterLaunchResult(CampusEncounterMode.Skipped, simulated);

                    break;
                case CampusEncounterMode.Interactive:
                    if (context.CanPresent && Social.BeginEncounter(request, details.CycleDay) is { } session)
                    {
                        int playerSeat = request.ScenePlayerSeat(details.PlayerSeat);
                        session.UsesEncounterAi = CampusEncounterLaunch.UseEncounterAi(request, playerSeat);
                        Modules?.ConfirmModuleEncounter(session);

                        if (request.ModuleStarted)
                            Social.SpendPeriodStamina(playerSeat, -ModuleEncounterStaminaBonus);

                        return new CampusEncounterLaunchResult(CampusEncounterMode.Interactive, session, new CampusEncounterActors(initiator, recipient, playerSeat));
                    }

                    break;
                default:
                    throw new InvalidOperationException("Unknown campus encounter launch mode.");
            }

        return new CampusEncounterLaunchResult(null);
    }

    private bool HasEncounterIdentities(CampusEncounterRequest request, Guid initiator, Guid recipient) => _active is { } active && active.Roster.GetValueOrDefault(request.InitiatorSeat)?.CharacterId == initiator && active.Roster.GetValueOrDefault(request.RecipientSeat)?.CharacterId == recipient;

    private CampusEncounterSession? SimulatePlayerEncounter(CampusEncounterSession? encounter, IReadOnlyList<EncounterStyle> styles)
    {
        if (encounter is null || styles.Count == 0)
            return null;

        AauModuleSession? modules = Modules;
        var completed = false;

        try
        {
            // DEVIATION: the original emits these events from rendered encounters. A skipped player encounter publishes them around simulation. Reason: modules must finish the same gameplay sequence when the player skips rendering.
            modules?.StartSkippedEncounter(encounter);

            if (!Social.IsCurrentEncounter(encounter))
                return null;

            Social.SimulatePreparedEncounter(encounter, styles);
            completed = true;

            return encounter;
        }
        finally
        {
            modules?.FinishSkippedEncounter(encounter, completed);
        }
    }

    internal bool StartRenderedEncounter(CampusEncounterSession session, Action? applyModuleSwap = null)
    {
        if (session.RenderedStarted)
            return false;

        session.RenderedStarted = true;

        if (Modules?.StartRenderedEncounter(session) == true)
            applyModuleSwap?.Invoke();

        return true;
    }

    internal void EndRenderedEncounter(CampusEncounterSession session)
    {
        if (session.RenderedStarted)
        {
            Social.RecordEncounterEndSnapshot(session);
            Modules?.EndRenderedEncounter(session, true);
        }
    }

    internal void InterruptRenderedEncounter(CampusEncounterSession session)
    {
        if (session.InterruptionStarted)
            return;

        session.InterruptionStarted = true;
        // 4806D0 -> 4839D0 saves snapshots before the interruption dialogue; 43B7B0 skips ordinary pair aftermath.
        Social.RecordInterruptedEncounterExit(session);
        Modules?.EndRenderedEncounter(session);
    }

    internal EncounterPositionCommand ResolveModuleEncounterPosition(CampusEncounterSession session, EncounterPositionCommand command, IReadOnlyList<EncounterStyle> styles)
    {
        if (Modules is not { } modules || !modules.HasListeners(AauEventId.EncounterPositionChanged))
            return command;

        AauEncounterContext context = modules.ChooseRenderedPosition(session, command.Style.NativeOrder);
        // DEVIATION: original writes the requested index directly; now require a row in the loaded style catalog. Reason: keep rendered playback and selection on valid authored positions.
        EncounterStyle replacement = (uint)context.Position < styles.Count ? styles[context.Position] : command.Style;
        bool swap = context.SwapRequested && session.CanSwapRenderedRoles(replacement);

        return command with
        {
            Style = replacement,
            SwapRoles = command.SwapRoles ^ swap
        };
    }

    internal void CommitRenderedEncounterExit(CampusEncounterSession session, bool deferModuleClose = false)
    {
        Social.RecordEncounterExit(session.Request, session);

        if (!deferModuleClose)
            Modules?.CompleteModuleEncounter(session);
    }

    internal bool CanPresentRenderedInterruption(CampusEncounterSession session, CampusSocialState.Actor? observer) => observer is not null && ReferenceEquals(Social.ActorAt(observer.Seat), observer) && Social.IsCurrentEncounter(session);

    internal bool CompleteRenderedEncounterInterruption(CampusEncounterSession session, CampusEncounterInterruptionResult result, CampusSocialState.Actor? observer)
    {
        if (!CanPresentRenderedInterruption(session, observer))
            return false;

        Social.ApplyEncounterInterruption(result, session.Request);

        return true;
    }

    internal CampusEncounterContinuation? PlanEncounterContinuation(CampusEncounterRequest previous, CampusEncounterInterruptionResult result)
    {
        ClassData? details = ActiveDetails();
        int other = result.Interruption.OtherSeat;

        if (details is null || result.Interruption.ActionId != (int)CampusAction.ContestEncounter || result.WinnerSeat is not { } winner || winner == other || !details.Roster.TryGetValue(winner, out RosterMember? winnerMember) || !details.Roster.TryGetValue(other, out RosterMember? partner))
            return null;

        bool originalPair = (winner == previous.InitiatorSeat && other == previous.RecipientSeat) || (winner == previous.RecipientSeat && other == previous.InitiatorSeat);
        bool forced = originalPair && previous.ActionId == (int)CampusAction.ForceEncounter;
        CampusAction action = forced ? CampusAction.ForceEncounter : CampusAction.InviteToEncounter;
        var request = new CampusEncounterRequest((int)action, winner, other, previous.EncounterRoom, forced ? previous.Route : CampusEncounterRoute.Invitation);
        int forcedFlags = originalPair ? previous.ForcedContinuationFlags(request, details.PlayerSeat) : 0;

        if (forcedFlags != 0)
            request = request with
            {
                ModuleRoute = Social.BindModuleEncounterRoute(winner, other, forcedFlags)
            };

        return new CampusEncounterContinuation(request, details, new CampusEncounterActors(winnerMember, partner, details.PlayerSeat), result.Restart);
    }

    internal CampusEncounterSession? ContinueCampusEncounter(CampusEncounterContinuation continuation, IReadOnlyList<EncounterStyle> styles, CampusAutonomy? autonomy)
    {
        CampusEncounterRequest request = continuation.Request;
        CampusEncounterActors actors = continuation.Actors;

        if (!HasEncounterIdentities(request, actors.Initiator.CharacterId, actors.Recipient.CharacterId))
            return null;

        int day = continuation.Details.CycleDay;
        bool playerPair = request.InitiatorSeat == actors.PlayerSeat || request.RecipientSeat == actors.PlayerSeat;

        if (!playerPair || EffectiveAutoPlayer)
        {
            autonomy?.BeginNpcEncounter(request, styles);

            return null;
        }

        // DEVIATION: original 0x47A170 also simulated male pairs on restart; now they can resume interactively. Reason: match AA2Unlimited's default Enable homosex option.
        if (CampusSocialRules.AdditionalFlag("skip_intimate_scene"))
        {
            SimulatePlayerEncounter(continuation.Restart ? Social.BeginRestartedEncounter(request, day) : Social.BeginEncounter(request, day), styles);

            return null;
        }

        return continuation.Restart ? Social.BeginRestartedEncounter(request, day) : null;
    }

    internal void CompletePlayerEncounterInterruption(CampusEncounterRequest request, CampusEncounterInterruptionResult result, CampusAutonomy? autonomy)
    {
        Social.ApplyEncounterInterruption(result, request);
        autonomy?.CompletePlayerEncounterInterruption(result);
    }
}