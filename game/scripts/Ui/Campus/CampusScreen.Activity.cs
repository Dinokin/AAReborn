using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;
using AAReborn.Ui.Campus.Dialogue;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private enum ManualFightPhase
    {
        FadeOut = 0,
        Effect = 1,
        FadeIn = 2,
        Complete = 3
    }

    private enum ActivityResultRow
    {
        Chat = 118,
        Study = 122,
        MassageGiver = 134,
        MassageReceiver = 138,
        Lunch = 142,
        Special = 162
    }

    private const double FightFadeDuration = 0.5;
    private const double FightFadeRate = 2;
    private const int FightEffectSlot = 6;
    private const float PairedGestureMidpointWeight = 0.5f;
    private const int FirstEffortArtIndex = 10;
    private const double EffortChoiceTimeoutSeconds = 10;
    private const double ActivityResultHoldSeconds = 2;
    private const int ActivityResultRowsPerAction = 4;
    private const int FirstSpecialResultAction = (int)CampusAction.GroupStudyTogether;
    private const int LastSpecialResultAction = (int)CampusAction.GroupTakeRest;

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
    private CampusSocialOutcome? _fight;
    private CampusSocialOutcome? _fightResult;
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
        _fightResult = null;
        _fightPartnerWon = null;
        _fightStep = (int)ManualFightPhase.FadeOut;
        _playerActivity = true;
        PlayFightStance();
        _fightRemaining = FightFadeDuration;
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
        if (_fightStep is (int)ManualFightPhase.FadeOut or (int)ManualFightPhase.FadeIn && _fightFade is { } fade)
        {
            var fadeTarget = fade;
            double fadeProgress = _fightStep == (int)ManualFightPhase.FadeOut ? 1 - FightFadeRate * _fightRemaining : FightFadeRate * _fightRemaining;
            float alpha = (float)Math.Clamp(fadeProgress, 0, 1);
            fadeTarget.Color = new Color(
                0,
                0,
                0,
                alpha);
        }

        if (_fightRemaining > 0)
        {
            return true;
        }

        int player = _details.PlayerSeat;
        int partner = fight.InitiatorSeat == player ? fight.RecipientSeat : fight.InitiatorSeat;
        switch ((ManualFightPhase)(++_fightStep))
        {
            case ManualFightPhase.Effect:
                // 45CAD0 and 45CB40 use 500 ms fades and wait for effect slot 6.
                _fightRemaining = PlayActivitySound(FightEffectSlot);
                break;
            case ManualFightPhase.FadeIn:
                CompleteManualFightStep(fight, player, partner);
                break;
            case ManualFightPhase.FadeOut:
            case ManualFightPhase.Complete:
            default:
                FinishManualFight(fight, partner);
                break;
        }

        return true;
    }

    private void CompleteManualFightStep(CampusSocialOutcome fight, int player, int partner)
    {
        var social = GameSession.Instance.Social;
        int? winner = social.CompleteFight(fight);
        if (!winner.HasValue)
            return;

        _fightPartnerWon = winner == partner;
        if (winner == player)
        {
            _world.SetMotion(partner, new(false)
            {
                Action = (int)CampusAction.Fight,
                Partner = player,
                Gesture = CampusGesture.FightFall
            });
        }
        else
        {
            _avatar?.PlayGesture(CampusGesture.FightFall);
        }

        _fightRemaining = FightFadeDuration;
    }

    private void FinishManualFight(CampusSocialOutcome fight, int partner)
    {
        _fightResult = _fightPartnerWon.HasValue ? fight : null;
        _fight = null;
        _fightFade?.QueueFree();
        _fightFade = null;
        _playerActivity = false;
        if (_fightPartnerWon is not { } won || !OpenConversation(partner, fightResult: new(fight, won)))
        {
            _fightResult = null;
            _fightPartnerWon = null;
            GameSession.Instance.Social.Modules?.EndConversation(fight.InitiatorSeat, fight.RecipientSeat, fight.Action, CampusSocialState.Draw);
            _avatar?.ClearGesture();
            _world.SetMotion(partner, new(false));
        }

        RefreshHud();
    }

    private bool CloseManualFight(CampusConversation conversation)
    {
        if (conversation.FightResult is not { } fight)
        {
            return false;
        }

        int winner = fight.PartnerWon ? conversation.PartnerSeat : _details.PlayerSeat;
        _autonomy?.CompleteManualFight(fight.Outcome, winner);
        _fightResult = null;
        _fightPartnerWon = null;
        if (winner == _details.PlayerSeat)
        {
            _avatar?.ClearGesture();
        }
        else
        {
            _avatar?.PlayGesture(CampusGesture.FightFall);
            _playerSlapPose = true;
        }

        return true;
    }

    private void PlayFightStance()
    {
        int player = _details.PlayerSeat;
        var fight = _fight!;
        int partner = fight.InitiatorSeat == player ? fight.RecipientSeat : fight.InitiatorSeat;
        var social = GameSession.Instance.Social;
        var playerGesture = CampusMotion.FightStance(social.FightStyle(player));
        var partnerGesture = CampusMotion.FightStance(social.FightStyle(partner));
        _avatar?.PlayGesture(playerGesture);
        _world.SetMotion(partner, new(false)
        {
            Action = (int)CampusAction.Fight,
            Partner = player,
            Gesture = partnerGesture
        });
    }

    private double PlayActivitySound(int slot)
    {
        var assets = Assets.Instance;
        string file = $"dse_00_{slot:00}.wav";
        if (assets.Sound(file) is not { } stream)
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
        if (slot == FightEffectSlot && _fight is not null)
        {
            _manualFightEffect = player;
        }

        player.Play();

        return stream.GetLength();
    }

    private void StartPairedGesture(CampusSocialOutcome outcome)
    {
        bool isAcceptedAffection = outcome.Response == (int)CampusResponse.Accepted &&
            outcome.Action is >= (int)CampusAction.Caress and <= (int)CampusAction.Touch or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug;
        bool hasRefusalGesture = outcome.Response == (int)CampusResponse.Refused && CampusMotion.HasRefusal(outcome.Action);
        if (!isAcceptedAffection && !hasRefusalGesture)
        {
            return;
        }

        bool playerInitiated = outcome.InitiatorSeat == _details.PlayerSeat;
        int partner = playerInitiated ? outcome.RecipientSeat : outcome.InitiatorSeat;
        if (_avatar is null || _world.Location(partner) is not { } location || location.Room != _currentRoom)
        {
            return;
        }

        var initiatorMember = _details.Roster[outcome.InitiatorSeat];
        var recipientMember = _details.Roster[outcome.RecipientSeat];
        int difference = HeightCategory(initiatorMember) - HeightCategory(recipientMember);
        var pairedGestures = outcome.Response == (int)CampusResponse.Refused
            ? new CampusAffectionGestures(CampusGesture.RefusalFirst, CampusGesture.RefusalSecond)
            : CampusMotion.Affection(outcome.Action, difference, recipientMember.Gender);
        var playerGesture = playerInitiated ? pairedGestures.Initiator : pairedGestures.Recipient;
        var partnerGesture = playerInitiated ? pairedGestures.Recipient : pairedGestures.Initiator;
        AlignPairedGesture(
            outcome.Action,
            partner,
            playerGesture,
            partnerGesture,
            location.Pose,
            playerInitiated);
    }

    private void StopPairedGesture()
    {
        // The high quality conversation owns ordinary reply motion, including skipped replies.
        if (_gesturePose is { } pose)
        {
            RestorePairedGesture(pose);
        }
    }

    private void AlignPairedGesture(
        int actionId,
        int partner,
        CampusGesture playerGesture,
        CampusGesture partnerGesture,
        Transform3D partnerPose,
        bool playerInitiated)
    {
        //56DAD0 uses one midpoint;44 takes the initiator's facing, the other
        //paired gestures take the recipient's facing.
        _gesturePose = (partner, _actor.Transform, partnerPose);
        var origin = _actor.Position.Lerp(partnerPose.Origin, PairedGestureMidpointWeight);
        var actor = _actor;
        int affectionActionId = actionId;
        var initiatorFacing = playerInitiated ? _actor.Basis : partnerPose.Basis;
        var recipientFacing = playerInitiated ? partnerPose.Basis : _actor.Basis;
        bool refused = playerGesture is CampusGesture.RefusalFirst or CampusGesture.RefusalSecond;
        var facing = refused ? recipientFacing : CampusMotion.AffectionFacing(affectionActionId, initiatorFacing, recipientFacing);
        actor.Transform = new Transform3D(facing, origin);
        _world.Move(partner, _currentRoom, _actor.Transform);
        _avatar?.PlayGesture(playerGesture);
        _world.SetMotion(_details.PlayerSeat, new(false)
        {
            Action = actionId,
            Partner = partner,
            Gesture = playerGesture
        });
        _world.SetMotion(partner, new(false)
        {
            Action = actionId,
            Partner = _details.PlayerSeat,
            Gesture = partnerGesture
        });
    }

    private void RestorePairedGesture((int Partner, Transform3D PlayerPose, Transform3D PartnerPose) pose)
    {
        _gesturePose = null;
        _actor.Transform = pose.PlayerPose;
        _world.Move(pose.Partner, _currentRoom, pose.PartnerPose);
        _avatar?.ClearGesture();
        _world.SetMotion(_details.PlayerSeat, new(false));
        _world.SetMotion(pose.Partner, new(false));
    }

    private static int HeightCategory(RosterMember member)
    {
        return RosterCard.ReadCampusHeightCategory(member.NativeCard);
    }

    private void StartEffortPrompt(int actionId, int initiator, int recipient)
    {
        StartEffortPrompt(
            actionId,
            initiator,
            recipient,
            choice => _autonomy?.ChooseEffort(choice));
    }

    private void StartEffortPrompt(
        int actionId,
        int initiator,
        int recipient,
        Action<int> applyEffort)
    {
        // 59ED90 uses TriSelect mode 1 and defaults to the third choice after 10 seconds.
        _applyEffort = applyEffort;
        // Native AD0 is initialized to AD4: the readiness wait is already
        // satisfied here. The fade, not a second 2/4-second delay, gates UI.
        _effortElapsed = 0;
        if (actionId is (int)CampusAction.Massage or (int)CampusAction.RequestMassage)
        {
            bool playerInitiates = initiator == _details.PlayerSeat;
            bool playerIsGiver = playerInitiates != (actionId == (int)CampusAction.RequestMassage);
            int partner = playerInitiates ? recipient : initiator;
            if (_world.Location(partner) is { } location && location.Room == _currentRoom)
            {
                int massageActionId = actionId;
                int partnerSeatArgument = partner;
                global::AAReborn.Characters.Rendering.LowDetail.CampusGesture playerMassageGesture = playerIsGiver ? CampusGesture.MassageGive : CampusGesture.MassageReceive;
                global::AAReborn.Characters.Rendering.LowDetail.CampusGesture partnerMassageGesture = playerIsGiver ? CampusGesture.MassageReceive : CampusGesture.MassageGive;
                AlignPairedGesture(
                    massageActionId,
                    partnerSeatArgument,
                    playerMassageGesture,
                    partnerMassageGesture,
                    location.Pose,
                    playerIsGiver);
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
        for (int choiceIndex = 0; choiceIndex < EffortChoices.Length; choiceIndex++)
        {
            var choice = (CampusEffortChoice)choiceIndex;
            var (label, bounds) = EffortChoices[choiceIndex];
            global::AAReborn.AssetLoading.Assets normalArtAssets = Assets.Instance;
            string normalArtName = $"sp_05_{FirstEffortArtIndex + choiceIndex:00}_04.tga";
            var normal = normalArtAssets.Texture(normalArtName);
            global::AAReborn.AssetLoading.Assets highlightArtAssets = Assets.Instance;
            string highlightArtName = $"sp_05_{FirstEffortArtIndex + choiceIndex:00}_05.tga";
            var glow = highlightArtAssets.Texture(highlightArtName);
            var button = new TextureButton
            {
                Name = $"Choice{choiceIndex}",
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
            button.Pressed += () =>
            {
                int selectedChoice = (int)choice;
                ChooseEffort(selectedChoice);
            };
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
            if (_effortElapsed >= EffortChoiceTimeoutSeconds)
            {
                ChooseEffort((int)CampusEffortChoice.WorkNormally);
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

    private bool ShowActivityResult(int actionId, int initiator, int outcomeTier)
    {
        // Native result table starts at the per-action row in 59E550.
        int resultBaseRow = actionId switch
        {
            >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.ChatLewdTopics => (int)ActivityResultRow.Chat,
            >= (int)CampusAction.StudyTogether and <= (int)CampusAction.DoClubActivity => (int)ActivityResultRow.Study + (actionId - (int)CampusAction.StudyTogether) * ActivityResultRowsPerAction,
            (int)CampusAction.StudyAtHome => (int)ActivityResultRow.Study,
            (int)CampusAction.Massage => initiator == _details.PlayerSeat ? (int)ActivityResultRow.MassageGiver : (int)ActivityResultRow.MassageReceiver,
            (int)CampusAction.RequestMassage => initiator == _details.PlayerSeat ? (int)ActivityResultRow.MassageReceiver : (int)ActivityResultRow.MassageGiver,
            (int)CampusAction.HaveLunch or (int)CampusAction.TakeRest => (int)ActivityResultRow.Lunch + (actionId - (int)CampusAction.HaveLunch) * ActivityResultRowsPerAction,
            >= FirstSpecialResultAction and <= LastSpecialResultAction => (int)ActivityResultRow.Special + (actionId - FirstSpecialResultAction) * ActivityResultRowsPerAction,
            _ => -1,
        };
        if (resultBaseRow < 0)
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
        _activityResultRemaining = ActivityResultHoldSeconds;
        _activityPresentation!.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        global::Godot.Control resultPanel = panel;
        int resultTextRow = resultBaseRow + outcomeTier;
        AddActivityResultText(resultPanel, resultTextRow);
        _activityResultCue = outcomeTier + CampusEvents.ActivityResultEffectBaseSlot;

        return true;
    }

    private bool ProcessActivityResult(double delta)
    {
        if (_activityResult is not { } resultPanel)
        {
            return false;
        }

        if (!ActivityBlack)
        {
            return true;
        }

        if (!resultPanel.Visible)
        {
            resultPanel.Show();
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
            resultPanel.Hide();
            resultPanel.QueueFree();
            RevealActivity();
        }

        return true;
    }
}
