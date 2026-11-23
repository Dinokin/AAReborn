using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const double CaptionSecondsPerCharacter = 0.045;
    private const double MinimumCaptionDurationSeconds = 0.8;
    private const double MaximumCaptionDurationSeconds = 4;
    private const float IncomingGroupPromptOpacity = 0.5f;
    private const int GroupBefriendLineRow = 47;
    private const int FirstGroupInvitationRow = 39;
    private static readonly Rect2 IncomingGroupYesBounds = new(
        112,
        312,
        192,
        88);
    private static readonly Rect2 IncomingGroupNoBounds = new(
        928,
        312,
        280,
        88);
    private static readonly Rect2 IncomingGroupPardonBounds = new(
        544,
        528,
        192,
        72);

    private enum IncomingGroupChoiceArt
    {
        Yes = 10,
        No = 11,
        Pardon = 12,
    }

    private Control? _incomingGroupChoices;
    private double _incomingGroupCaptionRemaining;

    private bool CanOpenIncomingGroup(int actionId, int roomId)
    {
        bool relevantRoom = actionId == (int)CampusAction.GatherAround ? _room.Routes.GetExits(roomId).Contains(_currentRoom) : roomId == _currentRoom;

        return relevantRoom && CanNavigate && !_map.Visible &&
        !InDoorway && Travel.PursuitSeat is null && (!Travel.Walking ||
            !GameSettings.Instance.GetValue("additional", "disable_npc_to_pc_interruption").AsBool());
    }

    private void OpenIncomingGroup(CampusGroupTask group)
    {
        _activities.OpenGroupInvitation(group);
        _incomingGroupCaptionRemaining = 0;
        _playerActivity = true;
        StopWalking();
        if (group.ActionId != (int)CampusAction.GroupEncounter)
        {
            StopNpcVoice();
        }
        _hud.Hide();

        if (group.ActionId == (int)CampusAction.GroupEncounter)
        {
            return;
        }

        int initiatorSeat = group.Initiator;
        _world.SetMotion(initiatorSeat, new(false)
        {
            Action = group.ActionId,
            Gesture = CampusGesture.CallGroup
        });
        var member = _details.Roster[initiatorSeat];
        int invitationRow = group.ActionId == (int)CampusAction.GroupBefriend ? GroupBefriendLineRow : group.ActionId - (int)CampusAction.GroupStudyTogether + FirstGroupInvitationRow;
        if (CampusConversationLines.GroupLine(
            _details,
            member.Personality,
            invitationRow,
            group.SubjectSeat) is { } line)
        {
            var voice = CharacterVoice.LoadClip(Assets.Instance, line.Voice(member.Personality));
            double captionDuration = line.Caption.Length * CaptionSecondsPerCharacter;
            double readingDuration = Math.Clamp(captionDuration, MinimumCaptionDurationSeconds, MaximumCaptionDurationSeconds);
            double voiceDuration = voice?.GetLength() ?? 0;
            _incomingGroupCaptionRemaining = Math.Max(readingDuration, voiceDuration);
            ShowPlayerGroupLine(initiatorSeat, line.Caption, voice);
        }
    }

    private void StartPlayerEncounterGroupFall()
    {
        _avatar?.PlayGesture(CampusGesture.FightFall);
        _playerSlapPose = true;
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
        {
            CueRequested?.Invoke(CampusCue.Confirm);
        }

        if (invitation.Task.ActionId != (int)CampusAction.GroupEncounter)
        {
            _world.SetMotion(invitation.Task.Initiator, new(false));
        }
        _playerActivity = _autonomy?.AnswerIncomingGroup(invitation.Task, (int)reply.Response) == true;
        _hud.Show();
        RefreshHud();

        return true;
    }

    private bool MovePlayerForGroup(int destination)
    {
        ClearPlayerGroupLine();
        ClearPlayerGroupCall();
        if (_currentRoom == destination)
            return true;

        if (!QueueRoomRoute(destination))
            return false;

        Travel.ActivityDestination = destination;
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
            Color = new Color(
                0,
                0,
                0,
                IncomingGroupPromptOpacity)
        };
        _incomingGroupChoices = prompt;
        AddChild(prompt);
        prompt.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (_groupDialogue is { } dialogue)
        {
            MoveChild(dialogue, -1);
        }

        AddChoice(
            "Yes",
            CampusResponse.Accepted,
            IncomingGroupChoiceArt.Yes,
            IncomingGroupYesBounds);
        AddChoice(
            "No",
            CampusResponse.Refused,
            IncomingGroupChoiceArt.No,
            IncomingGroupNoBounds);
        if (_activities.CanPardonGroupInvitation(_details.PlayerSeat))
        {
            AddChoice(
                "Pardon",
                CampusResponse.Pardon,
                IncomingGroupChoiceArt.Pardon,
                IncomingGroupPardonBounds);
        }

        void AddChoice(
            string label,
            CampusResponse answer,
            IncomingGroupChoiceArt art,
            Rect2 bounds)
        {
            global::AAReborn.AssetLoading.Assets normalTextureAssets = Assets.Instance;
            string normalTextureFile = $"sp_05_{(int)art:00}_00.tga";
            var normal = normalTextureAssets.Texture(normalTextureFile);
            global::AAReborn.AssetLoading.Assets highlightTextureAssets = Assets.Instance;
            string highlightTextureFile = $"sp_05_{(int)art:00}_01.tga";
            var highlight = highlightTextureAssets.Texture(highlightTextureFile);
            var button = new TextureButton
            {
                Name = label,
                AccessibilityName = label,
                TextureNormal = normal,
                TextureHover = highlight,
                TextureFocused = highlight,
                IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale,
                Position = bounds.Position,
                Size = bounds.Size,
            };
            prompt.AddChild(button);
            button.Pressed += () => invitation.Choose(answer);
        }
    }
}
