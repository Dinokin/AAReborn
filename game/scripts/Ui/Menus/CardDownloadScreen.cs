using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AAReborn.AssetLoading;
using AAReborn.Storage.Cards;
using Godot;
using Environment = System.Environment;

namespace AAReborn.Ui.Menus;

public partial class CardDownloadScreen
{
    private const int ThumbnailWorkers = 4;
    private const int ThumbnailBudget = 16 * 1024 * 1024;
    private const int ThumbnailLifetimeMs = 5 * 60 * 1000;
    private const int SwipeDeadzone = 12;
    private const int PageSwipeDistance = 72;
    private const int SuggestionDelayMs = 250;
    private const int RequestSeconds = 20;
    private const int TransferSeconds = 180;
    private const int MaxRandomSeed = 50000;
    private readonly List<string> _selectedTags = [];
    private readonly Queue<CachedThumbnail> _thumbnailOrder = [];
    private readonly Dictionary<string, byte[]> _thumbnails = [];
    private BepisSearch _filters = null!;
    private CancellationTokenSource? _listing;
    private CancellationTokenSource? _lookup;
    private Button? _origin;
    private int _page;
    private bool _paging;
    private byte[]? _pending;
    private CardCover? _preview;
    private CardBadge? _savedBadge;
    private bool _saving;
    private BepisCard? _selected;
    private int _thumbnailBytes;
    private int _thumbnailUploads;
    private int? _touchIndex;
    private Vector2 _touchStart;
    private CancellationTokenSource? _transfer;
    private ulong _uploadFrame;

    public override void _ExitTree()
    {
        Stop(ref _listing);
        Stop(ref _lookup);
        Stop(ref _transfer);
        _pending = null;
    }

