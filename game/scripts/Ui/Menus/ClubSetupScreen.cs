using Godot;
using AAReborn.Gameplay.Class;

namespace AAReborn.Ui.Menus;

public partial class ClubSetupScreen : ClassMenuScreen
{
    private const string InputThemePath = "res://game/themes/class_input_theme.tres";
    private const int FirstClubRowY = 240;
    private const int ClubRowHeight = 32;
    private const int ClubIconX = 392;
    private const int ClubIconSize = 32;
    private const int ClubNameX = 424;
    private const int ClubNameWidth = 256;
    private const int MaximumClubNameCharacters = 9;
    private const int CategoryColumns = 2;
    private const int FirstCategoryX = 688;
    private const int FirstCategoryY = 248;
    private const int CategoryColumnSpacing = 96;
    private const int CategoryRowSpacing = 48;
    private const int CategoryButtonWidth = 96;
    private const int CategoryButtonHeight = 40;

    private static readonly string[] DefaultNames =
        ["Track", "Swimming", "Baseball", "Volley", "Dojo", "Fine arts", "Culture", "Other"];
    private static readonly string[] CategoryNames =
        ["Running", "Swimming", "Outdoor ball game", "Indoor ball game",
         "Martial arts", "Music", "Japanese culture", "Other"];

    public event Action? Confirmed;
    public event Action? NameClicked;
    public event Action? CategoryClicked;

    private readonly List<LineEdit> _names = [];
    private readonly List<int> _categories = [];
    private readonly List<TextureRect> _icons = [];
    private readonly List<Texture2D?> _iconArt = [];
    private readonly List<TextureButton> _typeButtons = [];
    private TextureRect _rowSelection = null!;
    private TextureRect _typeSelection = null!;
    private int _selectedRow;

    public override void _Ready()
    {
        base._Ready();
        if (MissingAssets)
        {
            return;
        }

        _rowSelection = GetNode<TextureRect>("RowSelection");
        _typeSelection = GetNode<TextureRect>("TypeSelection");
        var inputTheme = GD.Load<Theme>(InputThemePath);
        var hoverArt = Texture("sp_11_00_02.bmp");
        for (var categoryIndex = 0; categoryIndex < CategoryNames.Length; categoryIndex++)
        {
            global::System.Collections.Generic.List<global::Godot.Texture2D?> categoryIcons = _iconArt;
            string categoryArt = $"sp_11_01_{categoryIndex:00}.tga";
            global::Godot.Texture2D? categoryTexture = Texture(categoryArt);
            categoryIcons.Add(categoryTexture);
            BuildRow(categoryIndex, inputTheme);
            BuildTypeButton(categoryIndex, hoverArt);
        }

        SelectRow(0);
        GetNode<TextureButton>("Done").Pressed += () => Confirmed?.Invoke();
    }

    private void BuildRow(int clubIndex, Theme inputTheme)
    {
        var rowY = FirstClubRowY + clubIndex * ClubRowHeight;
        var icon = new TextureRect
        {
            Position = new Vector2(ClubIconX, rowY),
            Size = new Vector2(ClubIconSize, ClubIconSize),
            Texture = _iconArt[clubIndex],
            MouseFilter = MouseFilterEnum.Ignore,
        };
        GetNode<Control>("Icons").AddChild(icon);
        _icons.Add(icon);
        _categories.Add(clubIndex);

        var nameInput = new LineEdit
        {
            Name = $"Club{clubIndex + 1}",
            Position = new Vector2(ClubNameX, rowY),
            Size = new Vector2(ClubNameWidth, ClubRowHeight),
            Theme = inputTheme,
            ThemeTypeVariation = "ClubName",
            Text = DefaultNames[clubIndex],
            MaxLength = MaximumClubNameCharacters,
            AccessibilityName = $"Club {clubIndex + 1} name",
            MouseDefaultCursorShape = CursorShape.Arrow,
        };
        GetNode<Control>("Names").AddChild(nameInput);
        _names.Add(nameInput);
        nameInput.GuiInput += OnNameInput;
        nameInput.FocusEntered += () => SelectRow(clubIndex);
        nameInput.TextSubmitted += _ => nameInput.ReleaseFocus();
    }

    private void OnNameInput(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
        {
            NameClicked?.Invoke();
        }
    }

    private void BuildTypeButton(int categoryIndex, Texture2D? hoverArt)
    {
        int x = FirstCategoryX + categoryIndex % CategoryColumns * CategoryColumnSpacing;
        int y = FirstCategoryY + categoryIndex / CategoryColumns * CategoryRowSpacing;
        var button = new TextureButton
        {
            Position = new Vector2(x, y),
            Size = new Vector2(CategoryButtonWidth, CategoryButtonHeight),
            AccessibilityName = CategoryNames[categoryIndex],
        };
        GetNode<Control>("Categories").AddChild(button);
        _typeButtons.Add(button);
        button.Pressed += () => SetCategory(categoryIndex);

        var glow = new TextureRect
        {
            Texture = hoverArt,
            Material = Glow,
            MouseFilter = MouseFilterEnum.Ignore
        };
        button.AddChild(glow);

        void Refresh()
        {
            glow.Visible = button.IsHovered() || button.HasFocus();
        }

        button.MouseEntered += Refresh;
        button.MouseExited += Refresh;
        button.FocusEntered += Refresh;
        button.FocusExited += Refresh;
        Refresh();
    }

    private void SelectRow(int clubIndex)
    {
        _selectedRow = clubIndex;
        var rowSelection = _rowSelection;
        float x = _rowSelection.Position.X;
        int rowY = FirstClubRowY + clubIndex * ClubRowHeight;
        rowSelection.Position = new Vector2(x, rowY);
        _typeSelection.Position = _typeButtons[_categories[clubIndex]].Position;
    }

    private void SetCategory(int categoryIndex)
    {
        CategoryClicked?.Invoke();
        if (_categories[_selectedRow] == categoryIndex)
        {
            return;
        }

        _categories[_selectedRow] = categoryIndex;
        _icons[_selectedRow].Texture = _iconArt[categoryIndex];
        _typeSelection.Position = _typeButtons[categoryIndex].Position;
    }

    public IReadOnlyList<Club> ClubDetails()
    {
        return _names.Select(
            (nameInput, clubIndex) =>
            {
                string clubName = nameInput.Text.StripEdges();

                return new Club(clubName, _categories[clubIndex]);
            }).ToArray();
    }
}
