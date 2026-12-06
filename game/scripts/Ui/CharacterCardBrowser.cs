using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering;
using AAReborn.Storage.Cards;
using Godot;
using static AAReborn.Ui.Creator.CreatorScreen;
using static Godot.Control;

namespace AAReborn.Ui;

internal sealed record CardSheet(VBoxContainer Content, HBoxContainer Actions, Label Error, Action Close)
{
    internal void ShowError(string message)
    {
        Error.Text = message;
        Error.Show();
    }
}

internal static class CharacterCardBrowser
{
    internal readonly record struct SheetOptions(string Title, Vector2I MinimumSize, string? DismissText = "Cancel", bool PhotoPrompt = false);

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

    private const int GalleryColumnWidth = 92;
    private const int CardDetailsWidth = 152;
    private static readonly Vector2I GalleryPortraitSize = new(70, 84);
    private static readonly Vector2I LoadCharacterDialogSize = new(610, 412);
    private sealed record BrowserCard(CharacterCard Card, string Name, string Filename, string Personality);
    private const int PhotoPromptPadding = 16;

    internal static void Open(Func<string, Vector2I, CardSheet> openSheet, Action<CharacterCard> select)
    {
        var sheet = openSheet("Load character", LoadCharacterDialogSize);
        sheet.Actions.Alignment = BoxContainer.AlignmentMode.Center;
        sheet.Content.SizeFlagsVertical = SizeFlags.ExpandFill;
        var load = DialogAction(sheet, "Load character");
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

    internal static CardSheet OpenSheet(Control owner, SheetOptions options, Action closed)
    {
        var previousFocus = owner.GetViewport().GuiGetFocusOwner();
        var previousFocusBehavior = owner.FocusBehaviorRecursive;
        owner.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        owner.GetViewport().GuiReleaseFocus();

        var overlay = new ColorRect
        {
            Name = "CreatorCardSheet",
            Color = new Color(Colors.Black, ModalOverlayOpacity),
            MouseFilter = MouseFilterEnum.Stop,
            FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled,
            ZIndex = ModalOverlayZIndex
        };
        owner.AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        overlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer();
        var chrome = DialogPanel();
        if (options.PhotoPrompt)
            chrome.SetContentMarginAll(PhotoPromptPadding);
        panel.AddThemeStyleboxOverride("panel", chrome);
        center.AddChild(panel);
        void FitPanel()
        {
            panel.CustomMinimumSize = ((Vector2)options.MinimumSize).Min((owner.Size - Vector2.One * FloatingInset * 2).Max(Vector2.Zero));
        }

        FitPanel();
        owner.Resized += FitPanel;
        var stack = new VBoxContainer();
        int separation = options.PhotoPrompt ? InspectorPadding : PropertiesSeparation;
        stack.AddThemeConstantOverride("separation", separation);
        panel.AddChild(stack);
        var header = new HBoxContainer();
        stack.AddChild(header);
        Text(header, options.Title, TitleFontSize).SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var content = new VBoxContainer();
        stack.AddChild(content);
        var error = Text(stack, "");
        error.Name = "CreatorCardSheetError";
        error.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        error.Hide();
        var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        actions.AddThemeConstantOverride("separation", separation);
        stack.AddChild(actions);

        Button dismiss;
        if (options.DismissText is null)
        {
            actions.Hide();
            dismiss = new Button { Text = "×", Flat = true, AccessibilityName = "Close", TooltipText = "Close", CustomMinimumSize = new(CreatorControlHeight, CreatorControlHeight) };
            header.AddChild(dismiss);
        }
        else
        {
            dismiss = new Button { Text = options.DismissText, CustomMinimumSize = new(0, CreatorControlHeight) };
            actions.AddChild(dismiss);
        }
        dismiss.Pressed += Close;
        dismiss.GrabFocus(hideFocus: true);
        return new(content, actions, error, Close);

        void Close()
        {
            owner.Resized -= FitPanel;
            overlay.Hide();
            owner.RemoveChild(overlay);
            overlay.QueueFree();
            owner.FocusBehaviorRecursive = previousFocusBehavior;
            closed();
            if (previousFocus is not null && GodotObject.IsInstanceValid(previousFocus) && previousFocus.IsVisibleInTree())
                previousFocus.GrabFocus();
        }
    }

    private static void BuildCardBrowser(CardSheet sheet, Button load, Action<CharacterCard> select)
    {
        var personalities = Assets.Instance.Personalities;
        var catalog = CharacterCards.Catalog();
        var cards = new List<BrowserCard>(catalog.Count);
        foreach (var card in catalog)
        {
            string name = $"{card.Member.Family} {card.Member.Given}".Trim();
            cards.Add(new(card, name, Path.GetFileName(card.Path), personalities.DisplayName(card.Member.Personality)));
        }

        var columns = new GridContainer { Columns = 2, SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("h_separation", InspectorPadding);
        columns.AddThemeConstantOverride("v_separation", PanelHorizontalMargin);
        sheet.Content.AddChild(columns);
        var search = new LineEdit
        {
            PlaceholderText = "Search by name or filename",
            AccessibilityName = "Search character cards",
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new(0, ToolbarButtonSize)
        };
        columns.AddChild(search);
        var filters = new HBoxContainer { AccessibilityName = "Card gender", CustomMinimumSize = new(CardDetailsWidth, 0) };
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
        var empty = Text(gallery, "No matching cards");
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        empty.MouseFilter = MouseFilterEnum.Ignore;
        empty.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var details = new VBoxContainer();
        columns.AddChild(details);
        var cover = new TextureRect
        {
            Name = "CoverPreview",
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        };
        details.AddChild(cover);
        var characterName = Text(details, "", TitleFontSize);
        var personality = Text(details, "");
        details.AddChild(new HSeparator());
        var filename = Text(details, "");
        var modified = Text(details, "");
        foreach (var label in new[] { characterName, personality, filename, modified })
        {
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.MouseFilter = MouseFilterEnum.Pass;
        }
        filename.Modulate = Muted;
        modified.Modulate = Muted;

        var actions = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        sheet.Actions.AddChild(actions);
        sheet.Actions.MoveChild(actions, 0);
        Text(actions, "Sort by");
        var sort = new OptionButton { AccessibilityName = "Sort cards by" };
        foreach (var order in Enum.GetValues<CardSort>())
            sort.AddItem(order == CardSort.LastModified ? "Last modified" : order.ToString(), (int)order);
        sort.Select(sort.GetItemIndex((int)CardSort.Filename));
        actions.AddChild(sort);
        var direction = new Button { Text = "↑", TooltipText = "Ascending · reverse order", AccessibilityName = "Reverse sort order" };
        actions.AddChild(direction);
        var count = Text(actions, "");
        count.Modulate = Muted;
        var portraits = new Dictionary<string, ImageTexture?>(StringComparer.Ordinal);
        var results = new List<BrowserCard>(cards.Count);
        BrowserCard? selected = null;
        CardSort orderBy = CardSort.Filename;
        bool descending = false;
        var group = new ButtonGroup();
        var idleStyle = NavigationStyle(false);
        var selectedStyle = NavigationStyle(true);
        var selectedGender = CardGender.All;
        foreach (var gender in new[] { CardGender.All, CardGender.Male, CardGender.Female })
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
            direction.TooltipText = descending ? "Descending · reverse order" : "Ascending · reverse order";
            cards.Sort(CompareCards);
            Populate();
        }

        int CompareCards(BrowserCard first, BrowserCard second)
        {
            var comparer = StringComparer.CurrentCultureIgnoreCase;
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
            gallery.Clear();
            results.Clear();
            int selection = 0;
            string query = search.Text.Trim();
            foreach (var card in cards)
            {
                if (selectedGender != CardGender.All && (CardGender)card.Card.Member.Gender != selectedGender)
                    continue;
                if (!card.Name.Contains(query, StringComparison.OrdinalIgnoreCase) && !card.Filename.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!portraits.TryGetValue(card.Card.Path, out var portrait))
                {
                    portrait = CharacterCardImages.PortraitTexture(card.Card.Member.Portrait);
                    portraits.Add(card.Card.Path, portrait);
                }
                int index = gallery.AddItem(card.Name.Length == 0 ? card.Filename : card.Name, portrait);
                gallery.SetItemTooltip(index, card.Filename);
                results.Add(card);
                if (ReferenceEquals(selected, card))
                    selection = index;
            }

            count.Text = results.Count == 1 ? "1 card" : $"{results.Count} cards";
            empty.Visible = results.Count == 0;
            details.Visible = results.Count > 0;
            load.Disabled = results.Count == 0;
            if (results.Count == 0)
            {
                selected = null;
                cover.Texture = null;
                return;
            }

            gallery.Select(selection);
            gallery.EnsureCurrentIsVisible();
            SelectCard(selection);
        }

        void SelectCard(long index)
        {
            var card = results[(int)index];
            if (ReferenceEquals(selected, card))
                return;

            selected = card;
            cover.Texture = CharacterCardImages.CoverTexture(card.Card.Member) ?? portraits[card.Card.Path];
            characterName.Text = card.Name;
            characterName.TooltipText = card.Name;
            personality.Text = card.Personality;
            personality.TooltipText = card.Personality;
            filename.Text = card.Filename;
            filename.TooltipText = card.Filename;
            modified.Text = card.Card.Modified == 0 ? "" : DateTimeOffset.FromUnixTimeSeconds((long)card.Card.Modified).ToLocalTime().ToString("g");
            modified.TooltipText = $"Last modified {modified.Text}";
        }

        void ActivateCard(long index)
        {
            SelectCard(index);
            LoadSelected();
        }

        void LoadSelected()
        {
            if (selected is null)
                return;

            try
            {
                select(selected.Card);
                sheet.Close();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                sheet.ShowError(error.Message);
            }
        }
    }
}
