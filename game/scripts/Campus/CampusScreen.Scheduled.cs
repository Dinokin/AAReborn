using Godot;

public partial class CampusScreen
{
    internal const double PeriodRevealSeconds = 0.8;
    private const double PeriodPreparationSeconds = 1;
    private const double AutomaticScheduledResultSeconds = 1;
    private const double ManualScheduledResultSeconds = 5;
    private const double AutomaticScheduledEffortSeconds = 1;
    private const int BellExcludedMorningPeriod = 0;
    private const int TeacherRemovedAnnouncementRow = 81;
    private const int MaximumScheduledLines = 3;
    private const int ScheduledTextLeft = 280;
    private const int ScheduledTextTop = 632;
    private const int ScheduledTextPitch = 28;
    private const int ScheduledTextWidth = 1000;
    private const int ScheduledTextFontSize = 26;
    private const int ScheduledTextOutlineSize = 3;
    private const double MicrosecondsPerSecond = 1_000_000.0;
    private enum ScheduledPhase
    {
        FadingOut = 0,
        Revealing = 1,
        Effort = 2,
        Result = 3
    }
    private ColorRect? _periodTransition;
    private Control? _scheduledEffort;
    private Control? _scheduledMessage;
    private ScheduledPhase _scheduledPhase;
    private double _transitionElapsed;
    private double _scheduledElapsed;
    private int? _scheduledChoice;
    private bool _scheduledManualAdvance;
    private int _periodNewcomerSeat = -1;
    private AudioStreamPlayer? _periodBell;
    private double _periodBellRemaining;
    private double _periodBellDuration;
    private double _periodBellElapsed;
    private ulong _periodBellStarted;
    private bool _periodAssetsPrepared;
    private bool _periodBellCoversTransition;

    private static bool HasScheduledEffort(CampusPeriod period)
    {
        return period is CampusPeriod.MorningLessons or CampusPeriod.AfternoonLessons or CampusPeriod.ClubActivity;
    }

    private static bool AutoPlayer
    {
        get
        {
            return CampusSocialRules.AdditionalFlag("pc_auto_mode");
        }
    }

    private void BeginPeriodTransition(bool manual)
    {
        if (_periodTransition is not null && _scheduledPhase == ScheduledPhase.Result)
        {
            ClassSaves.Instance.Social.CompleteScheduledPresentation();
        }

        StopWalking();
        StopNpcVoice();
        ClearPlayerGroupLine();
        StopPeriodBell();
        _periodAssetsPrepared = false;
        _periodBellCoversTransition = false;
        // 447E50 -> 448A50 plays slot4 once, excluding morning0/night9.
        if ((int)_period != BellExcludedMorningPeriod && _period != CampusPeriod.Home && Assets.Instance.Sound("dse_00_04.wav") is { } bell)
        {
            _periodBell = new AudioStreamPlayer
            {
                Name = "PeriodBell",
                Stream = bell,
                VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects"),
            };
            AddChild(_periodBell);
            _periodBellRemaining = bell.GetLength();
            _periodBellDuration = _periodBellRemaining;
            _periodBellElapsed = 0;
            _periodBellCoversTransition = _periodBellRemaining >= PeriodPreparationSeconds + PeriodRevealSeconds;
            _periodBell.Play();
            _periodBellStarted = Time.GetTicksUsec();
        }
        _scheduledManualAdvance = manual;
        _scheduledPhase = ScheduledPhase.FadingOut;
        _transitionElapsed = 0;
        _periodTransition ??= new ColorRect
        {
            Name = "PeriodTransition",
            Color = Colors.Transparent,
            MouseFilter = MouseFilterEnum.Stop,
        };
        if (_periodTransition.GetParent() is null)
        {
            AddChild(_periodTransition);
            _periodTransition.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }
        _periodTransition.MouseFilter = MouseFilterEnum.Stop;
        RefreshHud();
    }

