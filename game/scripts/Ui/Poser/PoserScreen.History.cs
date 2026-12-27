using AAReborn.Poser;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly List<SceneEdit> _history = [];
    private int _savedStep;
    private int _step;

    private void RemoveForHistory(SceneEdit edit, SceneEntry branch)
    {
        PoserPerformance? remaining = _performance;
        edit.RemovedPerformance = null;

        if (remaining is { } performance)
        {
            remaining = branch.WithoutBranch(performance, _scene.Items);

            if (remaining != performance)
                edit.RemovedPerformance = performance;
        }

        edit.RemovedRoot = branch.Item;
        edit.Descendants = branch.Children.IsEmpty ? null : branch.Snapshot(branch.Children.Length);
        int previousCharacterCount = _scene.Characters.Count;
        Remove(branch);

        if (edit.RemovedPerformance is not null)
        {
            ApplyPerformance(remaining!.HasTracks ? remaining : null);
        }
        else if (_scene.Characters.Count != previousCharacterCount)
        {
            RefreshCharacterRelativeCamera();

            RefreshInspector();
        }

        RefreshFilteredHierarchy();
    }

    private void Record(SceneEdit edit)
    {
        if (_gestureStep >= 0 && _step > _gestureStep && _step == _history.Count && _step != _savedStep)
        {
            if (edit is EnvironmentEdit sky && _history[^1] is EnvironmentEdit firstSky)
            {
                _history[^1] = firstSky with
                {
                    NextSky = sky.NextSky
                };

                return;
            }

            if (edit is not MovedBranchEdit && edit.Before is not null && edit.After is not null && edit.Before.ParentId == edit.After.ParentId && _history[^1] is not MovedBranchEdit and { Before: { } first, After: { } last } && first.ParentId == last.ParentId && last.Id == edit.Before.Id)
            {
                _history[^1] = _history[^1] with
                {
                    After = edit.After
                };

                return;
            }
        }

        if (_history.Count > _step)
        {
            _history.RemoveRange(_step, _history.Count - _step);

            if (_savedStep > _step)
                _savedStep = -1;
        }

        _history.Add(edit);
        _step++;
        RefreshHistory();
    }

    private void Undo()
    {
        FinishDrag();

        if (_step != 0)
        {
            SceneEdit edit = _history[--_step];

            if (edit is StillEdit still)
            {
                if (_previewing)
                    _frame = still.Frame;

                ApplyPerformance(still.Previous, stills: [still.Before!]);
            }
            else if (edit is PerformanceEdit performance)
            {
                ApplyPerformance(performance.Previous);
            }
            else if (edit is EnvironmentEdit sky)
            {
                RestoreEnvironment(sky.PreviousSky);
            }
            else
            {
                RestoreEdit(edit, edit.Before, true);
            }
        }
    }

    private void Redo()
    {
        FinishDrag();

        if (_step < _history.Count)
        {
            SceneEdit edit = _history[_step++];

            if (edit is StillEdit still)
                ApplyPerformance(still.Next, stills: [still.After!]);
            else if (edit is PerformanceEdit performance)
                ApplyPerformance(performance.Next);
            else if (edit is EnvironmentEdit sky)
                RestoreEnvironment(sky.NextSky);
            else
                RestoreEdit(edit, edit.After);
        }
    }

    private void RestoreEdit(SceneEdit edit, PoserItem? state, bool undo = false)
    {
        if (edit is ImportedOutfitEdit import)
        {
            if (undo)
                _scene.Outfits.RemoveAt(import.Current.CustomSlot);
            else
                _scene.Outfits.Add(import.Preset);
        }

        if (edit is AauSceneEdit scene)
        {
            RestoreAauScene(scene, undo);
        }
        else if (edit is PageEdit page)
        {
            ApplyPageEdit(page, undo);
        }
        else if (edit is DissolvedGroupEdit group)
        {
            ApplyDissolve(group, undo);
        }
        else if (state is null)
        {
            RemoveForHistory(edit, _scene.Items[(edit.Before ?? edit.After)!.Id]);
        }
        else if (_scene.Items.TryGetValue(state.Id, out SceneEntry? entry))
        {
            if (edit is MovedBranchEdit moved)
            {
                ApplyBranchMove(entry, _scene.Items.GetValueOrDefault(state.ParentId), state, undo ? moved.Index : moved.NextIndex);
                RefreshFilteredHierarchy();
            }
            else
            {
                UpdateEntry(entry, state);
            }

            Select(entry);
        }
        else
        {
            int previousCharacterCount = _scene.Characters.Count;
            SceneEntry restored = Insert(edit.RemovedRoot ?? state, edit.Index);

            if (edit.Descendants is not null)
                foreach (PoserItem child in edit.Descendants)
                    Insert(child, -1);

            if (edit.RemovedPerformance is not null)
                ApplyPerformance(edit.RemovedPerformance);
            else if (_scene.Characters.Count != previousCharacterCount)
                RefreshCharacterRelativeCamera();

            RefreshFilteredHierarchy();
            Select(restored);
        }

        RefreshHistory();
    }

    private void RefreshHistory()
    {
        _editMenu.SetItemDisabled((int)EditAction.Undo, _step == 0);
        _editMenu.SetItemDisabled((int)EditAction.Redo, _step == _history.Count);
    }

    private record SceneEdit(int Index, PoserItem? Before, PoserItem? After)
    {
        internal List<PoserItem>? Descendants { get; set; }
        internal PoserItem? RemovedRoot { get; set; }
        internal PoserPerformance? RemovedPerformance { get; set; }
    }
}