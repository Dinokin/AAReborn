using AAReborn.AssetLoading;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Personalities;
using AAReborn.Rendering.Characters;
using AAReborn.Storage.Cards;
using Godot;
using static AAReborn.Ui.Editors.EditorDialogs;
using static AAReborn.Ui.Editors.EditorTheme;
using static AAReborn.Ui.Editors.EditorToolbar;
using static Godot.Control;

namespace AAReborn.Ui.Editors;

internal static class CharacterCardBrowser
{
    private const int GalleryColumnWidth = 92;
    private const int CardDetailsWidth = 152;
    private static readonly Vector2I GalleryPortraitSize = new(70, 84);
    private static readonly Vector2I LoadCharacterDialogSize = new(610, 412);

    internal static void Open(Func<string, Vector2I, CardSheet> openSheet, Action<CreatorDocument, string> select)
    {
        CardSheet sheet = openSheet("Load character", LoadCharacterDialogSize);
        sheet.Actions.Alignment = BoxContainer.AlignmentMode.Center;
        sheet.Content.SizeFlagsVertical = SizeFlags.ExpandFill;
        Button load = DialogAction(sheet, "Load character");
        load.Disabled = true;

        try
        {
            BuildCardBrowser(sheet, load, select);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            sheet.ShowError(error.Message);
        }
    }

    private static void BuildCardBrowser(CardSheet sheet, Button load, Action<CreatorDocument, string> select)
    {
        OriginalPersonalityCatalog personalities = Assets.Instance.Personalities;
        List<CharacterCardSummary> catalog = CharacterCards.CatalogSummaries();
        var cards = new List<BrowserCard>(catalog.Count);

        foreach (CharacterCardSummary card in catalog)
        {
            string name = $"{card.Family} {card.Given}".Trim();
            cards.Add(new BrowserCard(card, name, Path.GetFileName(card.Path), personalities.DisplayName(card.Personality)));
        }

        var columns = new GridContainer
        {
            Columns = 2,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };

        columns.AddThemeConstantOverride("h_separation", InspectorPadding);
        columns.AddThemeConstantOverride("v_separation", PanelHorizontalMargin);
        sheet.Content.AddChild(columns);

        var search = new LineEdit
        {
            PlaceholderText = "Search by name or filename",
            AccessibilityName = "Search character cards",
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, ToolbarButtonSize)
        };

        var searchRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        searchRow.AddThemeConstantOverride("separation", PropertiesSeparation);
        columns.AddChild(searchRow);
        Button folder = ToolbarAction(searchRow, "Open from file", "load", Browse);
        folder.Flat = false;
        folder.AddThemeColorOverride("icon_normal_color", Accent);
        searchRow.AddChild(search);

        var filters = new HBoxContainer
        {
            AccessibilityName = "Card gender",
            CustomMinimumSize = new Vector2(CardDetailsWidth, 0)
        };

        filters.AddThemeConstantOverride("separation", 0);
        columns.AddChild(filters);