    private bool ProcessScheduledPeriod(double delta)
    {
        if (_periodTransition is not { } fade)
        {
            return false;
        }
        // HomeRequested hands control to Title's scene fade. Keep this cover
        // until that owner discards campus, without advancing the calendar twice.
        if (_goingHome)
        {
            return true;
        }

        TickCampusSimulation(delta);
        UpdatePeriodBell(delta);
        TickScheduledPresentation(delta);
        switch (_scheduledPhase)
        {
            case ScheduledPhase.FadingOut:
                return ProcessScheduledFadeOut(fade, delta);
            case ScheduledPhase.Revealing:
                return ProcessScheduledReveal(fade, delta);
            case ScheduledPhase.Effort:
                TickScheduledEffort(delta);
                break;
            case ScheduledPhase.Result:
                ProcessScheduledResult(delta);
                break;
            default:
                return true;
        }

        return true;
    }

    private bool ProcessScheduledFadeOut(ColorRect fade, double delta)
    {
        _transitionElapsed += delta;
        // 447F40 -> 449680: the period controller fades out over 1000 ms.
        var fadeTarget = fade;
        float alpha = (float)Math.Clamp(_transitionElapsed, 0, 1);
        fadeTarget.Color = new Color(
            0,
            0,
            0,
            alpha);
        // Prepare cold room/model resources while the chime is still playing,
        // rather than adding their load time to its final800ms reveal.
        if (_transitionElapsed >= PeriodPreparationSeconds && !_periodAssetsPrepared)
        {
            var nextPeriod = NextRequestedPeriod();
            if (nextPeriod != CampusPeriod.Home)
            {
                PreparePeriodState(nextPeriod);
                ApplyPeriodRoom(nextPeriod);
                _periodAssetsPrepared = true;
                UpdatePeriodBell(0);
            }
        }
        // Include the reveal within the chime instead of adding it afterward.
        if (_transitionElapsed >= PeriodPreparationSeconds && _periodBellRemaining <= PeriodRevealSeconds)
        {
            ClearScheduledControls();
            AdvancePeriodCore(_scheduledManualAdvance);
            if (_goingHome)
            {
                return true;
            }

            bool hasScheduledPresentation = !CampusSchedule.IsFreeTime(_period);
            SetScheduledPresentation(hasScheduledPresentation);
            _scheduledChoice = null;
            _scheduledElapsed = 0;
            _transitionElapsed = 0;
            _scheduledPhase = ScheduledPhase.Revealing;
            if (HasScheduledEffort(_period))
            {
                ShowScheduledEffort();
                // TriSelect is live while the outer view reveals (45DD90 /
                // 45FCC0). Navigation and the campus HUD remain separately gated.
                fade.MouseFilter = MouseFilterEnum.Ignore;
            }
            global::Godot.Node transitionNode = fade;
            int lastChildIndex = GetChildCount() - 1;
            MoveChild(transitionNode, lastChildIndex);
        }

        return true;
    }

    private bool ProcessScheduledReveal(ColorRect fade, double delta)
    {
        _transitionElapsed += delta;
        if (_periodBellCoversTransition)
        {
            double previousElapsed = _transitionElapsed;
            double bellRevealElapsed = PeriodRevealSeconds - _periodBellRemaining;
            _transitionElapsed = Math.Max(previousElapsed, bellRevealElapsed);
        }

        TickScheduledEffort(delta);
        // 448000 -> 4495F0 uses a separate 800 ms reveal, not the paired-activity fade.
        var fadeTarget = fade;
        double revealProgress = 1 - _transitionElapsed / PeriodRevealSeconds;
        float alpha = (float)Math.Clamp(revealProgress, 0, 1);
        fadeTarget.Color = new Color(
            0,
            0,
            0,
            alpha);
        if (_transitionElapsed >= PeriodRevealSeconds)
        {
            StopPeriodBell();
            fade.MouseFilter = MouseFilterEnum.Ignore;
            if (CampusSchedule.IsFreeTime(_period))
            {
                EndPeriodTransition();
            }
            else if (HasScheduledEffort(_period) && _scheduledChoice is null)
            {
                _scheduledPhase = ScheduledPhase.Effort;
            }
            else
            {
                ShowScheduledResult();
            }
        }

        return true;
    }

    private void ProcessScheduledResult(double delta)
    {
        _scheduledElapsed += delta;
        // 45FA10: result input gate, or 5000 ms manual / 1000 ms auto-PC.
        if (_scheduledElapsed >= (AutoPlayer ? AutomaticScheduledResultSeconds : ManualScheduledResultSeconds))
        {
            BeginPeriodTransition(manual: false);
        }
    }

