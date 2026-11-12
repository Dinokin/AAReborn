internal sealed class CreatorHistory
{
    private readonly List<CreatorDocument> _undo = [];
    private readonly List<CreatorDocument> _redo = [];
    private CreatorDocument _saved = null!;
    internal CreatorDocument Document { get; private set; } = null!;
    internal bool CanUndo => _undo.Count > 0;
    internal bool CanRedo => _redo.Count > 0;
    internal bool Dirty => !Same(Document, _saved);
    internal void Load(CreatorDocument document) { Document = document; _undo.Clear(); _redo.Clear(); MarkSaved(); }
    internal void MarkSaved() => _saved = Document.Clone();
    internal void Change(Action<CreatorDocument> action)
    {
        var before = Document.Clone(); action(Document);
        if (Same(before, Document)) return;
        _undo.Add(before); if (_undo.Count > 60) _undo.RemoveAt(0); _redo.Clear();
    }
    internal void Undo() { if (!CanUndo) return; _redo.Add(Document.Clone()); Document = _undo[^1]; _undo.RemoveAt(_undo.Count - 1); }
    internal void Redo() { if (!CanRedo) return; _undo.Add(Document.Clone()); Document = _redo[^1]; _redo.RemoveAt(_redo.Count - 1); }
    private static bool Same(CreatorDocument a, CreatorDocument b) =>
        a.Id == b.Id && a.Family == b.Family && a.Given == b.Given && a.Description == b.Description && a.Gender == b.Gender &&
        a.ImportedCard.AsSpan().SequenceEqual(b.ImportedCard) && a.Cover.AsSpan().SequenceEqual(b.Cover) &&
        a.Portrait.AsSpan().SequenceEqual(b.Portrait) && a.Wardrobe.AsSpan().SequenceEqual(b.Wardrobe) &&
        a.Values.Count == b.Values.Count && a.Values.All(p => b.Values.TryGetValue(p.Key, out uint value) && value == p.Value);
}
