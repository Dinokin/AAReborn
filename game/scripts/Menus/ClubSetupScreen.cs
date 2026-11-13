using Godot;

public partial class ClubSetupScreen : ClassMenuScreen
{
    private const string InputThemePath = "res://game/themes/class_input_theme.tres";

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
        for (var index = 0; index < CategoryNames.Length; index++)
        {
            _iconArt.Add(Texture($"sp_11_01_{index:00}.tga"));
            BuildRow(index, inputTheme);
            BuildTypeButton(index, hoverArt);
        }

        SelectRow(0);
        GetNode<TextureButton>("Done").Pressed += () => Confirmed?.Invoke();
    }

    private void BuildRow(int index, Theme inputTheme)
    {
        var y = 240 + index * 32;
        var icon = new TextureRect
        {
            Position = new Vector2(392, y),
            Size = new Vector2(32, 32),
            Texture = _iconArt[index],
            MouseFilter = MouseFilterEnum.Ignore,
        };
        GetNode<Control>("Icons").AddChild(icon);
        _icons.Add(icon);
        _categories.Add(index);

        var field = new LineEdit
        {
            Name = $"Club{index + 1}",
            Position = new Vector2(424, y),
            Size = new Vector2(256, 32),
            Theme = inputTheme,
            ThemeTypeVariation = "ClubName",
            Text = DefaultNames[index],
            MaxLength = 9,
            AccessibilityName = $"Club {index + 1} name",
            MouseDefaultCursorShape = CursorShape.Arrow,
        };
        GetNode<Control>("Names").AddChild(field);
        _names.Add(field);
        field.GuiInput += OnNameInput;
        field.FocusEntered += () => SelectRow(index);
        field.TextSubmitted += _ => field.ReleaseFocus();
    }

    private void OnNameInput(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
        {
            NameClicked?.Invoke();
        }
    }

    private void BuildTypeButton(int index, Texture2D? hoverArt)
    {
        var button = new TextureButton
        {
            Position = new Vector2(688 + index % 2 * 96, 248 + index / 2 * 48),
            Size = new Vector2(96, 40),
            AccessibilityName = CategoryNames[index],
        };
        GetNode<Control>("Categories").AddChild(button);
        _typeButtons.Add(button);
        button.Pressed += () => SetCategory(index);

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

    private void SelectRow(int index)
    {
        _selectedRow = index;
        _rowSelection.Position = new Vector2(_rowSelection.Position.X, 240 + index * 32);
        _typeSelection.Position = _typeButtons[_categories[index]].Position;
    }

    private void SetCategory(int index)
    {
        CategoryClicked?.Invoke();
        if (_categories[_selectedRow] == index)
        {
            return;
        }

        _categories[_selectedRow] = index;
        _icons[_selectedRow].Texture = _iconArt[index];
        _typeSelection.Position = _typeButtons[index].Position;
    }

    public IReadOnlyList<Club> ClubDetails()
    {
        return _names.Select(
            (field, index) => new Club(field.Text.StripEdges(), _categories[index])).ToArray();
    }
}
