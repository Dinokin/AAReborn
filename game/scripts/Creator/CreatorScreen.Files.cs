using Godot;

public partial class CreatorScreen
{
    private void OpenNew()
    {
        var dialog = new AcceptDialog { Title = "New character", DialogText = "Choose a character type." };
        AddChild(dialog); dialog.GetOkButton().Text = "Cancel";
        var female = dialog.AddButton("Female", true, "female");
        var male = dialog.AddButton("Male", true, "male");
        dialog.CustomAction += action =>
        {
            try { LoadDocument(CreatorDocument.New(action == "male" ? 0 : 1), null); dialog.QueueFree(); }
            catch (Exception e) when (e is IOException or InvalidDataException) { ShowError(e.Message); }
        };
        dialog.Confirmed += dialog.QueueFree; dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered(new(360, 150));
    }
    private void OpenCards()
    {
        var dialog = new ConfirmationDialog { Title = "Load character", OkButtonText = "Load", CancelButtonText = "Cancel", MinSize = new(660, 450) };
        AddChild(dialog);
        var box = new VBoxContainer { CustomMinimumSize = new(620, 390) }; dialog.AddChild(box);
        var search = new LineEdit { PlaceholderText = "Search name or filename", CustomMinimumSize = new(0, 34) }; box.AddChild(search);
        var list = new ItemList { SizeFlagsVertical = SizeFlags.ExpandFill, FixedIconSize = new(48, 56), SameColumnWidth = true }; box.AddChild(list);
        var cards = RosterCard.Catalog();
        var visible = new List<CharacterCard>();
        void Populate(string query)
        {
            list.Clear(); visible.Clear(); dialog.GetOkButton().Disabled = true;
            foreach (var card in cards)
            {
                string label = $"{card.Member.Family} {card.Member.Given} · {Path.GetFileName(card.Path)}".Trim();
                if (!label.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                visible.Add(card); list.AddItem(label, RosterCard.PortraitTexture(card.Member.Portrait));
            }
        }
        Populate(""); search.TextChanged += Populate;
        list.ItemSelected += _ => dialog.GetOkButton().Disabled = false;
        void Load()
        {
            var selection = list.GetSelectedItems(); if (selection.Length != 1) return;
            var card = visible[selection[0]];
            try
            {
                var document = CreatorCardFile.Read(card.Path, out bool original);
                LoadDocument(document, original ? null : card.Path);
                dialog.QueueFree();
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { ShowError(e.Message); }
        }
        dialog.Confirmed += Load; list.ItemActivated += _ => Load(); dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered(new(680, 470));
    }
    private async void Save(bool asNew)
    {
        if (string.IsNullOrWhiteSpace(Document.Family) && string.IsNullOrWhiteSpace(Document.Given))
        { ShowError("Enter a character name before saving."); return; }
        if (_saving) return;
        _saving = true;
        try
        {
            if (_refreshDelay >= 0) { _refreshDelay = -1; RefreshPreview(false); }
            _preview.RenderOnce();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            var document = Document.Clone();
            if (_preview.PreviewAvailable)
            {
                using var capture = _preview.Capture();
                int width = Math.Min(capture.GetWidth(), capture.GetHeight() * 2 / 3);
                using var image = capture.GetRegion(new Rect2I((capture.GetWidth() - width) / 2, 0, width, capture.GetHeight()));
                image.Resize(256, 384, Image.Interpolation.Lanczos); document.Cover = image.SavePngToBuffer();
                image.Resize(80, 120, Image.Interpolation.Lanczos); document.Portrait = image.SavePngToBuffer();
            }
            if (asNew) document.Id = Guid.NewGuid().ToString("N");
            string directory = Path.Combine(Assets.DataDirectory, "save", document.Gender == 0 ? "Male" : "Female");
            bool changedGenderFolder = _savePath is not null &&
                !string.Equals(Path.GetFullPath(Path.GetDirectoryName(_savePath)!), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase);
            if (changedGenderFolder && !asNew) document.Id = Guid.NewGuid().ToString("N");
            string path = CreatorCardFile.Save(document, directory, asNew || changedGenderFolder ? null : _savePath);
            // Change the document only after a successful atomic write.
            _history.Change(d => { d.Id = document.Id; d.Cover = document.Cover; d.Portrait = document.Portrait; });
            _savePath = path; _history.MarkSaved(); RefreshHistory();
            _status.Text = $"Saved {Path.GetFileName(path)}";
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { ShowError(e.Message); }
        finally
        {
            _saving = false;
            if (IsInstanceValid(_preview) && _preview.IsInsideTree()) _preview.ResumeRendering();
        }
    }
    private bool _saving;
}
