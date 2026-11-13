using Godot;

public partial class CampusScreen
{
    internal const double PeriodRevealSeconds = 0.8;
    private enum ScheduledPhase
    {
        FadingOut, Revealing, Effort, Result
    }
    private ColorRect? _periodTransition;
    private Control? _scheduledEffort;
    private Control? _scheduledMessage;
    private ScheduledPhase _scheduledPhase;
    private double _transitionElapsed;
    private double _scheduledElapsed;
    private int? _scheduledChoice;
    private bool _scheduledManualAdvance;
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
        StopWalking();
        StopNpcVoice();
        ClearPlayerGroupLine();
        StopPeriodBell();
        _periodAssetsPrepared = false;
        _periodBellCoversTransition = false;
        // 447E50 -> 448A50 plays slot4 once, excluding morning0/night9.
        if ((int)_period != 0 && _period != CampusPeriod.Home && Assets.Instance.Sound("dse_00_04.wav") is { } bell)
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
            _periodBellCoversTransition = _periodBellRemaining >= 1 + PeriodRevealSeconds;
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

        UpdatePeriodBell(delta);
        TickScheduledPresentation(delta);
        if (_scheduledPhase == ScheduledPhase.FadingOut)
        {
            _transitionElapsed += delta;
            // 447F40 -> 449680: the period controller fades out over 1000 ms.
            fade.Color = new Color(
                0,
                0,
                0,
                (float)Math.Clamp(_transitionElapsed, 0, 1));
            // Prepare cold room/model resources while the chime is still playing,
            // rather than adding their load time to its final800ms reveal.
            if (_transitionElapsed >= 1 && !_periodAssetsPrepared)
            {
                var next = CampusSchedule.Next(_period, _details.Weekday, _details.CycleDay);
                if (next != CampusPeriod.Home)
                {
                    PreparePeriodState(next);
                    ApplyPeriodRoom(next);
                    _periodAssetsPrepared = true;
                    UpdatePeriodBell(0);
                }
            }
            // Include the reveal within the chime instead of adding it afterward.
            if (_transitionElapsed >= 1 && _periodBellRemaining <= PeriodRevealSeconds)
            {
                ClearScheduledControls();
                AdvancePeriodCore(_scheduledManualAdvance);
                if (_goingHome)
                {
                    return true;
                }

                SetScheduledPresentation(!CampusSchedule.IsFreeTime(_period));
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
                MoveChild(fade, GetChildCount() - 1);
            }

            return true;
        }

        if (_scheduledPhase == ScheduledPhase.Revealing)
        {
            _transitionElapsed += delta;
            if (_periodBellCoversTransition)
            {
                _transitionElapsed = Math.Max(_transitionElapsed, PeriodRevealSeconds - _periodBellRemaining);
            }

            TickScheduledEffort(delta);
            // 448000 -> 4495F0 uses a separate 800 ms reveal, not the paired-activity fade.
            fade.Color = new Color(
                0,
                0,
                0,
                (float)Math.Clamp(1 - _transitionElapsed / PeriodRevealSeconds, 0, 1));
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

        if (_scheduledPhase == ScheduledPhase.Effort)
        {
            TickScheduledEffort(delta);
        }
        else if (_scheduledPhase == ScheduledPhase.Result)
        {
            _scheduledElapsed += delta;
            // 45FA10: result input gate, or 5000 ms manual / 1000 ms auto-PC.
            if (_scheduledElapsed >= (AutoPlayer ? 1 : 5))
            {
                BeginPeriodTransition(manual: false);
            }
        }

        return true;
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
        if (_scheduledElapsed >= (AutoPlayer ? 1 : 10))
        {
            ChooseScheduledEffort(2);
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
            var selection = ClassSaves.Instance.Social.SelectHomeroomAnnouncement(_details.Weekday, _details.CycleDay,
                CampusSocialState.Draw);
            if ((selection.Row == 81 || selection.AdditionalRows.Contains(81)) &&
                ClassSaves.Instance.RemovedMemberName(24) is { } removedTeacher)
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
        else if (ClassSaves.Instance.Social.ApplyScheduledActivity(_period, _scheduledChoice ?? 2) is { } outcome)
        {
            if (table is not null)
            {
                lines = CampusScheduledMessages.Read(table, outcome.ResultRow);
            }

            if (outcome.PlayerOutcome >= 0)
            {
                PlayActivitySound(outcome.PlayerOutcome + 8);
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
        for (int index = 0; index < Math.Min(lines.Length, 3); index++)
        {
            var caption = new Label
            {
                Name = $"Line{index}",
                Text = lines[index],
                Position = new(280, 632 + 28 * index),
                Size = new(1000, 28),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            // Keep the native line pitch with our shared Latin font. Its metrics
            // differ from MS Gothic, whose 26-pixel glyphs originally fit here.
            int fontSize = 26;
            while (fontSize > 1 && (font.GetHeight(fontSize) > 28 ||
                font.GetStringSize(
                    lines[index],
                    HorizontalAlignment.Left,
                    -1,
                    fontSize).X > 1000))
            {
                fontSize--;
            }

            caption.AddThemeFontOverride("font", font);
            caption.AddThemeFontSizeOverride("font_size", fontSize);
            caption.AddThemeColorOverride("font_color", Colors.White);
            caption.AddThemeColorOverride("font_outline_color", Colors.Black);
            caption.AddThemeConstantOverride("outline_size", 3);
            _scheduledMessage.AddChild(caption);
        }
        MoveChild(_periodTransition!, GetChildCount() - 1);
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
        double wallElapsed = (Time.GetTicksUsec() - _periodBellStarted) / 1_000_000.0;
        _periodBellRemaining = Math.Max(0, _periodBellDuration - Math.Max(_periodBellElapsed, wallElapsed));
    }

    internal void ContinuePeriodBell(Node owner)
    {
        if (_periodBell is not { } bell)
        {
            return;
        }

        _periodBell = null;
        _periodBellRemaining = 0;
        bell.Reparent(owner);
        bell.Finished += bell.QueueFree;
    }

    private void EndPeriodTransition()
    {
        ClearScheduledControls();
        _periodTransition?.QueueFree();
        _periodTransition = null;
        RefreshHud();
    }
}