    private static void Stop(ref CancellationTokenSource? operation)
    {
        operation?.Cancel();
        operation?.Dispose();
        operation = null;
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input.IsActionPressed("ui_cancel"))
        {
            GetViewport().SetInputAsHandled();
            Back();
        }
        else if (GetViewport().GuiGetFocusOwner() is null && (input.IsActionPressed("ui_focus_next") || input.IsActionPressed("ui_up") || input.IsActionPressed("ui_down") || input.IsActionPressed("ui_left") || input.IsActionPressed("ui_right")))
        {
            Button target = _transfer is not null ? _cancelTransfer : _drawer.Visible ? _search : _confirmation.Visible ? _cancel : _origin ?? _openFilters;
            target.GrabFocus();
            GetViewport().SetInputAsHandled();
        }
    }

    internal void Back()
    {
        if (_saving)
            return;

        if (_transfer is not null)
        {
            Cue?.Invoke(MenuSound.Cancel);
            _transfer.Cancel();
        }
        else if (_drawer.Visible)
        {
            CloseFilters();
        }
        else if (_confirmation.Visible)
        {
            Cue?.Invoke(MenuSound.Cancel);
            _pending = null;
            CloseConfirmation();
        }
        else
        {
            Stop(ref _listing);
            Closed?.Invoke();
        }
    }

    private void CloseConfirmation()
    {
        _confirmation.Hide();
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
        _download.GrabFocus();
    }

    private void OpenFilters()
    {
        Cue?.Invoke(MenuSound.Select);
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        _drawer.Show();
        _name.GrabFocus();
    }

    private void DismissDrawer(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
        {
            _drawer.AcceptEvent();
            CloseFilters();
        }
    }

    private void CloseFilters()
    {
        Cue?.Invoke(MenuSound.Cancel);
        HideFilters();
    }

    private void HideFilters()
    {
        ClearLookup();
        _drawer.Hide();
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
        _openFilters.GrabFocus();
    }

    private static void Clear(Control parent)
    {
        foreach (Node child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static bool RequestFailed(Exception error) => error is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException or UnauthorizedAccessException;

    private void ClearLookup()
    {
        Stop(ref _lookup);
        _tag.Clear();
        Clear(_suggestions);
    }

    private static string NormalizeTag(string input) => Regex.Replace(input.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');

    private async void Suggest(string input)
    {
        Stop(ref _lookup);
        Clear(_suggestions);
        string query = NormalizeTag(input);

        if (query.Length == 0)
            return;

        _lookup = new CancellationTokenSource();
        CancellationToken cancellation = _lookup.Token;

        try
        {
            await Task.Delay(SuggestionDelayMs, cancellation);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(RequestSeconds));
            BepisTag[] matches = await BepisCardClient.SuggestTagsAsync(query, deadline.Token);
            cancellation.ThrowIfCancellationRequested();

            foreach (BepisTag tag in matches)
            {
                if (!_selectedTags.Contains(tag.Name))
                    TagButton(_suggestions, $"{tag.Name}  ({tag.Count:N0})", () => AddTag(tag.Name)).ClipText = true;
            }
        }
        catch (Exception error) when (RequestFailed(error))
        {
            if (!cancellation.IsCancellationRequested)
                _suggestions.AddChild(new Label
                {
                    Text = "Suggestions unavailable"
                });
        }
    }

    private void SubmitTag(string input)
    {
        string query = NormalizeTag(input);

        if (query.Length > 0)
            AddTag(query);
    }

    private void AddTag(string tag)
    {
        ClearLookup();

        if (_selectedTags.Contains(tag))
            return;

        if (_drawer.Visible)
            Cue?.Invoke(MenuSound.List);

        _selectedTags.Add(tag);

        var chip = new Button
        {
            Text = tag + " ×",
            TooltipText = tag,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        chip.CustomMinimumSize = new Vector2(Math.Min(235, chip.GetThemeDefaultFont().GetStringSize(chip.Text, fontSize: 16).X + 24), 36);
        chip.Pressed += RemoveTag;
        _tags.AddChild(chip);
        chip.GrabFocus();

        void RemoveTag()
        {
            Cue?.Invoke(MenuSound.Cancel);
            _selectedTags.Remove(tag);
            chip.QueueFree();
            _tag.GrabFocus();
        }
    }

    private void Reset(string? tag)
    {
        _name.Clear();
        ClearLookup();
        Clear(_tags);
        _selectedTags.Clear();
        _order.Select(0);
        _gender.Select(0);
        _personality.Select(0);
        _unmodded.ButtonPressed = false;
        _featured.ButtonPressed = false;
        _hidden.ButtonPressed = false;

        if (tag is not null)
            AddTag(tag);

        Search();
    }

    private void Search()
    {
        if (_tag.Text.Length > 0)
            SubmitTag(_tag.Text);

        if (_drawer.Visible)
            HideFilters();

        int personality = _personality.Selected == 0 ? AnyPersonality : _personality.GetSelectedId();
        _filters = new BepisSearch(_name.Text.Trim(), _selectedTags.ToArray(), (BepisGender)_gender.Selected, personality, _unmodded.ButtonPressed, _featured.ButtonPressed, _hidden.ButtonPressed, (BepisOrder)_order.Selected, Random.Shared.Next(MaxRandomSeed + 1));
        LoadPage(1);
    }

    private void ChangeOrder(long index)
    {
        _filters = _filters with
        {
            Order = (BepisOrder)index,
            Seed = Random.Shared.Next(MaxRandomSeed + 1)
        };

        LoadPage(1);
    }

    private static void SetActionDisabled(Button button, bool disabled)
    {
        button.Disabled = disabled;
        button.Modulate = disabled ? new Color(1, 1, 1, .55f) : Colors.White;
    }

    private void Retry()
    {
        LoadPage(_page);
    }

    private async void LoadPage(int page)
    {
        if (_listing is not null)
            Cue?.Invoke(MenuSound.List);

        _touchIndex = null;
        bool focusResults = _previous.HasFocus() || _next.HasFocus() || _retry.HasFocus();

        if (focusResults || _origin is not null)
            _openFilters.GrabFocus();

        ClearSelection();

        Stop(ref _listing);
        _listing = new CancellationTokenSource();
        CancellationToken cancellation = _listing.Token;
        _page = page;
        _retry.Hide();
        SetActionDisabled(_previous, true);
        SetActionDisabled(_next, true);
        _pageLabel.Text = "";
        _summary.Text = "Loading...";
        Clear(_cards);
        _scroll.ScrollVertical = 0;
        BepisPage results;

        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(RequestSeconds));
            results = await BepisCardClient.SearchAsync(_filters, page, deadline.Token);
            cancellation.ThrowIfCancellationRequested();
        }
        catch (Exception error) when (RequestFailed(error))
        {
            if (!cancellation.IsCancellationRequested)
            {
                _summary.Text = "Could not load BepisDB cards.";
                _retry.Show();

                if (!_drawer.Visible)
                    _retry.GrabFocus();
            }

            return;
        }

        var pages = (int)Math.Ceiling(results.HitCount / (double)BepisCardClient.PageSize);
        _summary.Text = results.Cards.Length == 0 ? "No matching cards" : $"{results.HitCount:N0} cards";

        if (_filters.Tags.Length > 0)
            _summary.Text += "    #" + string.Join("  #", _filters.Tags);

        SetActionDisabled(_previous, page <= 1);
        SetActionDisabled(_next, page >= pages);
        _pageLabel.Text = pages > 0 ? $"{page} / {pages}" : "";
        var previews = new CardCover[results.Cards.Length];
        var badges = new CardBadge[results.Cards.Length];

        for (var index = 0; index < previews.Length; index++)
        {
            var badge = new CardBadge();
            badges[index] = badge;
            previews[index] = AddCard(results.Cards[index], badge);
        }

        if (previews.Length > 0)
        {
            Button first = _cards.GetChild<Button>(0);
            ShowDetails(results.Cards[0], first, previews[0], badges[0]);

            if (focusResults && _openFilters.HasFocus())
                first.GrabFocus();
        }

        var claimed = new bool[previews.Length];

        for (var worker = 0; worker < Math.Min(ThumbnailWorkers, previews.Length); worker++)
            LoadCovers(results.Cards, previews, claimed, cancellation);

        if (badges.Length == 0)
            return;

        try
        {
            bool[] saved = await Task.Run(CheckLocalFiles, cancellation);
            cancellation.ThrowIfCancellationRequested();

            for (var index = 0; index < saved.Length; index++)
            {
                if (saved[index])
                    MarkSaved(badges[index]);
            }
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            // A missing badge must never block browsing or replace the check at save time.
        }

        bool[] CheckLocalFiles()
        {
            string male = CharacterCards.SaveDirectoryForGender(0);
            string female = CharacterCards.SaveDirectoryForGender(1);
            var found = new bool[results.Cards.Length];

            for (var index = 0; index < found.Length; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                string filename = results.Cards[index].Filename;
                found[index] = Assets.Files.FileExists(Path.Combine(female, filename)) || Assets.Files.FileExists(Path.Combine(male, filename));
            }

            return found;
        }
    }

    private void HandleGridTouch(InputEvent input)
    {
        if (input is InputEventScreenTouch touch)
        {
            if (touch.Pressed && !touch.LongPress)
            {
                _touchIndex = touch.Index;
                _touchStart = touch.Position;
                _paging = false;
            }
            else if (!touch.Pressed && touch.Index == _touchIndex)
            {
                _touchIndex = null;

                if (!_paging || touch.Canceled)
                    return;

                float distance = touch.Position.X - _touchStart.X;

                if (distance <= -PageSwipeDistance && !_next.Disabled)
                    LoadPage(_page + 1);
                else if (distance >= PageSwipeDistance && !_previous.Disabled)
                    LoadPage(_page - 1);
            }

            return;
        }

        if (input is not InputEventScreenDrag drag || drag.Index != _touchIndex)
            return;

        if (!_paging)
        {
            Vector2 movement = (drag.Position - _touchStart).Abs();

            if (movement.X <= SwipeDeadzone && movement.Y <= SwipeDeadzone)
                return;

            if (movement.Y >= movement.X)
            {
                _touchIndex = null;

                return;
            }

            _paging = true;
            _cards.PropagateNotification((int)NotificationScrollBegin);
        }

        _scroll.AcceptEvent();
    }

    private CardCover AddCard(BepisCard card, CardBadge badge)
    {
        const int width = 124;

        var tile = new Button
        {
            ThemeTypeVariation = "CardTile",
            MouseFilter = MouseFilterEnum.Pass,
            ToggleMode = true,
            CustomMinimumSize = new Vector2(width + 12, 220),
            TooltipText = card.Name,
            AccessibilityName = card.Name
        };

        _cards.AddChild(tile);

        var column = new VBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2(6, 5),
            Size = new Vector2(width, 210)
        };

        tile.AddChild(column);
        CardCover preview = Cover(width);
        column.AddChild(preview);
        badge.Attach(preview);

        var label = new Label
        {
            ThemeTypeVariation = "CardCaption",
            Text = card.Name,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore
        };

        label.AddThemeFontSizeOverride("font_size", 14);
        column.AddChild(label);
        tile.Pressed += SelectCard;

        void SelectCard()
        {
            Cue?.Invoke(MenuSound.List);
            ShowDetails(card, tile, preview, badge);
        }

        return preview;
    }

    private void TrimThumbnails(long now)
    {
        while (_thumbnailOrder.TryPeek(out CachedThumbnail oldest) && (oldest.ExpiresAt <= now || _thumbnailBytes > ThumbnailBudget))
        {
            _thumbnailOrder.Dequeue();
            _thumbnails.Remove(oldest.Hash, out byte[]? bytes);
            _thumbnailBytes -= bytes!.Length;
        }
    }

    private async void LoadCovers(BepisCard[] cards, CardCover[] previews, bool[] claimed, CancellationToken cancellation)
    {
        Vector2 previewSize = _cover.CustomMinimumSize * GetScreenTransform().Scale.Abs().Max(Vector2.One);

        async ValueTask Present(byte[] bytes, CardCover preview)
        {
            while (_uploadFrame == Engine.GetProcessFrames() && _thumbnailUploads >= ThumbnailWorkers)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                cancellation.ThrowIfCancellationRequested();
            }

            ulong frame = Engine.GetProcessFrames();

            if (_uploadFrame != frame)
            {
                _uploadFrame = frame;
                _thumbnailUploads = 0;
            }

            _thumbnailUploads++;
            preview.ShowWebp(bytes, _scroll, _cards, previewSize);
        }

        int NextCover()
        {
            int selected = Array.IndexOf(previews, _preview);

            if (selected >= 0 && !claimed[selected])
                return selected;

            int first = Array.IndexOf(claimed, false);

            if (first < 0 || _scroll.ScrollVertical == 0)
                return first;

            Rect2 viewport = _scroll.GetGlobalRect();

            for (int index = first; index < previews.Length; index++)
            {
                if (!claimed[index] && viewport.Intersects(previews[index].GetGlobalRect()))
                    return index;
            }

            return first;
        }

        while (!cancellation.IsCancellationRequested)
        {
            int index = NextCover();

            if (index < 0)
                return;

            // The workers claim their next tile on the UI thread before yielding.
            claimed[index] = true;

            try
            {
                BepisCard card = cards[index];
                TrimThumbnails(Environment.TickCount64);

                if (_thumbnails.TryGetValue(card.Hash, out byte[]? cached))
                {
                    await Present(cached, previews[index]);
                }
                else
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                    deadline.CancelAfter(TimeSpan.FromSeconds(RequestSeconds));
                    byte[] bytes = await BepisCardClient.ThumbnailAsync(card.Id, deadline.Token);
                    cancellation.ThrowIfCancellationRequested();
                    await Present(bytes, previews[index]);

                    if (card.Hash.Length > 0 && _thumbnails.TryAdd(card.Hash, bytes))
                    {
                        long now = Environment.TickCount64;
                        _thumbnailOrder.Enqueue(new CachedThumbnail(card.Hash, now + ThumbnailLifetimeMs));
                        _thumbnailBytes += bytes.Length;
                        TrimThumbnails(now);
                    }
                }

                if (_preview == previews[index])
                    _cover.Texture = previews[index].Texture;
            }
            catch (Exception error) when (RequestFailed(error))
            {
                if (!cancellation.IsCancellationRequested)
                    previews[index].AddChild(new Label
                    {
                        ThemeTypeVariation = "CardCaption",
                        Text = "No preview",
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Size = previews[index].CustomMinimumSize,
                        VerticalAlignment = VerticalAlignment.Center
                    });
            }
        }
    }

    private static string FileSize(BepisCard card) => $"{card.FileSize / (1024d * 1024):0.00} MiB";

    private void ShowDetails(BepisCard card, Button origin, CardCover preview, CardBadge badge)
    {
        if (_origin == origin)
        {
            origin.SetPressedNoSignal(true);

            return;
        }

        ClearSelection();
        origin.SetPressedNoSignal(true);
        _selected = card;
        _origin = origin;
        _preview = preview;
        preview.InDetails = true;
        _savedBadge = badge;
        _detailBadge.SetSaved(badge.Saved);
        _cover.Texture = preview.Texture;
        _title.Text = card.Name;
        string gender = card.Gender == BepisGender.Any ? "" : $"{card.Gender}  ·  ";
        _metadata.Text = $"{gender}{Personalities.GetValueOrDefault(card.Personality, "Unknown")}  ·  {FileSize(card)}";
        _metadata.TooltipText = card.Filename;
        _tagScroll.ScrollVertical = 0;
        SetActionDisabled(_download, false);

        foreach (BepisTag tag in card.Tags)
        {
            Button button = TagButton(_detailTags, tag.Name, () => Reset(tag.Name));
            button.MouseFilter = MouseFilterEnum.Pass;
            button.TooltipText = tag.Name;
            button.CustomMinimumSize = new Vector2(Math.Min(296, button.GetCombinedMinimumSize().X), 38);
            button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        }

        if (card.Tags.Length == 0)
            _detailTags.AddChild(new Label
            {
                Text = "No tags"
            });

        _info.Show();
    }

    private void ClearSelection()
    {
        if (_origin is null)
            return;

        _origin.SetPressedNoSignal(false);
        _origin = null;
        _selected = null;
        _preview!.InDetails = false;
        _preview = null;
        _savedBadge = null;
        _cover.Texture = null;
        Clear(_detailTags);
        _info.Hide();
    }

    private void MarkSaved(CardBadge badge)
    {
        badge.SetSaved(true);

        if (badge == _savedBadge)
            _detailBadge.SetSaved(true);
    }

    private void Download()
    {
        Save(_selected!, null);
    }

    private void Overwrite()
    {
        _confirmation.Hide();
        Save(_selected!, _pending!);
    }

    private void SetProgress(int? percent)
    {
        _savedBadge!.SetProgress(percent);
        _detailBadge.SetProgress(percent);
    }

    private void SetTransferring(bool active)
    {
        _browser.MouseBehaviorRecursive = _footer.MouseBehaviorRecursive = active ? MouseBehaviorRecursiveEnum.Disabled : MouseBehaviorRecursiveEnum.Inherited;
        FocusBehaviorRecursive = active || _confirmation.Visible ? FocusBehaviorRecursiveEnum.Disabled : FocusBehaviorRecursiveEnum.Inherited;
        _download.Visible = !active;
        _cancelTransfer.Visible = active;
    }

    private async void Save(BepisCard card, byte[]? confirmed)
    {
        _pending = null;
        _transfer = new CancellationTokenSource();
        CancellationToken cancellation = _transfer.Token;
        Cue?.Invoke(MenuSound.Select);
        SetTransferring(true);
        _cancelTransfer.GrabFocus();
        SetProgress(confirmed is null ? 0 : 99);
        var installed = false;

        void ReportProgress(int percent)
        {
            if (!cancellation.IsCancellationRequested && !_saving)
                SetProgress(percent);
        }

        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(TransferSeconds));
            byte[] bytes = confirmed ?? await BepisCardClient.DownloadAsync(card, new Progress<int>(ReportProgress), deadline.Token);
            cancellation.ThrowIfCancellationRequested();
            _saving = true;
            SetProgress(99);
            _cancelTransfer.Text = "Saving…";
            SetActionDisabled(_cancelTransfer, true);
            CardImportResult result = await Task.Run(Import, cancellation);
            cancellation.ThrowIfCancellationRequested();

            CardImportResult Import() => CharacterCards.ImportBepisCard(card, bytes, confirmed is not null, cancellation);

            if (result == CardImportResult.NeedsConfirmation)
            {
                _pending = bytes;
                _status.Text = $"{card.Filename} already exists.\nReplacing it will discard local edits.";
                _confirmation.Show();
            }
            else
            {
                MarkSaved(_savedBadge!);
                installed = true;
            }
        }
        catch (Exception error) when (RequestFailed(error))
        {
            if (!cancellation.IsCancellationRequested)
            {
                string reason = error switch
                {
                    OperationCanceledException => "The download timed out.",
                    HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "The card is no longer available on BepisDB.",
                    HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "BepisDB is limiting downloads. Try again later.",
                    HttpRequestException { StatusCode: { } status } => $"BepisDB returned HTTP {(int)status}.",
                    HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => "Could not resolve the BepisDB address.",
                    HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } => "Could not connect to BepisDB.",
                    EndOfStreamException or HttpIOException { HttpRequestError: HttpRequestError.ResponseEnded } when !_saving => "The connection closed before the card finished downloading.",
                    UnauthorizedAccessException => "Permission to save the card was denied.",
                    _ => error.Message
                };

                NoticeRequested?.Invoke($"Download failed for {card.Name}. {reason}", true);
            }
        }
        finally
        {
            if (_transfer is not null)
            {
                Stop(ref _transfer);
                _saving = false;
                SetProgress(null);
                SetTransferring(false);
                _cancelTransfer.Text = "Cancel";
                SetActionDisabled(_cancelTransfer, false);
                SetActionDisabled(_download, installed);

                if (_confirmation.Visible)
                    _cancel.GrabFocus();
                else
                    (installed ? _origin! : _download).GrabFocus();
            }
        }
    }

    private partial class CardBadge : Control
    {
        private int? _percent;
        internal bool Saved { get; private set; }

        internal void Attach(TextureRect cover)
        {
            MouseFilter = MouseFilterEnum.Ignore;
            Visible = false;
            cover.AddChild(this);
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        internal void SetSaved(bool saved)
        {
            Saved = saved;
            Visible = saved || _percent.HasValue;
        }

        internal void SetProgress(int? percent)
        {
            _percent = percent;
            Visible = Saved || percent.HasValue;
            QueueRedraw();
        }

        public override void _Draw()
        {
            float radius = Size.X * (_percent.HasValue ? .205f : .12f);
            Vector2 center = Size - Vector2.One * (radius + Size.X * .06f);

            if (_percent is not int percent)
            {
                DrawCircle(center, radius + 2, Colors.White, antialiased: true);
                DrawCircle(center, radius, new Color("087c60"), antialiased: true);
                Vector2 corner = center + new Vector2(-.19f, .35f) * radius;
                DrawLine(center + new Vector2(-.54f, 0) * radius, corner, Colors.White, radius * .25f, true);
                DrawLine(corner, center + new Vector2(.55f, -.48f) * radius, Colors.White, radius * .25f, true);

                return;
            }

            const float start = -Mathf.Pi / 2;
            float stroke = radius * .14f;
            DrawCircle(center, radius, new Color("081c44ed"), antialiased: true);
            DrawCircle(center, radius - stroke, new Color("ffffff38"), false, stroke, true);

            if (percent > 0)
                DrawArc(center, radius - stroke, start, start + Mathf.Tau * percent / 100, 64, new Color("ffca41"), stroke, true);

            Font font = GetThemeDefaultFont();
            int fontSize = Mathf.RoundToInt(radius * .58f);
            float baseline = (font.GetAscent(fontSize) - font.GetDescent(fontSize)) / 2;
            DrawString(font, center + new Vector2(-radius, baseline), $"{percent}%", HorizontalAlignment.Center, radius * 2, fontSize, Colors.White);
        }
    }

    private readonly record struct CachedThumbnail(string Hash, long ExpiresAt);
}