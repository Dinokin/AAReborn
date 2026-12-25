using AAReborn.AssetLoading;
using AAReborn.Formats.Original;
using AAReborn.Storage.Saves;
using Godot;

namespace AAReborn.Ui.Menus;

internal enum TitleChoice
{
    NewGame = 0,
    LoadGame = 1,
    Config = 2,
    Quit = 3,
    Creator = 4,
    Poser = 5,
    Download = 6,
    Hardlinker = 7
}

public partial class TitleMenu : Control
{
    private const int LoadSlot = 1;
    internal const float RowHeightFraction = 1f / 12;
    internal const float RowWidthFraction = 0.219f;
    private const float RowLeft = 0.06f;
    private const float StackCenter = 0.54f;
    private const float RowPitch = RowHeightFraction * 1.05f;
    private const float CaptionFraction = 0.77f;
    private const double IntroDelay = .18;
    private const double IntroDuration = .41;
    private const double PageDuration = .32;
    private const double StaggerFraction = .16;
    private const float IntroTravel = 72;
    private const float PageTravel = 32;
    private const float HighlightScale = 1.045f;
    private const double HighlightDuration = .12;
    private static readonly StringName Cancel = "ui_cancel";
    private static readonly StringName NavigateNext = "ui_focus_next";
    private static readonly StringName NavigateUp = "ui_up";
    private static readonly StringName NavigateDown = "ui_down";
    private static readonly StringName NavigateLeft = "ui_left";
    private static readonly StringName NavigateRight = "ui_right";

    private static readonly Entry Back = new("common.back", "Back", Destination: Page.Root);

    private static readonly Entry[][] Pages =
    [
        [new Entry("title.start_game", "Start Game", Destination: Page.Start), new Entry("title.characters", "Characters", Destination: Page.Characters), new Entry("title.others", "Others", Destination: Page.Others), new Entry("title.exit", "Exit Game", TitleChoice.Quit)],
        [new Entry("title.new_game", "New Game", TitleChoice.NewGame), new Entry("title.load_game", "Load Game", TitleChoice.LoadGame), Back],
        [new Entry("title.character_creator", "Create", TitleChoice.Creator), new Entry("title.download", "Download", TitleChoice.Download), Back],
        [new Entry("title.settings", "Settings", TitleChoice.Config), new Entry("title.poser", "Poser", TitleChoice.Poser), new Entry("title.hardlinker", "Hardlinker", TitleChoice.Hardlinker), Back]
    ];

    private readonly Button[] _buttons = new Button[Pages[(int)Page.Root].Length];
    private readonly ShaderMaterial _highlight = new();
    private readonly ShaderMaterial _normal = new();
    private readonly ShaderMaterial _unavailable = new();
    private readonly Control[] _visuals = new Control[Pages[(int)Page.Root].Length];
    private Tween? _entrance;
    private FontVariation _font = null!;
    private Color _normalOutline;
    private Page _page;
    private Tween? _pulse;
    private Button? _returnFocus;
    private int _rootSlot;
    private int _selected;

    internal event Action<TitleChoice>? Chosen;
    internal event Action<bool>? PageChanged;

