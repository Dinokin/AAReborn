using AAReborn.Characters.Personalities;
using AAReborn.Characters.Creator.Rendering;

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

    internal void RecordPhotoImages(byte[] previousCover, byte[] previousPortrait, CoverStyle previousStyle)
    {
        if (Document.CoverStyle == previousStyle && Document.Cover.AsSpan().SequenceEqual(previousCover) && Document.Portrait.AsSpan().SequenceEqual(previousPortrait))
            return;

        EndGesture();
        var before = Document.Clone();
        before.CoverStyle = previousStyle;
        before.Cover = previousCover;
        before.Portrait = previousPortrait;
        RecordUndoSnapshot(before);
    }

    internal void Undo()
    {
        EndGesture();
        if (!CanUndo)
        {
            return;
        }

        CreatorDocument redoSnapshot = Document.Clone();
        _redo.Add(redoSnapshot);
        Document = _undo[^1];
        int lastUndoIndex = _undo.Count - 1;
        _undo.RemoveAt(lastUndoIndex);
    }

    internal void Redo()
    {
        EndGesture();
        if (!CanRedo)
        {
            return;
        }

        CreatorDocument undoSnapshot = Document.Clone();
        _undo.Add(undoSnapshot);
        Document = _redo[^1];
        int lastRedoIndex = _redo.Count - 1;
        _redo.RemoveAt(lastRedoIndex);
    }

    private static bool Same(CreatorDocument a, CreatorDocument b)
    {
        bool SameItem((CreatorItem Item, string Label) item)
        {
            return a.GetItem(item.Item) == b.GetItem(item.Item);
        }

        return a.Id == b.Id && a.Family == b.Family && a.Given == b.Given && a.AuthorName == b.AuthorName && a.Description == b.Description &&
        a.Appearance == b.Appearance && a.CoverStyle == b.CoverStyle &&
        a.EmbedCharacterAssets == b.EmbedCharacterAssets && ReferenceEquals(a.EmbeddedAssets, b.EmbeddedAssets) &&
        a.Cover.AsSpan().SequenceEqual(b.Cover) && a.Portrait.AsSpan().SequenceEqual(b.Portrait) &&
        a.HasSameLooks(b) && a.HasSamePrograms(b) && CreatorPersonality.Items.All(SameItem);
    }
}
