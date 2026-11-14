using Godot;

public partial class CreatorScreen
{
    private void Undo()
    {
        _history.Undo();
        ReloadControls();
    }

    private void Redo()
    {
        _history.Redo();
        ReloadControls();
    }

    private void EndContinuousEdit()
    {
        _history.EndGesture();
        RefreshHistory();
    }

    public override void _Input(InputEvent input)
    {
        if (_saving)
        {
            GetViewport().SetInputAsHandled();

            return;
        }
        if (_history.Document is null || GetChildren().OfType<Window>().Any(
            w => w.Visible))
        {
            return;
        }

        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse)
        {
            if (mouse.Pressed)
            {
                _history.EndGesture();
                if (_continuousControls.Any(
                    c => IsInstanceValid(c) && c.IsVisibleInTree() &&
                    c.GetGlobalRect().HasPoint(c.GetGlobalMousePosition())))
                {
                    _history.BeginGesture();
                }
            }
            else
            {
                Callable.From(EndContinuousEdit).CallDeferred();
            }
        }
        if (input is not InputEventKey key)
        {
            return;
        }

        if (key.Pressed && !key.Echo && (key.CtrlPressed || key.MetaPressed))
        {
            if (key.Keycode == Key.Z)
            {
                if (key.ShiftPressed)
                {
                    Redo();
                }
                else
                {
                    Undo();
                }

                GetViewport().SetInputAsHandled();
            }
            else if (key.Keycode == Key.Y)
            {
                Redo();
                GetViewport().SetInputAsHandled();
            }
        }
        // Holding an arrow on a slider/spinner is one continuous edit too.
        if (key.Keycode is Key.Left or Key.Right or Key.Up or Key.Down or Key.Pageup or Key.Pagedown or Key.Home or Key.End)
        {
            var focus = GetViewport().GuiGetFocusOwner();
            if (focus is not null && _continuousControls.Any(
                c => IsInstanceValid(c) && (c == focus || c.IsAncestorOf(focus))))
            {
                if (key.Pressed)
                {
                    _history.BeginGesture();
                }
                else
                {
                    Callable.From(EndContinuousEdit).CallDeferred();
                }
            }
        }
    }
}
