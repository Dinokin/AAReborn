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
            Record(before);
        }
    }

    internal void Change(Action<CreatorDocument> action)
    {
        if (_gesture is not null)
        {
            action(Document);

            return;
        }
        var before = Document.Clone();
        action(Document);
        if (Same(before, Document))
        {
            return;
        }

        Record(before);
    }

    private void Record(CreatorDocument before)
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

        global::System.Collections.Generic.List<global::CreatorDocument> receiverRedo = _redo;
        global::CreatorDocument computedItem = Document.Clone();
        receiverRedo.Add(computedItem);
        Document = _undo[^1];
        global::System.Collections.Generic.List<global::CreatorDocument> receiverUndo = _undo;
        int computedIndex = _undo.Count - 1;
        receiverUndo.RemoveAt(computedIndex);
    }

    internal void Redo()
    {
        EndGesture();
        if (!CanRedo)
        {
            return;
        }

        global::System.Collections.Generic.List<global::CreatorDocument> receiverUndo2 = _undo;
        global::CreatorDocument computedItem2 = Document.Clone();
        receiverUndo2.Add(computedItem2);
        Document = _redo[^1];
        global::System.Collections.Generic.List<global::CreatorDocument> receiverRedo2 = _redo;
        int computedIndex2 = _redo.Count - 1;
        receiverRedo2.RemoveAt(computedIndex2);
    }

    private static bool Same(CreatorDocument a, CreatorDocument b)
    {
        bool SameItem((CreatorItem Value, string Label) item)
        {
            return a.GetItem(item.Value) == b.GetItem(item.Value);
        }

        return a.Id == b.Id && a.Family == b.Family && a.Given == b.Given && a.Description == b.Description && a.Gender == b.Gender &&
        a.AauStyleIndex == b.AauStyleIndex && a.HasSameAauStyleEdits(b) &&
        a.EyeTextureFile == b.EyeTextureFile && a.EyeHighlightFile == b.EyeHighlightFile &&
        a.Appearance == b.Appearance &&
        a.EmbedCharacterAssets == b.EmbedCharacterAssets && ReferenceEquals(a.EmbeddedAssets, b.EmbeddedAssets) &&
        a.ImportedCard.AsSpan().SequenceEqual(b.ImportedCard) && a.Cover.AsSpan().SequenceEqual(b.Cover) &&
        a.Portrait.AsSpan().SequenceEqual(b.Portrait) && a.Wardrobe.AsSpan().SequenceEqual(b.Wardrobe) &&
        CreatorPersonality.Items.All(
            SameItem) &&
        a.Values.Count == b.Values.Count && a.Values.All(
            p => b.Values.TryGetValue(p.Key, out uint value) && value == p.Value);
    }
}