    private void ShowScheduledEffort()
    {
        _scheduledEffort = new Control
        {
            Name = "ScheduledEffort",
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_scheduledEffort);
        _scheduledEffort.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 46E470 mode 1 / TriSelect.lst; shared with voluntary effort.
        for (int choiceIndex = 0; choiceIndex < EffortChoices.Length; choiceIndex++)
        {
            int choice = choiceIndex;
            var (label, bounds) = EffortChoices[choiceIndex];
            global::Assets normalTextureAssets = Assets.Instance;
            string normalTextureFile = $"sp_05_{FirstEffortArtIndex + choiceIndex:00}_04.tga";
            var normal = normalTextureAssets.Texture(normalTextureFile);
            global::Assets highlightTextureAssets = Assets.Instance;
            string highlightTextureFile = $"sp_05_{FirstEffortArtIndex + choiceIndex:00}_05.tga";
            var glow = highlightTextureAssets.Texture(highlightTextureFile);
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
            _scheduledEffort.AddChild(button);
            button.Pressed += () => ChooseScheduledEffort(choice);
        }
        UpdateScheduledPresentation();
    }

    private void TickScheduledEffort(double delta)
    {
        if (!HasScheduledEffort(_period) || _scheduledChoice is not null)
        {
            return;
        }

        _scheduledElapsed += delta;
        // 45FCC0 counts from the effort phase, including the outer reveal.
        if (_scheduledElapsed >= (AutoPlayer ? AutomaticScheduledEffortSeconds : EffortChoiceTimeoutSeconds))
        {
            ChooseScheduledEffort((int)CampusEffortChoice.WorkNormally);
        }
    }

    private void ChooseScheduledEffort(int choice)
    {
        if (_scheduledEffort is not { } prompt || _scheduledChoice is not null ||
            _scheduledPhase is not (ScheduledPhase.Revealing or ScheduledPhase.Effort))
        {
            return;
        }

        _scheduledChoice = choice;
        prompt.Hide();
        prompt.QueueFree();
        _scheduledEffort = null;
        if (_scheduledPhase == ScheduledPhase.Effort)
        {
            ShowScheduledResult();
        }
    }

    private void ShowScheduledResult()
    {
        var table = Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_03.lst");
        string[] lines = [];
        if (_period == CampusPeriod.Homeroom)
        {
            var selection = ClassSaves.Instance.Social.SelectHomeroomAnnouncement(
                _details.Weekday,
                _details.CycleDay,
                CampusSocialState.Draw,
                _periodNewcomerSeat);
            if ((selection.Row == TeacherRemovedAnnouncementRow || selection.AdditionalRows.Contains(TeacherRemovedAnnouncementRow)) &&
                ClassSaves.Instance.RemovedMemberName(ClassSaves.TeacherSeat) is { } removedTeacher)
            {
                selection = selection with
                {
                    ReplacementName = removedTeacher
                };
            }

            if (table is not null)
            {
                lines = CampusScheduledMessages.Read(table, selection);
            }
        }
        else if (_period == CampusPeriod.Exam)
        {
            if (ClassSaves.Instance.Social.ApplyAssessment(_details.CycleDay) is { } assessment)
            {
                if (table is not null)
                {
                    lines = CampusScheduledMessages.Read(table, assessment.ResultRow);
                }

                PlayActivitySound(assessment.SoundSlot);
            }
        }
        else
        {
            var social = ClassSaves.Instance.Social;
            var period = _period;
            int effortChoice = _scheduledChoice ?? (int)CampusEffortChoice.WorkNormally;
            if (social.ApplyScheduledActivity(period, effortChoice) is { } outcome)
            {
                if (table is not null)
                {
                    lines = CampusScheduledMessages.Read(table, outcome.ResultRow);
                }

                if (outcome.PlayerOutcome >= 0)
                {
                    int resultSoundSlot = outcome.PlayerOutcome + ActivityResultEffectBaseSlot;
                    PlayActivitySound(resultSoundSlot);
                }
            }
        }

        ShowScheduledMessage(lines);
    }

