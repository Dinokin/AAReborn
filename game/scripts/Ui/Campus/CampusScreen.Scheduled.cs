using Godot;
using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;
using AAReborn.Ui.Campus.Dialogue;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    internal const double PeriodRevealSeconds = CampusEvents.RevealSeconds;
    private const int BellExcludedMorningPeriod = 0;
    private const int MaximumScheduledLines = 3;
    private const int ScheduledTextLeft = 280;
    private const int ScheduledTextTop = 632;
    private const int ScheduledTextPitch = 28;
    private const int ScheduledTextWidth = 1000;
    private const int ScheduledTextFontSize = 26;
    private const int ScheduledTextOutlineSize = 3;
    private const double MicrosecondsPerSecond = 1_000_000.0;
    private readonly CampusEvents _events = new();
    private ColorRect? _periodTransition;
    private Control? _scheduledEffort;
    private Control? _scheduledMessage;
    private int _periodNewcomerSeat = -1;
    private AudioStreamPlayer? _periodBell;
    private double _periodBellRemaining;
    private double _periodBellDuration;
    private double _periodBellElapsed;
    private ulong _periodBellStarted;
    private bool _periodBellCoversTransition;
    private bool PeriodContactLocked => _periodTransition is not null && _events.Phase is CampusEventPhase.FadingOut or CampusEventPhase.Revealing;

    private bool OffersScheduledEffort => CampusEvents.OffersEffort(Period) && !_world.SchoolDay.IsAbsentFromOuting(_details.PlayerSeat);

    private static bool AutoPlayer
    {
        get
        {
            return GameSession.EffectiveAutoPlayer;
        }
    }

    private void BeginPeriodTransition(bool manual)
    {
        if (_periodTransition is not null && _events.Phase == CampusEventPhase.Result)
        {
            GameSession.Instance.Social.CompleteScheduledPresentation();
        }

        StopWalking();
        StopNpcVoice();
        ClearPlayerGroupLine();
        StopPeriodBell();
        _periodBellCoversTransition = false;
        // 447E50 -> 448A50 plays slot4 once, excluding morning0/night9.
        if ((int)Period != BellExcludedMorningPeriod && Period != CampusPeriod.Home && Assets.Instance.Sound("dse_00_04.wav") is { } bell)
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
            _periodBellCoversTransition = _periodBellRemaining >= CampusEvents.PreparationSeconds + PeriodRevealSeconds;
            _periodBell.Play();
            _periodBellStarted = Time.GetTicksUsec();
        }
        _events.BeginPeriod(manual);
        ShowPeriodTransition().MouseFilter = MouseFilterEnum.Stop;
        RefreshHud();
        UpdateClassmateRing();
    }

    private ColorRect ShowPeriodTransition()
    {
        _periodTransition ??= new ColorRect
        {
            Name = "PeriodTransition",
            Color = Colors.Transparent,
        };
        if (_periodTransition.GetParent() is null)
        {
            AddChild(_periodTransition);
            _periodTransition.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        return _periodTransition;
    }

    private void ResumeScheduledPeriod(bool resultShown)
    {
        // Selecting the period's newcomer puts that seat first in the saved list.
        _periodNewcomerSeat = GameSession.Instance.Social.NewcomerSeats.FirstOrDefault(-1);
        _events.BeginPeriod(manual: false);
        SetScheduledPresentation(true);
        ShowPeriodTransition().MouseFilter = MouseFilterEnum.Ignore;
        if (resultShown)
        {
            ShowScheduledMessage(["Period complete. Click to continue."]);
        }
        else if (OffersScheduledEffort)
        {
            _events.AwaitEffort();
            ShowScheduledEffort();
        }
        else
        {
            ShowScheduledResult();
        }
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
        switch (_events.Phase)
        {
            case CampusEventPhase.FadingOut:
                return ProcessScheduledFadeOut(fade, delta);
            case CampusEventPhase.Revealing:
                return ProcessScheduledReveal(fade, delta);
            case CampusEventPhase.Effort:
                TickScheduledEffort(delta);
                break;
            case CampusEventPhase.Result:
                ProcessScheduledResult(delta);
                break;
            default:
                return true;
        }

        return true;
    }

    private bool ProcessScheduledFadeOut(ColorRect fade, double delta)
    {
        _events.Fade(delta);
        // 447F40 -> 449680: the period controller fades out over 1000 ms.
        var fadeTarget = fade;
        float alpha = (float)Math.Clamp(_events.TransitionElapsed, 0, 1);
        fadeTarget.Color = new Color(
            0,
            0,
            0,
            alpha);
        // Prepare cold room/model resources while the chime is still playing,
        // rather than adding their load time to its final800ms reveal.
        if (_events.NeedsPeriodPreparation)
        {
            var nextPeriod = NextRequestedPeriod();
            if (nextPeriod != CampusPeriod.Home)
            {
                using var entry = PreparePeriodRoom(nextPeriod);
                if (entry is null)
                {
                    StopPeriodBell();
                    _events.Cancel();
                    ClearScheduledControls();
                    fade.QueueFree();
                    _periodTransition = null;
                    RefreshHud();
                    UpdateClassmateRing();

                    return true;
                }

                PreparePeriodState(nextPeriod);
                ApplyPeriodRoom(nextPeriod, entry);
                _events.MarkPrepared(nextPeriod);
                UpdatePeriodBell(0);
            }
        }
        // Include the reveal within the chime instead of adding it afterward.
        if (_events.CanReveal(_periodBellRemaining))
        {
            ClearScheduledControls();
            AdvancePeriodCore(_events.ManualAdvance);
            if (_goingHome)
            {
                return true;
            }

            bool hasScheduledPresentation = !CampusSchedule.IsFreeTime(Period);
            SetScheduledPresentation(hasScheduledPresentation);
            _events.BeginReveal();
            if (OffersScheduledEffort)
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
        double revealDelta = _periodBellCoversTransition ? delta / Engine.TimeScale : delta;
        _events.Reveal(revealDelta, _periodBellCoversTransition ? _periodBellRemaining : null);

        TickScheduledEffort(delta);
        // 448000 -> 4495F0 uses a separate 800 ms reveal, not the paired-activity fade.
        var fadeTarget = fade;
        double revealProgress = 1 - _events.TransitionElapsed / PeriodRevealSeconds;
        float alpha = (float)Math.Clamp(revealProgress, 0, 1);
        fadeTarget.Color = new Color(
            0,
            0,
            0,
            alpha);
        if (_events.TransitionElapsed >= PeriodRevealSeconds)
        {
            StopPeriodBell();
            fade.MouseFilter = MouseFilterEnum.Ignore;
            if (CampusSchedule.IsFreeTime(Period))
            {
                EndPeriodTransition();
            }
            else if (OffersScheduledEffort && !_events.HasEffortChoice)
            {
                _events.AwaitEffort();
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
        if (_events.ResultExpired(delta, AutoPlayer))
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
            global::AAReborn.AssetLoading.Assets normalTextureAssets = Assets.Instance;
            string normalTextureFile = $"sp_05_{FirstEffortArtIndex + choiceIndex:00}_04.tga";
            var normal = normalTextureAssets.Texture(normalTextureFile);
            global::AAReborn.AssetLoading.Assets highlightTextureAssets = Assets.Instance;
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
        if (!OffersScheduledEffort || _events.HasEffortChoice)
        {
            return;
        }

        // 45FCC0 counts from the effort phase, including the outer reveal.
        if (_events.AutoChooseEffort(delta, AutoPlayer) is { } choice)
        {
            ChooseScheduledEffort((int)choice);
        }
    }

    private void ChooseScheduledEffort(int choice)
    {
        if (_scheduledEffort is not { } prompt || !_events.ChooseEffort(choice))
        {
            return;
        }

        prompt.Hide();
        prompt.QueueFree();
        _scheduledEffort = null;
        if (_events.Phase == CampusEventPhase.Effort)
        {
            ShowScheduledResult();
        }
    }

    private void ShowScheduledResult()
    {
        var table = Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_03.lst");
        string[] lines = [];
        if (_events.ResolveResult(GameSession.Instance, _details, Period, _periodNewcomerSeat) is { } result)
        {
            if (table is not null)
            {
                if (result.Announcement is { } announcement)
                    lines = CampusScheduledDialogue.Read(table, announcement);
                else if (result.TextRow is { } row)
                    lines = CampusScheduledDialogue.Read(table, row);
            }

            if (result.SoundSlot is { } sound)
                PlayActivitySound(sound);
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
        var font = ThemeDB.FallbackFont;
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
        _events.PresentResult();
        _periodClock.ScheduledResultShown = true;
    }

    private bool HandleScheduledInput(InputEvent input)
    {
        if (_periodTransition is null)
        {
            return false;
        }
        // 45FA10 consumes the native left-button input flag; back keys are not a result choice.
        bool advance = input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left };
        if (_events.Phase == CampusEventPhase.Result && advance)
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
        _periodBellElapsed += delta / Engine.TimeScale;
        double wallElapsed = (Time.GetTicksUsec() - _periodBellStarted) / MicrosecondsPerSecond;
        double bellDuration = _periodBellDuration;
        double bellElapsed = Math.Max(_periodBellElapsed, wallElapsed);
        double remaining = bellDuration - bellElapsed;
        _periodBellRemaining = Math.Max(0, remaining);
    }

    internal bool ContinuePeriodBell(Node continuationOwner)
    {
        if (_periodBell is not { } bell)
        {
            return false;
        }

        _periodBell = null;
        _periodBellRemaining = 0;
        bell.Reparent(continuationOwner);
        bell.Finished += bell.QueueFree;

        return true;
    }

    private void EndPeriodTransition()
    {
        ClearScheduledControls();
        _periodTransition?.QueueFree();
        _periodTransition = null;
        _periodClock.ScheduledResultShown = false;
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

        // DEVIATION: AAReborn refreshed a frame later; now the contact ring updates when the controls unlock. Reason: present the committed period immediately.
        UpdateClassmateRing();
    }
}
