using AAReborn.Characters.Personalities;

namespace AAReborn.Characters.Creator;

internal sealed class CreatorHistory
{
    private const int MaximumUndoEntries = 60;
    private readonly List<CreatorDocument> _undo = [];
    private readonly List<CreatorDocument> _redo = [];
    private CreatorDocument _saved = null!;
    private CreatorDocument? _gesture;
    internal CreatorDocument Document
    {
        get;
        private set;
    } = null!;
    internal bool CanUndo
    {
        get
        {
            return _undo.Count > 0 || (_gesture is not null && !Same(_gesture, Document));
        }
    }

    internal bool CanRedo
    {
        get
        {
            return _redo.Count > 0 && (_gesture is null || Same(_gesture, Document));
        }
    }

    internal bool Dirty
    {
        get
        {
            return !Same(Document, _saved);
        }
    }

    internal void Load(CreatorDocument document)
    {
        _gesture = null;
        Document = document;
        _undo.Clear();
        _redo.Clear();
        MarkSaved();
    }

    internal void MarkSaved()
    {
        EndGesture();
        _saved = Document.Clone();
    }

    internal void BeginGesture()
    {
        _gesture ??= Document.Clone();
    }

    internal void EndGesture()
    {
        if (_gesture is not { } before)
        {
            return;
        }

        _gesture = null;
        if (!Same(before, Document))
        {
            RecordUndoSnapshot(before);
        }
    }

    internal void Change(Action<CreatorDocument> change)
    {
        if (_gesture is not null)
        {
            change(Document);

            return;
        }
        var before = Document.Clone();
        change(Document);
        if (Same(before, Document))
        {
            return;
        }

        RecordUndoSnapshot(before);
    }

    private void RecordUndoSnapshot(CreatorDocument before)
    {
        _undo.Add(before);
        if (_undo.Count > MaximumUndoEntries)
        {
            _undo.RemoveAt(0);
        }

        _redo.Clear();
    }

    internal void Undo()
    {
        EndGesture();
        if (!CanUndo)
        {
            return;
        }

        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorDocument> redoSnapshots = _redo;
        global::AAReborn.Characters.Creator.CreatorDocument redoSnapshot = Document.Clone();
        redoSnapshots.Add(redoSnapshot);
        Document = _undo[^1];
        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorDocument> undoSnapshots = _undo;
        int lastUndoIndex = _undo.Count - 1;
        undoSnapshots.RemoveAt(lastUndoIndex);
    }

    internal void Redo()
    {
        EndGesture();
        if (!CanRedo)
        {
            return;
        }

        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorDocument> undoSnapshots = _undo;
        global::AAReborn.Characters.Creator.CreatorDocument undoSnapshot = Document.Clone();
        undoSnapshots.Add(undoSnapshot);
        Document = _redo[^1];
        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorDocument> redoSnapshots = _redo;
        int lastRedoIndex = _redo.Count - 1;
        redoSnapshots.RemoveAt(lastRedoIndex);
    }

    private static bool Same(CreatorDocument a, CreatorDocument b)
    {
        bool SameItem((CreatorItem Item, string Label) item)
        {
            return a.GetItem(item.Item) == b.GetItem(item.Item);
        }

        return a.Id == b.Id && a.Family == b.Family && a.Given == b.Given && a.Description == b.Description && a.Gender == b.Gender &&
        a.AauStyleIndex == b.AauStyleIndex && a.HasSameAauStyleEdits(b) &&
        a.Appearance == b.Appearance &&
        a.EmbedCharacterAssets == b.EmbedCharacterAssets && ReferenceEquals(a.EmbeddedAssets, b.EmbeddedAssets) &&
        a.ImportedCard.AsSpan().SequenceEqual(b.ImportedCard) && a.Cover.AsSpan().SequenceEqual(b.Cover) &&
        a.Portrait.AsSpan().SequenceEqual(b.Portrait) && SameWardrobe(a, b) &&
        CreatorPersonality.Items.All(
            SameItem) &&
        a.Values.Count == b.Values.Count && a.Values.All(
            editedValue => b.Values.TryGetValue(editedValue.Key, out uint otherValue) && otherValue == editedValue.Value);
    }

    private static bool SameWardrobe(CreatorDocument first, CreatorDocument second)
    {
        if (first.Wardrobe.Length != second.Wardrobe.Length)
            return false;

        for (int slot = 0; slot < first.Wardrobe.Length; slot++)
        {
            if (!first.Wardrobe[slot].HasSameValues(second.Wardrobe[slot]))
                return false;
        }

        return true;
    }
}