    private void ShowScheduledMessage(string[] lines)
    {
        _scheduledMessage = new Control
        {
            Name = "ScheduledMessage",
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_scheduledMessage);
        _scheduledMessage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 471700 / 471E00: up to three simultaneous lines, including the actual desk-note advice.
        var font = GD.Load<Font>("res://game/themes/ui_font.tres");
        for (int lineIndex = 0; lineIndex < Math.Min(lines.Length, MaximumScheduledLines); lineIndex++)
        {
            float lineTop = ScheduledTextTop + ScheduledTextPitch * lineIndex;
            var caption = new Label
            {
                Name = $"Line{lineIndex}",
                Text = lines[lineIndex],
                Position = new(ScheduledTextLeft, lineTop),
                Size = new(ScheduledTextWidth, ScheduledTextPitch),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            // Keep the native line pitch with our shared Latin font. Its metrics
            // differ from MS Gothic, whose 26-pixel glyphs originally fit here.
            int fontSize = ScheduledTextFontSize;
            while (fontSize > 1 && (font.GetHeight(fontSize) > ScheduledTextPitch ||
                font.GetStringSize(
                    lines[lineIndex],
                    HorizontalAlignment.Left,
                    -1,
                    fontSize).X > ScheduledTextWidth))
            {
                fontSize--;
            }

            caption.AddThemeFontOverride("font", font);
            caption.AddThemeFontSizeOverride("font_size", fontSize);
            caption.AddThemeColorOverride("font_color", Colors.White);
            caption.AddThemeColorOverride("font_outline_color", Colors.Black);
            caption.AddThemeConstantOverride("outline_size", ScheduledTextOutlineSize);
            _scheduledMessage.AddChild(caption);
        }
        var transition = _periodTransition!;
        int lastChildIndex = GetChildCount() - 1;
        MoveChild(transition, lastChildIndex);
        _scheduledElapsed = 0;
        _scheduledPhase = ScheduledPhase.Result;
    }

    private bool HandleScheduledInput(InputEvent input)
    {
        if (_periodTransition is null)
        {
            return false;
        }
        // 45FA10 consumes the native left-button input flag; back keys are not a result choice.
        bool advance = input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left };
        if (_scheduledPhase == ScheduledPhase.Result && advance)
        {
            BeginPeriodTransition(manual: false);
            GetViewport().SetInputAsHandled();

            return true;
        }

        return false;
    }

    private void ClearScheduledControls()
    {
        _scheduledEffort?.Hide();
        _scheduledEffort?.QueueFree();
        _scheduledEffort = null;
        _scheduledMessage?.Hide();
        _scheduledMessage?.QueueFree();
        _scheduledMessage = null;
    }

    private void StopPeriodBell()
    {
        _periodBellRemaining = 0;
        if (_periodBell is not { } bell)
        {
            return;
        }

        _periodBell = null;
        bell.Stop();
        RemoveChild(bell);
        bell.QueueFree();
    }

    private void UpdatePeriodBell(double delta)
    {
        if (_periodBell is null)
        {
            return;
        }
        // Godot clamps frame delta after a loading stall. Keep an independent
        // monotonic clock from Play(), so that stall stays inside the chime.
        _periodBellElapsed += delta;
        double wallElapsed = (Time.GetTicksUsec() - _periodBellStarted) / MicrosecondsPerSecond;
        double bellDuration = _periodBellDuration;
        double bellElapsed = Math.Max(_periodBellElapsed, wallElapsed);
        double remaining = bellDuration - bellElapsed;
        _periodBellRemaining = Math.Max(0, remaining);
    }

    internal void ContinuePeriodBell(Node continuationOwner)
    {
        if (_periodBell is not { } bell)
        {
            return;
        }

        _periodBell = null;
        _periodBellRemaining = 0;
        bell.Reparent(continuationOwner);
        bell.Finished += bell.QueueFree;
    }

    private void EndPeriodTransition()
    {
        ClearScheduledControls();
        _periodTransition?.QueueFree();
        _periodTransition = null;
        RefreshHud();
        if (_skipClassEncounter is { } encounter)
        {
            _skipClassEncounter = null;
            var request = encounter with
            {
                EncounterRoom = _currentRoom
            };
            CampusEncounterRequest[] requests = [request];
            RequestEncounters(requests);
        }
    }
}
