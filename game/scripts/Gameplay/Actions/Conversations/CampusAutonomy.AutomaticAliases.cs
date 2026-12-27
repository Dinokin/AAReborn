using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private bool BeginPublicAutomaticAlias(Routine routine)
    {
        if (routine.Plan.TargetSeat is not { } targetSeat)
            return false;

        if (IsManualPlayer(targetSeat))
            return BeginOrdinaryActivity(routine);

        if (_world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out CampusActorLocation partner))
            return false;

        if (HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
            return false;

        if (!HasReachedContactTarget(routine, actor, partner))
            return PrepareLeg(routine);

        bool isConcernReport = routine.Plan.Action is (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex;
        bool canResolve = isConcernReport ? routine.Plan.AboutSeat is { } subject && _social.CanResolveConcernReport(routine.Plan.Action, routine.Seat, targetSeat, subject) : _social.CanResolveAutomaticAlias(routine.Plan.Action, routine.Seat, targetSeat);

        if (!canResolve || !TryDetachContactTarget(targetSeat))
            return false;

        _social.CompletePublicMeetingContact(routine.Seat, targetSeat, actor.Room, _draw);

        routine.Stage = RoutineStage.Acting;
        routine.Accepted = true;

        _world.SetMotion(routine.Seat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });

        _world.SetMotion(targetSeat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = routine.Seat
        });

        CampusSocialOutcome? resolvedOutcome = isConcernReport ? _social.ResolveConcernReport(routine.Plan.Action, routine.Seat, targetSeat, routine.Plan.AboutSeat!.Value, StartController) : _social.ResolveAutomaticAlias(routine.Plan.Action, routine.Seat, targetSeat, _draw, StartController);

        return resolvedOutcome is not null;

        void StartController(CampusSocialOutcome outcome)
        {
            QueuePublicSpeech(routine, outcome);

            _publicAffections[routine] = new PublicAffection(outcome, Clock)
            {
                GestureProcessed = true
            };

            AdvancePublicAffectionVoice(routine);

            if (routine.Plan.Action == (int)CampusAction.PromisedDate || (CampusSocialState.IsForcedConversation(routine.Plan.Action) && routine.Plan.Action is not ((int)CampusAction.GoodMorningKiss or (int)CampusAction.GoodbyeKiss or (int)CampusAction.UnpromptedKiss or (int)CampusAction.StopFollowing)))
                return;

            CampusAffectionGestures gestures;
            Basis facing;

            if (routine.Plan.Action == (int)CampusAction.StopFollowing)
            {
                //43E600 reverses selector12 only for91.
                gestures = new CampusAffectionGestures(CampusGesture.RefusalSecond, CampusGesture.RefusalFirst);
                facing = actor.Pose.Basis;
            }
            else
            {
                gestures = SelectAffectionGestures(routine.Seat, targetSeat, (int)CampusAction.Kiss);
                facing = partner.Pose.Basis;
            }

            routine.TouchPoses = (actor.Room, actor.Pose, partner.Pose);
            ApplyAffectionGestures(routine, new GestureTarget(targetSeat, partner.Room), gestures, facing);
        }
    }
}