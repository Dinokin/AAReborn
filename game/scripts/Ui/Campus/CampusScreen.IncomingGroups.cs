using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const double CaptionSecondsPerCharacter = 0.045;
    private const double MinimumCaptionDurationSeconds = 0.8;
    private const double MaximumCaptionDurationSeconds = 4;
    private const float IncomingGroupPromptOpacity = 0.5f;
    private const int GroupBefriendLineRow = 47;
    private const int FirstGroupInvitationRow = 39;

    private double _incomingGroupCaptionRemaining;

    private Control? _incomingGroupChoices;
    private CampusVoicePlayback? _incomingGroupVoice;

    private bool CanOpenIncomingGroup(int actionId, int roomId)
    {
        bool relevantRoom = CampusGroupRules.InvitationReachesRoom(actionId, roomId, _currentRoom, _room.Routes.HasExit);

        return relevantRoom && ReadControlAvailability().CanUseRoomControls && Travel.PursuitSeat is null && (!Travel.Walking || !CampusIntrusionReactionRules.PlayerInterruptionDisabled);
    }

    private void OpenIncomingGroup(CampusGroupTask group)
    {
        _activities.OpenGroupInvitation(group);
        _incomingGroupVoice = null;
        _incomingGroupCaptionRemaining = 0;
        _playerActivity = true;
        StopWalking();

        if (group.ActionId != (int)CampusAction.GroupEncounter)
            StopNpcVoice();

        _hud.Hide();

        if (group.ActionId == (int)CampusAction.GroupEncounter)
            return;

        int initiatorSeat = group.Initiator;
        RosterMember member = _details.Roster[initiatorSeat];
        int invitationRow = group.ActionId == (int)CampusAction.GroupBefriend ? GroupBefriendLineRow : group.ActionId - (int)CampusAction.GroupStudyTogether + FirstGroupInvitationRow;

        if (CampusConversationLines.GroupLine(_details, member.Personality, invitationRow, group.SubjectSeat) is { } line)
        {
            double captionDuration = line.Caption.Length * CaptionSecondsPerCharacter;
            _incomingGroupCaptionRemaining = Math.Clamp(captionDuration, MinimumCaptionDurationSeconds, MaximumCaptionDurationSeconds);
            CharacterVoiceClip? clip = line.Voice(member.Personality);
            _incomingGroupVoice = group.ActionId == (int)CampusAction.GroupBefriend ? PreparePlayerGroupLine(initiatorSeat, line.Caption, clip) : PrepareGroupVoice(initiatorSeat, clip, PresentInvitation);
            _incomingGroupVoice.WhenStarted(CallGroup);
            StartIncomingGroupVoice();

            double PresentInvitation(AudioStream? voice)
            {
                // DEVIATION: original played the invitation before the choices; now a matching optional subtitle can stay in a bubble through the reply. Reason: keep the translated request readable.
                if (voice is not null && FindCampusSubtitle(voice, group.SubjectSeat) is { } subtitle)
                    _speechBubbles?.BeginInvitation(initiatorSeat, subtitle);

                return PlayGroupVoice(initiatorSeat, _details.Roster[initiatorSeat], voice);
            }
        }
        else
        {
            CallGroup();
        }

        void CallGroup()
        {
            _world.SetMotion(initiatorSeat, new CampusActorMotion(false)
            {
                Action = group.ActionId,
                Gesture = CampusGesture.CallGroup
            });
        }
    }

    private bool StartIncomingGroupVoice()
    {
        if (_incomingGroupVoice is not { } voice)
            return true;

        if (voice.Remaining(_autonomy?.Clock ?? 0) is not { } duration)
            return false;

        _incomingGroupVoice = null;
        _incomingGroupCaptionRemaining = Math.Max(_incomingGroupCaptionRemaining, duration);

        return true;
    }

    private void SpendPlayerEncounterGroupCost()
    {
        _periodClock.ChargeGroupEncounter(TimedPeriod);
    }

    private bool ProcessIncomingGroup(double delta)
    {
        if (_activities.IncomingGroup is not { } invitation)
            return false;

        if (_incomingGroupChoices is null)
        {
            if (!StartIncomingGroupVoice())
                return true;

            _incomingGroupCaptionRemaining -= delta;

            if (_incomingGroupCaptionRemaining <= 0)
                ShowIncomingGroupChoices(invitation);

            return true;
        }

        if (invitation.Tick(delta) is not { } reply)
            return true;

        _activities.CloseGroupInvitation();
        _incomingGroupChoices.Hide();
        _incomingGroupChoices.QueueFree();
        _incomingGroupChoices = null;
        ClearPlayerGroupLine();

        if (!reply.TimedOut)
            CueRequested?.Invoke(CampusCue.Confirm);

        if (invitation.Task.ActionId != (int)CampusAction.GroupEncounter)
            _world.SetMotion(invitation.Task.Initiator, new CampusActorMotion(false));

        _playerActivity = _autonomy?.AnswerIncomingGroup(invitation.Task, (int)reply.Response) == true;
        _hud.Show();
        RefreshHud();

        return true;
    }

    private bool MovePlayerForGroup(int destination, bool walkInsideOnArrival)
    {
        ClearPlayerGroupLine();
        ClearPlayerGroupCall();

        if (_currentRoom == destination)
            return true;

        if (!QueueRoomRoute(destination))
            return false;

        Travel.ActivityDestination = destination;
        Travel.WalkInsideOnArrival = walkInsideOnArrival;
        _hud.Show();
        RefreshHud();

        return true;
    }

    private void ShowIncomingGroupChoices(CampusGroupInvitation invitation)
    {
        invitation.BeginReply();

        var prompt = new ColorRect
        {
            Name = "IncomingGroupChoices",
            Color = new Color(0, 0, 0, IncomingGroupPromptOpacity)
        };

        _incomingGroupChoices = prompt;
        AddChild(prompt);
        prompt.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        if (_groupDialogue is { } dialogue)
            MoveChild(dialogue, -1);

        AddChoice(DialogueAnswer.Yes, CampusResponse.Accepted);
        AddChoice(DialogueAnswer.No, CampusResponse.Refused);

        if (_activities.CanPardonGroupInvitation(_details.PlayerSeat))
            AddChoice(DialogueAnswer.Pardon, CampusResponse.Pardon);

        void AddChoice(DialogueAnswer option, CampusResponse answer)
        {
            Button button = CampusChoices.Answer(prompt, option);
            UiLayout.Anchor(button, LayoutPreset.Center);
            button.Pressed += () => invitation.Choose(answer);
        }
    }
}