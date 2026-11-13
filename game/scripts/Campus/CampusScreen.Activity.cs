using Godot;

public partial class CampusScreen
{
    private static readonly (string Label, Rect2 Bounds)[] EffortChoices =
    [
        ("Work hard", new(
            112,
            312,
            192,
            88)),
        ("Work quick", new(
            928,
            312,
            280,
            88)),
        ("Work normally", new(
            544,
            528,
            192,
            72)),
    ];

    private Control? _effortPrompt;
    private double _effortElapsed;
    private Action<int>? _applyEffort;
    private (int Partner, Transform3D PlayerPose, Transform3D PartnerPose)? _gesturePose;
    private double _gestureRemaining;
    private CampusSocialOutcome? _fight;
    private ColorRect? _fightFade;
    private bool? _fightPartnerWon;
    private int _fightStep;
    private double _fightRemaining;
    private Control? _activityResult;
    private double _activityResultRemaining;
    private int? _activityResultCue;

    private void StartFight(CampusSocialOutcome outcome)
    {
        _fight = outcome;
        _fightStep = 0;
        _playerActivity = true;
        PlayFightStance();
        _fightRemaining = 0.5;
        _fightFade = new ColorRect
        {
            Name = "FightFade",
            Color = Colors.Transparent
        };
        AddChild(_fightFade);
        _fightFade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private bool ProcessFight(double delta)
    {
        if (_fight is not { } fight)
        {
            return false;
        }

        _fightRemaining -= delta;
        if (_fightStep is 0 or 2 && _fightFade is { } fade)
        {
            fade.Color = new Color(
                0,
                0,
                0,
                (float)Math.Clamp(_fightStep == 0 ? 1 - 2 * _fightRemaining : 2 * _fightRemaining, 0, 1));
        }

        if (_fightRemaining > 0)
        {
            return true;
        }

        int player = _details.PlayerSeat;
        int partner = fight.InitiatorSeat == player ? fight.RecipientSeat : fight.InitiatorSeat;
        switch (++_fightStep)
        {
            case 1:
                // 45CAD0 and 45CB40 use 500 ms fades and wait for effect slot 6.
                _fightRemaining = PlayActivitySound(6);
                break;
            case 2:
                if (ClassSaves.Instance.Social.CompleteFight(fight) is not { } winner)
                {
                    break;
                }

                _fightPartnerWon = winner == partner;
                if (winner == player)
                {
                    _population.SetMotion(
                        partner,
                        false,
                        action: 34,
                        partner: player,
                        gesture: CampusGesture.FightFall);
                }
                else
                {
                    _avatar?.PlayGesture(CampusGesture.FightFall);
                }

                _fightRemaining = 0.5;
                break;
            default:
                _fight = null;
                _fightFade?.QueueFree();
                _fightFade = null;
                _avatar?.ClearGesture();
                _population.SetMotion(partner, false);
                _playerActivity = false;
                if (_fightPartnerWon is { } won)
                {
                    OpenConversation(partner, fightWon: won);
                }

                _fightPartnerWon = null;
                RefreshHud();
                break;
        }

        return true;
    }

    private void PlayFightStance()
    {
        int player = _details.PlayerSeat;
        var fight = _fight!;
        int partner = fight.InitiatorSeat == player ? fight.RecipientSeat : fight.InitiatorSeat;
        var social = ClassSaves.Instance.Social;
        var playerGesture = (CampusGesture)(43 + 2 * social.FightStyle(player));
        var partnerGesture = (CampusGesture)(43 + 2 * social.FightStyle(partner));
        _avatar?.PlayGesture(playerGesture);
        _population.SetMotion(
            partner,
            false,
            action: 34,
            partner: player,
            gesture: partnerGesture);
    }

    private double PlayActivitySound(int slot)
    {
        if (Assets.Instance.Sound($"dse_00_{slot:00}.wav") is not { } stream)
        {
            return 0;
        }

        var player = new AudioStreamPlayer
        {
            Stream = stream,
            VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects")
        };
        player.Finished += player.QueueFree;
        AddChild(player);
        if (slot == 6 && _fight is not null)
        {
            _manualFightEffect = player;
        }

        player.Play();

        return stream.GetLength();
    }

    private void StartPairedGesture(CampusSocialOutcome outcome)
    {
        bool playerInitiated = outcome.InitiatorSeat == _details.PlayerSeat;
        int partner = playerInitiated ? outcome.RecipientSeat : outcome.InitiatorSeat;
        if (_avatar is null || !_population.TryGetLocation(partner, out var location) || location.Room != _currentRoom)
        {
            return;
        }

        var initiatorMember = _details.Roster[outcome.InitiatorSeat];
        var recipientMember = _details.Roster[outcome.RecipientSeat];
        int difference = HeightCategory(initiatorMember) - HeightCategory(recipientMember);
        var (initiator, recipient) = CampusMotion.Affection(outcome.Action, difference, recipientMember.Gender);
        var playerGesture = playerInitiated ? initiator : recipient;
        var partnerGesture = playerInitiated ? recipient : initiator;
        _gestureRemaining = Math.Max(_avatar.GestureDuration(playerGesture), _population.GestureDuration(partner, partnerGesture));
        if (_gestureRemaining <= 0)
        {
            return;
        }

        AlignPairedGesture(
            outcome.Action,
            partner,
            playerGesture,
            partnerGesture,
            location.Pose,
            playerInitiated);
        _playerActivity = true;
    }

    private bool ProcessPairedGesture(double delta)
    {
        if (_gesturePose is not { } pose)
        {
            return false;
        }

        _gestureRemaining -= delta;
        if (_gestureRemaining <= 0)
        {
            RestorePairedGesture(pose);
            _playerActivity = false;
            RefreshHud();
        }

        return true;
    }

    private void AlignPairedGesture(
        int action,
        int partner,
        CampusGesture playerGesture,
        CampusGesture partnerGesture,
        Transform3D partnerPose,
        bool playerInitiated)
    {
        //56DAD0 uses one midpoint;44 takes the initiator's facing, the other
        //paired gestures take the recipient's facing.
        _gesturePose = (partner, _actor.Transform, partnerPose);
        var origin = _actor.Position.Lerp(partnerPose.Origin, 0.5f);
        _actor.Transform = new Transform3D(CampusMotion.AffectionFacing(action,
            playerInitiated ? _actor.Basis : partnerPose.Basis,
            playerInitiated ? partnerPose.Basis : _actor.Basis), origin);
        _population.Move(partner, _currentRoom, _actor.Transform);
        _avatar?.PlayGesture(playerGesture);
        _population.SetMotion(
            partner,
            false,
            action: action,
            partner: _details.PlayerSeat,
            gesture: partnerGesture);
    }

    private void RestorePairedGesture((int Partner, Transform3D PlayerPose, Transform3D PartnerPose) pose)
    {
        _gesturePose = null;
        _actor.Transform = pose.PlayerPose;
        _population.Move(pose.Partner, _currentRoom, pose.PartnerPose);
        _avatar?.ClearGesture();
        _population.SetMotion(pose.Partner, false);
    }

    private static int HeightCategory(RosterMember member)
    {
        return CampusMotion.HeightCategory(member);
    }

    private void StartEffortPrompt(int action, int initiator, int recipient)
    {
        StartEffortPrompt(
            action,
            initiator,
            recipient,
            choice => _autonomy?.ChooseEffort(choice));
    }

    private void StartEffortPrompt(
        int action,
        int initiator,
        int recipient,
        Action<int> applyEffort)
    {
        // 59ED90 uses TriSelect mode 1 and defaults to the third choice after 10 seconds.
        _applyEffort = applyEffort;
        // Native AD0 is initialized to AD4: the readiness wait is already
        // satisfied here. The fade, not a second 2/4-second delay, gates UI.
        _effortElapsed = 0;
        if (action == 23)
        {
            bool playerGives = initiator == _details.PlayerSeat;
            int partner = playerGives ? recipient : initiator;
            if (_population.TryGetLocation(partner, out var location) && location.Room == _currentRoom)
            {
                AlignPairedGesture(
                    action,
                    partner,
                    playerGives ? CampusGesture.MassageGive : CampusGesture.MassageReceive,
                    playerGives ? CampusGesture.MassageReceive : CampusGesture.MassageGive,
                    location.Pose,
                    playerGives);
            }
        }
        BeginActivityPresentation();
        _effortPrompt = new Control
        {
            Name = "ActivityEffort",
            MouseFilter = MouseFilterEnum.Stop,
            Visible = false
        };
        _activityPresentation!.AddChild(_effortPrompt);
        _effortPrompt.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        for (int index = 0; index < EffortChoices.Length; index++)
        {
            int choice = index;
            var (label, bounds) = EffortChoices[index];
            var normal = Assets.Instance.Texture($"sp_05_{10 + index:00}_04.tga");
            var glow = Assets.Instance.Texture($"sp_05_{10 + index:00}_05.tga");
            var button = new TextureButton
            {
                Name = $"Choice{index}",
                AccessibilityName = label,
                TextureNormal = normal,
                TextureHover = glow,
                TextureFocused = glow,
                IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale,
                Position = bounds.Position,
                Size = bounds.Size,
            };
            _effortPrompt.AddChild(button);
            button.Pressed += () => ChooseEffort(choice);
        }
    }

    private bool ProcessEffortPrompt(double delta)
    {
        if (_effortPrompt is not { } prompt)
        {
            return false;
        }

        if (!ActivityBlack)
        {
            return true;
        }

        if (!prompt.Visible)
        {
            prompt.Show();
        }
        else
        {
            _effortElapsed += delta;
            if (_effortElapsed >= 10)
            {
                ChooseEffort(2);
            }
        }

        return true;
    }

    private void ChooseEffort(int choice)
    {
        if (_effortPrompt is not { Visible: true } prompt)
        {
            return;
        }

        _effortPrompt = null;
        prompt.Hide();
        prompt.QueueFree();
        if (_gesturePose is { } pose)
        {
            RestorePairedGesture(pose);
        }

        var applyEffort = _applyEffort;
        _applyEffort = null;
        applyEffort?.Invoke(choice);
    }

    private bool ShowActivityResult(int action, int initiator, int outcome)
    {
        // Native result table starts at the per-action row in 59E550.
        int baseRow = action switch
        {
            >= 15 and <= 19 => 118,
            >= 20 and <= 22 => 122 + (action - 20) * 4,
            31 => 122,
            23 => initiator == _details.PlayerSeat ? 134 : 138,
            25 or 26 => 142 + (action - 25) * 4,
            >= 53 and <= 57 => 162 + (action - 53) * 4,
            _ => -1,
        };
        if (baseRow < 0)
        {
            return false;
        }

        BeginActivityPresentation();
        var panel = new Control
        {
            Name = "ActivityOutcome",
            Visible = false
        };
        _activityResult = panel;
        _activityResultRemaining = 2;
        _activityPresentation!.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddActivityResultText(panel, baseRow + outcome);
        _activityResultCue = outcome + 8;

        return true;
    }

    private bool ProcessActivityResult(double delta)
    {
        if (_activityResult is not { } result)
        {
            return false;
        }

        if (!ActivityBlack)
        {
            return true;
        }

        if (!result.Visible)
        {
            result.Show();
            if (_activityResultCue is { } cue)
            {
                PlayActivitySound(cue);
            }

            _activityResultCue = null;
        }
        _activityResultRemaining -= delta;
        if (_activityResultRemaining <= 0)
        {
            _activityResult = null;
            result.Hide();
            result.QueueFree();
            RevealActivity();
        }

        return true;
    }
}
