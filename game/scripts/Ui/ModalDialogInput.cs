using Godot;

namespace AAReborn.Ui;

internal sealed partial class ModalDialogInput : Node
{
    private Window _dialog = null!;

    internal static void PopupCentered(Window dialog, Vector2I? size = null)
    {
        Window parentWindow = dialog.GetParent().GetWindow();

        if (parentWindow == dialog.GetTree().Root)
        {
            // An exclusive child blocks Godot's main-window close request as well as input.
            dialog.Exclusive = false;

            parentWindow.AddChild(new ModalDialogInput
            {
                _dialog = dialog,
                ProcessMode = ProcessModeEnum.Always
            }, false, InternalMode.Back);
        }

        dialog.PopupCentered(size);
    }

    public override void _Ready()
    {
        _dialog.VisibilityChanged += OnVisibilityChanged;
        _dialog.TreeExiting += StopBlocking;
    }

    public override void _ExitTree()
    {
        if (!IsInstanceValid(_dialog))
            return;

        _dialog.VisibilityChanged -= OnVisibilityChanged;
        _dialog.TreeExiting -= StopBlocking;
    }

    public override void _Input(InputEvent input)
    {
        GetViewport().SetInputAsHandled();
        Window activeDialog = _dialog.GetLastExclusiveWindow();

        if (!activeDialog.HasFocus())
            activeDialog.GrabFocus();
    }

    private void OnVisibilityChanged()
    {
        if (!_dialog.Visible)
            StopBlocking();
    }

    private void StopBlocking()
    {
        SetProcessInput(false);
        QueueFree();
    }
}