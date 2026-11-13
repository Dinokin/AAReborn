using Godot;

public partial class CampusScreen
{
    private CampusGroupTask? _incomingGroup;
    private Control? _incomingGroupChoices;
    private double _incomingGroupTime;
    private int? _incomingGroupResponse;

    private bool CanOpenIncomingGroup(int room)
    {
        return room == _currentRoom && CanNavigate && !_map.Visible &&
        !InDoorway && _pursuitSeat is null && (_waypoints.Count == 0 ||
            !GameSettings.Instance.GetValue("additional", "disable_npc_to_pc_interruption").AsBool());
    }

    private void OpenIncomingGroup(CampusGroupTask group)
    {
        _incomingGroup = group;
        _incomingGroupResponse = null;
        _incomingGroupTime = 0;
        _playerActivity = true;
        StopWalking();
        StopNpcVoice();
        _hud.Hide();

        int seat = group.Initiator;
        var member = _details.Roster[seat];
        int row = group.Action == 61 ? 47 : group.Action - 53 + 39;
        if (CampusConversationLines.GroupLine(
            _details,
            member.Personality,
            row,
            group.SubjectSeat) is { } line)
        {
            var voice = line.LoadVoice(member.Personality);
            _incomingGroupTime = Math.Max(Math.Clamp(line.Caption.Length * 0.045, 0.8, 4), voice?.GetLength() ?? 0);
            ShowPlayerGroupLine(seat, line.Caption, voice);
        }
    }

    private bool ProcessIncomingGroup(double delta)
    {
        if (_incomingGroup is not { } group)
        {
            return false;
        }

        _incomingGroupTime -= delta;
        if (_incomingGroupChoices is null)
        {
            if (_incomingGroupTime <= 0)
            {
                ShowIncomingGroupChoices();
            }

            return true;
        }

        // 5A0720 gives the timeout priority and uses No even when Pardon is available.
        int? response = _incomingGroupTime <= 0 ? 0 : _incomingGroupResponse;
        if (response is null)
        {
            return true;
        }

        _incomingGroup = null;
        _incomingGroupChoices.Hide();
        _incomingGroupChoices.QueueFree();
        _incomingGroupChoices = null;
        ClearPlayerGroupLine();
        if (_incomingGroupTime > 0)
        {
            CueRequested?.Invoke(CampusCue.Confirm);
        }

        _playerActivity = _autonomy?.AnswerIncomingGroup(group, response.Value) == true;
        _hud.Show();
        RefreshHud();

        return true;
    }

    private bool MovePlayerForGroup(int destination)
    {
        ClearPlayerGroupLine();
        ClearPlayerGroupCall();

        return _currentRoom == destination || QueueRoomRoute(destination);
    }

    private void ShowIncomingGroupChoices()
    {
        _incomingGroupTime = 10;
        var prompt = new ColorRect
        {
            Name = "IncomingGroupChoices",
            Color = new Color(
                0,
                0,
                0,
                0.5f)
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
            1,
            10,
            new(
                112,
                312,
                192,
                88));
        AddChoice(
            "No",
            0,
            11,
            new(
                928,
                312,
                280,
                88));
        if (ClassSaves.Instance.Social.HasTrait(_details.PlayerSeat, 34))
        {
            AddChoice(
                "Pardon",
                2,
                12,
                new(
                    544,
                    528,
                    192,
                    72));
        }

        void AddChoice(
            string label,
            int answer,
            int art,
            Rect2 bounds)
        {
            var normal = Assets.Instance.Texture($"sp_05_{art:00}_00.tga");
            var highlight = Assets.Instance.Texture($"sp_05_{art:00}_01.tga");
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
            button.Pressed += () => _incomingGroupResponse ??= answer;
        }
    }
}
