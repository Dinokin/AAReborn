using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay;

internal readonly record struct CampusEncounterLaunchContext(ClassData Details, IReadOnlyList<EncounterStyle> Styles, bool Skip, bool CanPresent);
internal sealed record CampusEncounterActors(RosterMember Initiator, RosterMember Recipient, int PlayerSeat);
internal sealed record CampusEncounterLaunchResult(CampusEncounterMode? Mode, CampusEncounterSession? Session = null, CampusEncounterActors? Actors = null);
internal sealed record CampusEncounterContinuation(CampusEncounterRequest Request, ClassData Details, CampusEncounterActors Actors, bool Restart);

public partial class GameSession
{
    internal CampusEncounterLaunchResult LaunchCampusEncounter(CampusEncounterRequest request, CampusEncounterLaunchContext context, CampusAutonomy? autonomy)
    {
        var details = context.Details;
        if (details.Roster.TryGetValue(request.InitiatorSeat, out var initiator) &&
            details.Roster.TryGetValue(request.RecipientSeat, out var recipient) &&
            HasEncounterIdentities(request, initiator.CharacterId, recipient.CharacterId))
        {
            switch (CampusEncounterLaunch.SelectMode(request, details, GameSession.EffectiveAutoPlayer, context.Skip))
            {
                case CampusEncounterMode.Npc:
                    if (autonomy?.BeginNpcEncounter(request, context.Styles) == true)
                        return new(CampusEncounterMode.Npc);
                    break;
                case CampusEncounterMode.Skipped:
                    if (Social.SimulateEncounterSession(request, details.CycleDay, context.Styles) is { } simulated)
                        return new(CampusEncounterMode.Skipped, simulated);
                    break;
                case CampusEncounterMode.Interactive:
                    if (context.CanPresent && Social.BeginEncounter(request, details.CycleDay) is { } session)
                    {
                        session.UsesEncounterAi = CampusEncounterLaunch.UseEncounterAi(request, details.PlayerSeat);

                        return new(CampusEncounterMode.Interactive, session, new(initiator, recipient, details.PlayerSeat));
                    }
                    break;
                default:
                    throw new InvalidOperationException("Unknown campus encounter launch mode.");
            }
        }

        return new(null);
    }

    private bool HasEncounterIdentities(CampusEncounterRequest request, Guid initiator, Guid recipient)
    {
        return _active is { } active && active.Roster.GetValueOrDefault(request.InitiatorSeat)?.CharacterId == initiator &&
            active.Roster.GetValueOrDefault(request.RecipientSeat)?.CharacterId == recipient;
    }

    internal bool StartRenderedEncounter(CampusEncounterSession session)
    {
        if (session.RenderedStarted)
            return false;

        session.RenderedStarted = true;

        return true;
    }

    internal void EndRenderedEncounter(CampusEncounterSession session)
    {
        if (session.RenderedStarted)
            Social.RecordEncounterEndSnapshot(session);
    }

    internal void InterruptRenderedEncounter(CampusEncounterSession session)
    {
        if (session.InterruptionStarted)
            return;

        session.InterruptionStarted = true;
        // 4806D0 -> 4839D0 saves snapshots before the interruption dialogue; 43B7B0 skips ordinary pair aftermath.
        Social.RecordInterruptedEncounterExit(session.Request, session);
    }

    internal void CommitRenderedEncounterExit(CampusEncounterSession session)
    {
        Social.RecordEncounterExit(session.Request, session);
    }

    internal bool CanPresentRenderedInterruption(CampusEncounterSession session, CampusSocialState.Actor? observer)
    {
        return observer is not null && ReferenceEquals(Social.ActorAt(observer.Seat), observer) && Social.IsCurrentEncounter(session);
    }

    internal bool CompleteRenderedEncounterInterruption(CampusEncounterSession session, CampusEncounterInterruptionResult result, CampusSocialState.Actor? observer)
    {
        if (!CanPresentRenderedInterruption(session, observer))
            return false;

        Social.ApplyEncounterInterruption(result, session.Request);

        return true;
    }

    internal CampusEncounterContinuation? PlanEncounterContinuation(CampusEncounterRequest previous, CampusEncounterInterruptionResult result)
    {
        var details = ActiveDetails();
        int other = result.Interruption.OtherSeat;
        if (details is null || result.Interruption.ActionId != (int)CampusAction.ContestEncounter || result.WinnerSeat is not { } winner ||
            winner == other || !details.Roster.TryGetValue(winner, out var winnerMember) || !details.Roster.TryGetValue(other, out var partner))
        {
            return null;
        }

        bool originalPair = winner == previous.InitiatorSeat && other == previous.RecipientSeat ||
            winner == previous.RecipientSeat && other == previous.InitiatorSeat;
        bool forced = originalPair && previous.ActionId == (int)CampusAction.ForceEncounter;
        var action = forced ? CampusAction.ForceEncounter : CampusAction.InviteToEncounter;
        var request = new CampusEncounterRequest((int)action, winner, other, previous.EncounterRoom, forced ? previous.Route : CampusEncounterRoute.Invitation);

        return new(request, details, new(winnerMember, partner, details.PlayerSeat), result.Restart);
    }

    internal CampusEncounterSession? ContinueCampusEncounter(CampusEncounterContinuation continuation, IReadOnlyList<EncounterStyle> styles, CampusAutonomy? autonomy)
    {
        var request = continuation.Request;
        var actors = continuation.Actors;
        if (!HasEncounterIdentities(request, actors.Initiator.CharacterId, actors.Recipient.CharacterId))
            return null;

        int day = continuation.Details.CycleDay;
        bool playerPair = request.InitiatorSeat == actors.PlayerSeat || request.RecipientSeat == actors.PlayerSeat;
        if (!playerPair || GameSession.EffectiveAutoPlayer)
        {
            autonomy?.BeginNpcEncounter(request, styles);

            return null;
        }

        if (actors.Initiator.Gender == 0 && actors.Recipient.Gender == 0 || CampusSocialRules.AdditionalFlag("skip_intimate_scene"))
        {
            if (continuation.Restart)
                Social.SimulateRestartedEncounter(request, day, styles);
            else
                Social.SimulateEncounter(request, day, styles);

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