    public override void _Ready()
    {
        // DEVIATION: original used a fixed bitmap row; now stack text buttons in submenus. Reason: independent translation and scaling without changing the artwork.
        _unavailable.Shader = _normal.Shader = _highlight.Shader = GD.Load<Shader>("res://game/shaders/ui/title_button.gdshader");
        ClassSetupScreen.ApplyFillColors(_unavailable, Colors.Gray);

        _font = new FontVariation
        {
            BaseFont = GetThemeDefaultFont(),
            VariationEmbolden = 1.2f
        };

        var empty = new StyleBoxEmpty();
        float stackTop = StackCenter - (RowHeightFraction + (_buttons.Length - 1) * RowPitch) / 2;

        for (var index = 0; index < _buttons.Length; index++)
        {
            int slot = index;
            float top = stackTop + slot * RowPitch;

            var button = new Button
            {
                Name = $"Row{slot}",
                AnchorLeft = RowLeft,
                AnchorRight = RowLeft + RowWidthFraction,
                AnchorTop = top,
                AnchorBottom = top + RowHeightFraction
            };

            button.AddThemeStyleboxOverride("normal", empty);
            button.AddThemeStyleboxOverride("hover", empty);
            button.AddThemeStyleboxOverride("pressed", empty);
            button.AddThemeStyleboxOverride("disabled", empty);
            button.AddThemeStyleboxOverride("focus", empty);

            var fill = new ColorRect
            {
                Name = "Fill",
                MouseFilter = MouseFilterEnum.Ignore
            };

            var label = new Label
            {
                Name = "Caption",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Uppercase = true,
                ClipText = true,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                MaxLinesVisible = 2,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                MouseFilter = MouseFilterEnum.Ignore
            };

            label.AddThemeFontOverride("font", _font);
            label.AddThemeConstantOverride("outline_size", 4);
            label.AddThemeConstantOverride("shadow_offset_y", 2);

            // Animate only the artwork so a stationary pointer cannot cross a moving hit boundary.
            var visual = new Control
            {
                Name = "Visual",
                MouseFilter = MouseFilterEnum.Ignore,
                PivotOffsetRatio = Vector2.One / 2
            };

            _visuals[slot] = visual;
            button.AddChild(visual);
            visual.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            visual.AddChild(fill);
            fill.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            visual.AddChild(label);
            label.AnchorLeft = (1 - CaptionFraction) / 2;
            label.AnchorRight = (1 + CaptionFraction) / 2;
            label.AnchorBottom = 1;
            button.FocusEntered += () => Highlight(slot);
            button.MouseEntered += () => Highlight(slot);
            button.Pressed += () => Activate(slot);
            _buttons[slot] = button;
            AddChild(button);
        }

        Assets.Instance.Mounted += InstallationChanged;
        RefreshAppearance();
    }

    public override void _ExitTree()
    {
        Assets.Instance.Mounted -= InstallationChanged;
    }

    private void FitCaption(Label label)
    {
        float height = label.Size.Y;
        int preferred = Mathf.RoundToInt(height * 0.35f);
        float width = _font.GetStringSize(label.Text.ToUpperInvariant(), fontSize: preferred).X;
        float available = label.Size.X;
        int size = width <= available ? preferred : Math.Max(Mathf.RoundToInt(height * 0.23f), Mathf.FloorToInt(preferred * available / width));
        label.AddThemeFontSizeOverride("font_size", size);
    }

    private void InstallationChanged(OriginalSettingsFormat settings)
    {
        RefreshAppearance();
    }

    internal void RefreshAppearance()
    {
        UiAppearance? appearance = Assets.Instance.OpenedFiles is null ? null : Assets.Instance.Appearance;
        Color primary = appearance?.Primary ?? UiAppearance.DefaultPrimary;
        bool originalBlue = primary == UiAppearance.DefaultPrimary;
        _normalOutline = originalBlue ? new Color("1136ac") : primary.Darkened(.44f);
        ClassSetupScreen.ApplyFillColors(_normal, primary);
        ClassSetupScreen.ApplyFillColors(_highlight, primary, true);
        RefreshButtons();
    }

    private void RefreshButtons()
    {
        Entry[] entries = Pages[(int)_page];
        UiStrings strings = Assets.Instance.Strings;

        for (var index = 0; index < _buttons.Length; index++)
        {
            Button button = _buttons[index];
            button.Visible = index < entries.Length;

            if (!button.Visible)
                continue;

            Entry entry = entries[index];
            SetEnabled(button, entry.Choice.HasValue || entry.Destination.HasValue);
            string caption = strings.Get(entry.Key, entry.Label);
            button.AccessibilityName = caption;
            Label label = _visuals[index].GetNode<Label>("Caption");
            Color outline = button.Disabled ? Colors.DimGray : _normalOutline;
            label.AddThemeColorOverride("font_outline_color", outline);
            label.AddThemeColorOverride("font_shadow_color", outline);
            label.Text = caption;
            FitCaption(label);

            if (button.Disabled)
                _visuals[index].GetNode<ColorRect>("Fill").Material = _unavailable;
            else
                Paint(index, index == _selected);
        }

        RefreshLoadAvailability();
    }

    internal void PlayEntrance()
    {
        SlideIn(-IntroTravel, IntroDuration, IntroDelay, Tween.TransitionType.Cubic);
    }

    private void SlideIn(float travel, double duration, double delay, Tween.TransitionType easing)
    {
        _entrance?.Kill();
        _entrance = CreateTween().SetParallel().SetIgnoreTimeScale().SetTrans(easing).SetEase(Tween.EaseType.Out);

        for (var slot = 0; slot < _buttons.Length; slot++)
        {
            if (!_buttons[slot].Visible)
                continue;

            Control visual = _visuals[slot];
            visual.Position = new Vector2(travel, 0);
            visual.Modulate = Colors.Transparent;
            double start = delay + slot * duration * StaggerFraction;
            _entrance.TweenProperty(visual, "position:x", 0f, duration).SetDelay(start);
            _entrance.TweenProperty(visual, "modulate", Colors.White, duration).SetDelay(start);
        }
    }

