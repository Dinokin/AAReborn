using AAReborn.Characters.Appearance;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private void Undo()
    {
        if (_photoPanel is null)
            ApplyHistory(_history.Undo);
        else
            StepPhotoHistory(-1);
    }

    private void Redo()
    {
        if (_photoPanel is null)
            ApplyHistory(_history.Redo);
        else
            StepPhotoHistory(1);
    }

    private void ApplyHistory(Action step)
    {
        _preview.FinishRuleDrag();
        _commitFocusedAauSliderAmount?.Invoke();
        var slot = (WardrobeSlot)_useCase;
        var previous = Document.Appearance?.OutfitsFor(slot) ?? [];
        var previousAccessories = Document.Accessories;
        step();
        RestoreAccessoryGroups(previousAccessories);
        var current = Document.Appearance?.OutfitsFor(slot) ?? [];
        if (current.Length != previous.Length && _outfitGroups.Count > 1)
        {
            var states = new Dictionary<AdditionalOutfit, OutfitGroupState>(ReferenceEqualityComparer.Instance);
            for (int index = 0; index < previous.Length && index + 1 < _outfitGroups.Count; index++)
                states.Add(previous[index], _outfitGroups[index + 1]);
            _outfitGroups.RemoveRange(1, _outfitGroups.Count - 1);
            foreach (var outfit in current)
                _outfitGroups.Add(states.TryGetValue(outfit, out var state) ? state : new());
            _outfitVisibilityNeedsSync = true;
        }

        ReloadControls();
    }

    private void EndContinuousEdit()
    {
        _history.EndGesture();
        RefreshHistory();
    }

    private static bool IsDialogDismiss(InputEvent input)
    {
        return input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } or InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false };
    }

    public override void _Input(InputEvent input)
    {
        if (_saving)
        {
            GetViewport().SetInputAsHandled();

            return;
        }
        if (_cardSheet is { } sheet)
        {
            if (IsDialogDismiss(input))
            {
                sheet.Close();
                GetViewport().SetInputAsHandled();
            }

            return;
        }
        if (_creatorPopover is not null && IsDialogDismiss(input))
        {
            CloseCreatorPopover();
            GetViewport().SetInputAsHandled();

            return;
        }
        if (_history.Document is null || GetChildren().OfType<Window>().Any(
            dialogWindow => dialogWindow.Visible))
        {
            return;
        }

        if (HandleModuleVariableInput(input))
            return;

        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse)
        {
            if (mouse.Pressed)
            {
                _history.EndGesture();
                if (_continuousControls.Any(
                    continuousControl =>
                    {
                        if (!IsInstanceValid(continuousControl) || !continuousControl.IsVisibleInTree())
                        {
                            return false;
                        }

                        var bounds = continuousControl.GetGlobalRect();
                        var mousePosition = continuousControl.GetGlobalMousePosition();

                        return bounds.HasPoint(mousePosition);
                    }))
                {
                    _commitFocusedAauSliderAmount?.Invoke();
                    _history.BeginGesture();
                }
            }
            else
            {
                Callable.From(
                    EndContinuousEdit).CallDeferred();
            }
        }
        if (input is not InputEventKey key)
        {
            return;
        }

        if (key.Pressed && !key.Echo && (key.CtrlPressed || key.MetaPressed) && ApplyHistoryShortcut(key))
        {
            GetViewport().SetInputAsHandled();
        }
        // Holding an arrow on a slider/spinner is one continuous edit too.
        if (key.Keycode is Key.Left or Key.Right or Key.Up or Key.Down or Key.Pageup or Key.Pagedown or Key.Home or Key.End)
        {
            var focus = GetViewport().GuiGetFocusOwner();
            if (focus is not null && _continuousControls.Any(
                continuousControl => IsInstanceValid(continuousControl) && (continuousControl == focus || continuousControl.IsAncestorOf(focus))))
            {
                if (key.Pressed)
                {
                    _history.BeginGesture();
                }
                else
                {
                    Callable.From(
                        EndContinuousEdit).CallDeferred();
                }
            }
        }
    }

    private bool ApplyHistoryShortcut(InputEventKey key)
    {
        switch (key.Keycode)
        {
            case Key.Z:
                ApplyUndoShortcut(key.ShiftPressed);

                return true;
            case Key.Y:
                Redo();

                return true;
            default:
                return false;
        }
    }

    private void ApplyUndoShortcut(bool redo)
    {
        if (redo)
        {
            Redo();
        }
        else
        {
            Undo();
        }
    }
}
