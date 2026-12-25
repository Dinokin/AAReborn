using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const double CleanControlsIdleSeconds = 2;
    private const double CleanControlsFadeSeconds = 0.25;

    private readonly HBoxContainer _cleanControls = new()
    {
        Name = "CleanViewControls",
        Alignment = BoxContainer.AlignmentMode.Center,
        MouseFilter = MouseFilterEnum.Ignore,
        Visible = false
    };

    private double _cleanControlsTime;
    private Button _cleanPlay = null!;

    private void BuildCleanViewControls()
    {
        _editorUi.VisibilityChanged += RefreshPausedFacePreview;
        AddChild(_cleanControls);
        _cleanControls.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        _cleanControls.GrowVertical = GrowDirection.Begin;
        _cleanControls.OffsetTop = _cleanControls.OffsetBottom = -CreatorScreen.FloatingInset;
        var panel = new PanelContainer();
        _cleanControls.AddChild(panel);
        HBoxContainer row = CreatorScreen.ToolbarRow(panel);
        _cleanPlay = CreatorScreen.ToolbarAction(row, "Play", "play", TogglePerformance);
        _cleanPlay.Visible = false;
        CreatorScreen.ToolbarAction(row, "Show UI", "eye", ShowEditorUi);
    }

    private void HideEditorUi()
    {
        EndInteraction();
        GetViewport().GuiReleaseFocus();
        _editor.CullMask &= ~EditorLayer;
        _editorUi.Hide();
        ShowWorkspace(false);
        RevealCleanControls();
    }

    private void ShowEditorUi()
    {
        _cleanControls.Hide();
        _editor.CullMask |= EditorLayer;
        _editorUi.Show();
        ShowWorkspace(true);
        PresentGizmo();
    }

    private void RevealCleanControls()
    {
        if (_cleanControlsTime < CleanControlsFadeSeconds)
            _cleanControls.Modulate = Colors.White;

        _cleanControlsTime = CleanControlsIdleSeconds + CleanControlsFadeSeconds;
        _cleanControls.Show();
    }

    private void FadeCleanControls(double delta)
    {
        _cleanControlsTime -= delta;

        if (_cleanControlsTime <= 0)
            _cleanControls.Hide();
        else if (_cleanControlsTime < CleanControlsFadeSeconds)
            _cleanControls.Modulate = new Color(1, 1, 1, (float)(_cleanControlsTime / CleanControlsFadeSeconds));
    }

    private void CleanViewInput(InputEvent input)
    {
        if (input is InputEventMouseMotion)
        {
            RevealCleanControls();

            return;
        }

        if (input is not InputEventKey { Keycode: Key.Escape or Key.Space } key)
            return;

        GetViewport().SetInputAsHandled();

        if (!key.Pressed || key.Echo)
            return;

        if (key.Keycode == Key.Escape)
        {
            ShowEditorUi();
        }
        else if (_cleanPlay.Visible)
        {
            TogglePerformance();
            RevealCleanControls();
        }
    }
}