        var gallery = new ItemList
        {
            AccessibilityName = "Character cards",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            IconMode = ItemList.IconModeEnum.Top,
            MaxColumns = 0,
            FixedColumnWidth = GalleryColumnWidth,
            FixedIconSize = GalleryPortraitSize,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        gallery.AddThemeStyleboxOverride("panel", Box(InputFill));
        gallery.AddThemeStyleboxOverride("selected", NavigationStyle(true));
        gallery.AddThemeStyleboxOverride("selected_focus", NavigationStyle(true));
        gallery.AddThemeColorOverride("font_color", Ink);
        columns.AddChild(gallery);
        Label empty = Text(gallery, "No matching cards");
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        empty.MouseFilter = MouseFilterEnum.Ignore;
        empty.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var details = new VBoxContainer();
        columns.AddChild(details);

        var cover = new CardCover
        {
            Name = "CoverPreview",
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        };

        details.AddChild(cover);
        Label characterName = Text(details, "", TitleFontSize);
        Label personality = Text(details, "");
        details.AddChild(new HSeparator());
        Label filename = Text(details, "");
        Label modified = Text(details, "");

        foreach (Label label in new[]
        {
            characterName,
            personality,
            filename,
            modified
        })
        {
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.MouseFilter = MouseFilterEnum.Pass;
        }

        filename.Modulate = Muted;
        modified.Modulate = Muted;

        var actions = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        sheet.Actions.AddChild(actions);
        sheet.Actions.MoveChild(actions, 0);
        Text(actions, "Sort by");

        var sort = new OptionButton
        {
            AccessibilityName = "Sort cards by"
        };

        foreach (CardSort order in Enum.GetValues<CardSort>())
            sort.AddItem(order == CardSort.LastModified ? "Last modified" : order.ToString(), (int)order);

        sort.Select(sort.GetItemIndex((int)CardSort.Filename));
        actions.AddChild(sort);

        var direction = new Button
        {
            Text = "↑",
            AccessibilityName = "Reverse sort order"
        };

        actions.AddChild(direction);
        Label count = Text(actions, "");
        count.Modulate = Muted;
        var portraits = new Dictionary<int, ImageTexture?>();
        var previousPortraits = new Dictionary<BrowserCard, ImageTexture?>(ReferenceEqualityComparer.Instance);
        using var transparent = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        transparent.Fill(Colors.Transparent);
        var placeholder = ImageTexture.CreateFromImage(transparent);
        VScrollBar scrollbar = gallery.GetVScrollBar();
        var refreshing = false;
        StringComparer comparer = null!;
        var results = new List<BrowserCard>(cards.Count);
        BrowserCard? selected = null;
        CardSort orderBy = CardSort.Filename;
        var descending = false;
        var group = new ButtonGroup();
        StyleBoxFlat idleStyle = NavigationStyle(false);
        StyleBoxFlat selectedStyle = NavigationStyle(true);
        CardGender selectedGender = CardGender.All;

        foreach (CardGender gender in new[]
        {
            CardGender.All,
            CardGender.Male,
            CardGender.Female
        })
        {
            var filter = new Button
            {
                Text = gender.ToString(),
                ToggleMode = true,
                ButtonGroup = group,
                ButtonPressed = gender == selectedGender,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            filter.AddThemeStyleboxOverride("normal", idleStyle);
            filter.AddThemeStyleboxOverride("hover", idleStyle);
            filter.AddThemeStyleboxOverride("pressed", selectedStyle);
            filter.AddThemeStyleboxOverride("hover_pressed", selectedStyle);
            filter.AddThemeColorOverride("font_hover_color", Accent);
            filter.AddThemeColorOverride("font_hover_pressed_color", Accent);
            filters.AddChild(filter);
            filter.Pressed += () => SelectGender(gender);
        }

        BindGalleryTouch(gallery, scrollbar);
        scrollbar.ValueChanged += _ => RefreshPortraits();
        scrollbar.Changed += RefreshPortraits;
        gallery.Resized += RefreshPortraits;
        SortCards();
        search.TextChanged += _ => Populate();
        sort.ItemSelected += ChangeSort;
        direction.Pressed += ReverseOrder;
        gallery.ItemSelected += SelectCard;
        gallery.ItemActivated += ActivateCard;
        load.Pressed += LoadSelected;
        search.TextSubmitted += _ => LoadSelected();
        search.GrabFocus();

        void SelectGender(CardGender gender)
        {
            if (selectedGender == gender)
                return;

            selectedGender = gender;
            Populate();
        }

        void ChangeSort(long index)
        {
            orderBy = (CardSort)sort.GetItemId((int)index);
            descending = orderBy == CardSort.LastModified;
            SortCards();
        }

        void ReverseOrder()
        {
            descending = !descending;
            SortCards();
        }

        void SortCards()
        {
            direction.Text = descending ? "↓" : "↑";
            comparer = StringComparer.CurrentCultureIgnoreCase;
            cards.Sort(CompareCards);
            Populate();
        }

        int CompareCards(BrowserCard first, BrowserCard second)
        {
            int comparison = orderBy switch
            {
                CardSort.Personality => comparer.Compare(first.Personality, second.Personality),
                CardSort.Name => comparer.Compare(first.Name, second.Name),
                CardSort.Filename => comparer.Compare(first.Filename, second.Filename),
                CardSort.LastModified => first.Card.Modified.CompareTo(second.Card.Modified),
                _ => throw new ArgumentOutOfRangeException(nameof(orderBy))
            };

            if (comparison == 0)
                comparison = StringComparer.Ordinal.Compare(first.Card.Path, second.Card.Path);

            return descending ? -Math.Sign(comparison) : comparison;
        }

        void Populate()
        {
            refreshing = true;
            var matchCount = 0;
            var selection = 0;
            string query = search.Text.Trim();

            foreach (BrowserCard card in cards)
            {
                if (selectedGender != CardGender.All && (CardGender)card.Card.Gender != selectedGender)
                    continue;

                if (!card.Name.Contains(query, StringComparison.OrdinalIgnoreCase) && !card.Filename.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                int index = matchCount++;
                string label = card.Name.Length == 0 ? card.Filename : card.Name;

                if (index == results.Count)
                {
                    gallery.AddItem(label, placeholder);
                    gallery.SetItemTooltipEnabled(index, false);
                    results.Add(card);
                }
                else if (!ReferenceEquals(results[index], card))
                {
                    if (portraits.Remove(index, out ImageTexture? portrait))
                    {
                        previousPortraits.Add(results[index], portrait);

                        if (portrait is not null)
                            gallery.SetItemIcon(index, placeholder);
                    }

                    results[index] = card;
                    gallery.SetItemText(index, label);
                }

                if (ReferenceEquals(selected, card))
                    selection = index;
            }

            if (matchCount < results.Count)
            {
                foreach ((int index, ImageTexture? portrait) in portraits)
                {
                    if (index < matchCount)
                        continue;

                    previousPortraits.Add(results[index], portrait);
                    portraits.Remove(index);
                }

                results.RemoveRange(matchCount, results.Count - matchCount);
                gallery.ItemCount = matchCount;
            }

            gallery.ForceUpdateListSize();

            if (matchCount > 0)
            {
                if (!gallery.IsSelected(selection))
                    gallery.Select(selection);

                // ItemList defers EnsureCurrentIsVisible until draw. Resolve the vertical scroll before decoding portraits.
                Rect2 item = gallery.GetItemRect(selection);
                float top = selection == 0 ? 0 : item.Position.Y - gallery.GetItemRect(0).Position.Y;
                var start = (int)scrollbar.Value;
                var page = (int)scrollbar.Page;

                if (top < start)
                    scrollbar.Value = top;
                else if (top + item.Size.Y > start + page)
                    scrollbar.Value = top + item.Size.Y - page;

                gallery.EnsureCurrentIsVisible();
            }

            refreshing = false;
            RefreshPortraits();
            previousPortraits.Clear();
            count.Text = results.Count == 1 ? "1 card" : $"{results.Count} cards";
            empty.Visible = results.Count == 0;
            details.Visible = results.Count > 0;

            if (results.Count == 0)
            {
                load.Disabled = true;
                selected = null;
                cover.ShowPng(null);

                return;
            }

            SelectCard(selection);
        }

        void RefreshPortraits()
        {
            if (refreshing || results.Count == 0 || !gallery.IsInsideTree())
                return;

            refreshing = true;
            var offset = (float)scrollbar.Value;
            float top = offset - GalleryPortraitSize.Y;
            float bottom = offset + gallery.Size.Y + GalleryPortraitSize.Y;
            var first = 0;
            int end = results.Count;

            while (first < end)
            {
                int middle = first + (end - first) / 2;

                if (gallery.GetItemRect(middle).End.Y < top)
                    first = middle + 1;
                else
                    end = middle;
            }

            while (end < results.Count)
            {
                Rect2 rect = gallery.GetItemRect(end);

                if (rect.Size.Y <= 0 || rect.Position.Y > bottom)
                    break;

                Portrait(end);
                end++;
            }

            foreach ((int index, ImageTexture? portrait) in portraits)
            {
                if (index >= first && index < end)
                    continue;

                if (portrait is not null)
                    gallery.SetItemIcon(index, placeholder);

                portraits.Remove(index);
            }

            refreshing = false;
        }

        ImageTexture? Portrait(int index)
        {
            if (!portraits.TryGetValue(index, out ImageTexture? texture))
            {
                BrowserCard card = results[index];

                if (!previousPortraits.TryGetValue(card, out texture))
                    texture = CharacterCardImages.PngTexture(card.Card.Portrait);

                portraits.Add(index, texture);

                if (texture is not null)
                    gallery.SetItemIcon(index, texture);
            }

            return texture;
        }

        void SelectCard(long index)
        {
            BrowserCard card = results[(int)index];

            if (ReferenceEquals(selected, card))
                return;

            selected = card;
            byte[]? loaded = card.Card.ReadCover();
            load.Disabled = loaded is null;
            cover.ShowPng(loaded);
            cover.Texture ??= Portrait((int)index);

            if (loaded is null)
                sheet.ShowError("This card changed or was removed. Reopen the card list.");
            else
                sheet.Error.Hide();

            characterName.Text = card.Name;
            personality.Text = card.Personality;
            filename.Text = card.Filename;
            modified.Text = card.Card.Modified == 0 ? "" : DateTimeOffset.FromUnixTimeSeconds((long)card.Card.Modified).ToLocalTime().ToString("g");
        }

        void Browse()
        {
            FileDialog dialog = CreateFileDialog(sheet.Content, "Open character card", ["*.png ; Character cards"], FileDialog.FileModeEnum.OpenFile);

            if (!OperatingSystem.IsAndroid())
                dialog.CurrentDir = CharacterCards.SaveDirectory;

            ShowFileDialog(dialog, path => OpenFile(path, null));
        }

        void ActivateCard(long index)
        {
            SelectCard(index);
            LoadSelected();
        }

        void LoadSelected()
        {
            if (!load.Disabled && selected is not null)
                OpenFile(selected.Card.Path, selected.Card.Revision);
        }

        void OpenFile(string path, UInt128? revision)
        {
            try
            {
                select(CreatorCardFile.LoadForEditor(path, revision), path);
                sheet.Close();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                sheet.ShowError(error.Message);
            }
        }
    }

    private static void BindGalleryTouch(ItemList gallery, VScrollBar scrollbar)
    {
        const int tapSlop = 8;
        int? finger = null;
        Vector2 origin = default;
        double scrollStart = 0;
        var scrolling = false;
        var doubleTap = false;
        gallery.GuiInput += HandleTouch;

        void HandleTouch(InputEvent input)
        {
            switch (input)
            {
                case InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse when mouse.Device == InputEvent.DeviceIdEmulation:
                    // ItemList selects on mouse-down, before a swipe can be distinguished from a tap.
                    gallery.AcceptEvent();

                    break;
                case InputEventScreenTouch { Pressed: true, LongPress: false, Canceled: false } press when finger is null:
                    finger = press.Index;
                    origin = press.Position;
                    scrollStart = scrollbar.Value;
                    scrolling = false;
                    doubleTap = press.DoubleTap;

                    break;
                case InputEventScreenDrag drag when drag.Index == finger:
                    if (!scrolling && origin.DistanceSquaredTo(drag.Position) <= tapSlop * tapSlop)
                        return;

                    scrolling = true;
                    scrollbar.Value = scrollStart + origin.Y - drag.Position.Y;
                    gallery.AcceptEvent();

                    break;
                case InputEventScreenTouch { Pressed: false } release when release.Index == finger:
                    finger = null;

                    if (scrolling || release.Canceled || origin.DistanceSquaredTo(release.Position) > tapSlop * tapSlop)
                        return;

                    int index = gallery.GetItemAtPosition(origin, true);

                    if (index < 0)
                        return;

                    if (!gallery.IsSelected(index))
                        gallery.Select(index);
                    else if (!doubleTap)
                        return;

                    gallery.EmitSignal(doubleTap ? ItemList.SignalName.ItemActivated : ItemList.SignalName.ItemSelected, index);

                    break;
                default:
                    return;
            }
        }
    }

    private enum CardGender
    {
        All = -1,
        Male = 0,
        Female = 1
    }

    private enum CardSort
    {
        Personality,
        Name,
        Filename,
        LastModified
    }

    private sealed record BrowserCard(CharacterCardSummary Card, string Name, string Filename, string Personality);
}