    private void ShowPage(Page page, bool focus)
    {
        StopPulse();
        int selected = page == Page.Root ? _rootSlot : 0;
        _page = page;
        _returnFocus = null;
        _selected = selected;
        RefreshButtons();
        SlideIn(page == Page.Root ? -PageTravel : PageTravel, PageDuration, 0, Tween.TransitionType.Quad);

        if (focus)
            _buttons[selected].GrabFocus();
    }

    private static void SetEnabled(Button button, bool enabled)
    {
        button.Disabled = !enabled;
        button.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
        button.Modulate = enabled ? Colors.White : UiAppearance.DisabledTint;
    }

    private void Paint(int slot, bool selected)
    {
        Control visual = _visuals[slot];
        visual.GetNode<ColorRect>("Fill").Material = selected ? _highlight : _normal;
    }

    private void Highlight(int slot)
    {
        if (_selected == slot || _buttons[slot].Disabled)
            return;

        StopPulse();
        Paint(_selected, false);
        _selected = slot;
        Paint(slot, true);
        _pulse = CreateTween().SetIgnoreTimeScale().SetTrans(Tween.TransitionType.Sine);
        _pulse.TweenProperty(_visuals[slot], "scale", Vector2.One * HighlightScale, HighlightDuration);
        _pulse.TweenProperty(_visuals[slot], "scale", Vector2.One, HighlightDuration);
    }

    private void StopPulse()
    {
        _pulse?.Kill();
        _pulse = null;
        _visuals[_selected].Scale = Vector2.One;
    }

    private void Activate(int slot)
    {
        Entry entry = Pages[(int)_page][slot];

        if (entry.Destination is { } destination)
        {
            if (_page == Page.Root)
                _rootSlot = slot;

            ShowPage(destination, true);
            PageChanged?.Invoke(destination == Page.Root);

            return;
        }

        if (entry.Choice is not { } choice)
            return;

        if (choice == TitleChoice.LoadGame)
        {
            RefreshLoadAvailability();

            if (_buttons[slot].Disabled)
                return;
        }

        _returnFocus = _buttons[slot];
        Chosen?.Invoke(choice);
    }

    internal bool TryBack()
    {
        if (_page == Page.Root || !IsVisibleInTree() || !CanProcess())
            return false;

        ShowPage(Page.Root, true);
        PageChanged?.Invoke(true);

        return true;
    }

    internal void RefreshLoadAvailability()
    {
        if (_page != Page.Start)
            return;

        Button load = _buttons[LoadSlot];
        SetEnabled(load, ClassSaveStore.HasSaves());

        if (load.Disabled && _selected == LoadSlot)
            Highlight(0);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusIn && IsNodeReady() && Visible)
            RefreshLoadAvailability();
    }

    internal void RestoreFocus(bool mouseNavigation)
    {
        if (_returnFocus is null)
            return;

        if (!mouseNavigation)
        {
            Button focusButton = _returnFocus.Disabled ? _buttons[0] : _returnFocus;
            focusButton.GrabFocus();
        }

        _returnFocus = null;
    }

    internal void ReleasePointerFocus(InputEventMouse mouse)
    {
        // A focus exit cancels Godot's pending button press.
        if (mouse is InputEventMouseMotion motion && (motion.ButtonMask & MouseButtonMask.Left) == 0 && IsVisibleInTree() && CanProcess() && GetViewport().GuiGetFocusOwner() is Button button && IsAncestorOf(button))
            button.ReleaseFocus();
    }

    internal bool TryFocusNavigation(InputEvent input)
    {
        if (input is InputEventMouseMotion || !IsVisibleInTree() || !CanProcess())
            return false;

        if (input.IsActionPressed(Cancel))
            return TryBack();

        if (GetViewport().GuiGetFocusOwner() is not null || (!input.IsActionPressed(NavigateNext) && !input.IsActionPressed(NavigateUp) && !input.IsActionPressed(NavigateDown) && !input.IsActionPressed(NavigateLeft) && !input.IsActionPressed(NavigateRight)))
            return false;

        _buttons[_selected].GrabFocus();

        return true;
    }

    private enum Page
    {
        Root,
        Start,
        Characters,
        Others
    }

    private readonly record struct Entry(string Key, string Label, TitleChoice? Choice = null, Page? Destination = null);
}