using AAReborn.Content.Original;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay;

public partial class GameSession
{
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
}