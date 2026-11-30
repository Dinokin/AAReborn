using AAReborn.AssetLoading;
using Godot;
using AAReborn.Gameplay.Class;

namespace AAReborn.Ui.Menus;

internal sealed partial class ClubPicker : ClassMenuScreen
{
    private const int RowsLeft = 496;
    private const int RowsTop = 240;
    private const int RowWidth = 288;
    private const int RowHeight = 32;
    private const int LabelFontSize = 17;
    private const int FocusBorderWidth = 2;
    private static readonly Rect2 PanelBounds = new(488, 192, 304, 368);
    private static readonly Rect2 IconBounds = new(0, 0, 32, 32);
    private static readonly Rect2 SelectionBounds = new(32, 0, 256, 32);
    private static readonly Rect2 LabelBounds = new(59, 0, 223, 32);
    private static readonly Rect2 DoneBounds = new(704, 504, 48, 48);
    private static readonly Color LabelColor = new("#17233b");
    private readonly List<TextureButton> _rows = [];
    private int _selectedClub;

    internal IReadOnlyList<Club> Clubs
    {
        get; init;
    } = [];
    internal event Action? SelectionChanged;
    internal event Action<int>? Confirmed;

    public override void _Ready()
    {
        CloseOnEscape = false;
        PrepareButtonArt();
        AddArt(this, PanelBounds, "sp_11_02_00.tga");
        var focusStyle = new StyleBoxFlat
        {
            DrawCenter = false,
            BorderColor = LabelColor,
        };
        focusStyle.SetBorderWidthAll(FocusBorderWidth);
        for (int index = 0; index < Clubs.Count; index++)
        {
            int clubIndex = index;
            var club = Clubs[index];
            var row = new TextureButton
            {
                Name = $"ClubRow{index}",
                AccessibilityName = club.Name,
                TooltipText = club.Name,
                Position = new(RowsLeft, RowsTop + RowHeight * index),
                Size = new(RowWidth, RowHeight),
                IgnoreTextureSize = true,
                MouseDefaultCursorShape = CursorShape.PointingHand,
            };
            AddChild(row);
            AddArt(row, IconBounds, $"sp_11_01_{club.Category:00}.tga");
            AddArt(row, SelectionBounds, "sp_11_00_01.tga").Name = "Selection";
            var label = new Label
            {
                Text = club.Name,
                Position = LabelBounds.Position,
                Size = LabelBounds.Size,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            };
            label.AddThemeColorOverride("font_color", LabelColor);
            label.AddThemeFontSizeOverride("font_size", LabelFontSize);
            row.AddChild(label);
            var focus = new Panel
            {
                MouseFilter = MouseFilterEnum.Ignore,
                Visible = false,
            };
            focus.AddThemeStyleboxOverride("panel", focusStyle);
            row.AddChild(focus);
            focus.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            row.Draw += () => focus.Visible = row.HasFocus(ignoreHiddenFocus: true);
            row.Pressed += () => ChooseClub(clubIndex);
            _rows.Add(row);
        }

        var done = new TextureButton
        {
            Name = "ClubDone",
            AccessibilityName = "Confirm club",
            Position = DoneBounds.Position,
            Size = DoneBounds.Size,
            IgnoreTextureSize = true,
            Disabled = _rows.Count == 0,
        };
        AddChild(done);
        StyleButton(done);
        done.Pressed += () => Confirmed?.Invoke(_selectedClub);
    }

    internal void SetSelection(int club)
    {
        _selectedClub = club;
        for (int index = 0; index < _rows.Count; index++)
            _rows[index].GetNode<TextureRect>("Selection").Visible = index == club;
    }

    private void ChooseClub(int club)
    {
        SetSelection(club);
        SelectionChanged?.Invoke();
    }

    private TextureRect AddArt(Control parent, Rect2 bounds, string file)
    {
        var art = new TextureRect
        {
            Position = bounds.Position,
            Size = bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = Assets.Instance.Texture(file),
        };
        parent.AddChild(art);

        return art;
    }
}
