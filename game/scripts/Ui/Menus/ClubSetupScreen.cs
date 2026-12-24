using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Class;
using Godot;

namespace AAReborn.Ui.Menus;

public partial class ClubSetupScreen : ClassSetupScreen
{
    // DEVIATION: allow names up to the save field capacity so longer translated names fit.
    private const int ClubNameLimit = ClassSaveFile.ClubNameBytes - 1;
    private static readonly string[] DefaultNames = ["Track", "Swimming", "Baseball", "Volley", "Dojo", "Fine arts", "Culture", "Other"];
    private static readonly string[] CategoryNames = ["Running", "Swimming", "Outdoor ball game", "Indoor ball game", "Martial arts", "Music", "Japanese culture", "Other"];
    private static readonly string[] IconNames = ["track", "swimming", "baseball", "volley", "dojo", "music", "culture", "other"];
    private readonly Button[] _activities = new Button[CategoryNames.Length];
    private readonly Club[] _clubs = new Club[DefaultNames.Length];

    private readonly ColorRect _editor = new()
    {
        Name = "Editor",
        Color = new Color("021738ac"),
        Visible = false,
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled
    };

    private readonly Slot[] _slots = new Slot[DefaultNames.Length];
    private int _activity;
    private Button _apply = null!;
    private Label _count = null!;
    private int _editing;
    private LineEdit _name = null!;

    public event Action? Confirmed;
    public event Action? NameClicked;
    public event Action? CategoryClicked;

    public override void _Ready()
    {
        SetProcessInput(false);
        BuildFrame(TextFor("clubs.heading", "Club Setup"), TextFor("title.start_game", "Start Game"), new Vector2(640, 582), true);
        Done.Pressed += () => Confirmed?.Invoke();
        // DEVIATION: original edited names and categories inline. Stage both in a dialog so Cancel leaves the slot untouched.
        AddChild(_editor);
        _editor.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Panel form = Card(_editor, TextFor("clubs.edit", "Edit club"), new Rect2(348, 150, 584, 420));
        UiLayout.Anchor(form, LayoutPreset.Center);
        form.Name = "Form";
        string name = TextFor("clubs.name", "Club name");
        Caption(form, name, new Rect2(22, 66, 131, 44));
        _count = Caption(form, "", new Rect2(426, 66, 136, 44), 15);
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        _name = Field(form, name, new Rect2(156, 66, 270, 44), ClubNameLimit);
        _name.Name = "ClubName";
        _name.TextChanged += UpdateCount;
        _name.TextSubmitted += _ => Apply();
        Caption(form, TextFor("clubs.activity", "Activity"), new Rect2(22, 115, 540, 30));
        var group = new ButtonGroup();
        var activityTheme = new Theme();

        foreach (string state in new[]
        {
            "normal", "hover", "pressed", "hover_pressed"
        })
        {
            var style = (StyleBoxFlat)Theme.GetStylebox(state, "Button").Duplicate();
            style.ContentMarginLeft = 12;
            activityTheme.SetStylebox(state, "Button", style);
        }

        form.Theme = activityTheme;

        for (var index = 0; index < _activities.Length; index++)
            BuildActivity(form, group, index);

        ActionButton(form, "Cancel", TextFor("common.cancel", "Cancel"), new Rect2(20, 354, 172, 52)).Pressed += CloseEditor;
        _apply = ActionButton(form, "Apply", TextFor("common.done", "Done"), new Rect2(392, 354, 172, 52));
        _apply.Pressed += Apply;

        for (var index = 0; index < _clubs.Length; index++)
        {
            _clubs[index] = new Club(DefaultNames[index], index);
            BuildSlot(index);
            Refresh(index);
        }

        MoveChild(_editor, -1);
    }

    internal static Texture2D ActivityIcon(int index)
    {
        string id = IconNames[index];

        return GD.Load<Texture2D>(id == "music" ? "res://game/textures/svgs/music_1.svg" : $"res://game/textures/svgs/{id}.svg");
    }

    private void BuildActivity(Control form, ButtonGroup group, int index)
    {
        var button = new Button
        {
            Name = $"Activity{index}",
            Text = TextFor($"clubs.activity.{IconNames[index]}", CategoryNames[index]),
            Icon = ActivityIcon(index),
            ExpandIcon = true,
            Alignment = HorizontalAlignment.Left,
            ClipText = true,
            ToggleMode = true,
            ButtonGroup = group
        };

        button.AddThemeConstantOverride("h_separation", 12);
        button.AddThemeConstantOverride("icon_max_width", 36);
        button.Pressed += Choose;
        Place(form, button, new Rect2(22 + index % 2 * 274, 148 + index / 2 * 50, 266, 45));
        _activities[index] = button;

        void Choose()
        {
            _activity = index;
            CategoryClicked?.Invoke();
        }
    }

    private void BuildSlot(int index)
    {
        var button = new Button
        {
            Name = $"Club{index + 1}"
        };

        Place(this, button, new Rect2(286 + index % 2 * 360, 200 + index / 2 * 86, 348, 76));
        UiLayout.Anchor(button, LayoutPreset.Center);

        var icon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(button, icon, new Rect2(14, 15, 46, 46));
        Label name = Caption(button, "", new Rect2(72, 9, 230, 30), 19);
        Label activity = Caption(button, "", new Rect2(72, 38, 230, 26), 15);
        activity.RemoveThemeFontOverride("font");
        activity.AddThemeColorOverride("font_color", Muted);
        Caption(button, "✎", new Rect2(310, 0, 30, 76), 21).AddThemeColorOverride("font_color", Primary);
        button.Pressed += () => Edit(index);
        _slots[index] = new Slot(button, icon, name, activity);
    }

    private void Refresh(int index)
    {
        Slot slot = _slots[index];
        Club club = _clubs[index];
        Button activity = _activities[club.Category];
        slot.Icon.Texture = activity.Icon;
        slot.Name.Text = club.Name;
        slot.Activity.Text = activity.Text;
        slot.Card.AccessibilityName = $"{club.Name} · {activity.Text}";
    }

    private void Edit(int index)
    {
        NameClicked?.Invoke();
        _editing = index;
        Club club = _clubs[index];
        _activity = club.Category;
        _activities[_activity].ButtonPressed = true;
        _name.Text = club.Name;
        UpdateCount(club.Name);
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        _editor.Show();
        SetProcessInput(true);
        _name.GrabFocus();
        _name.SelectAll();
    }

    private void UpdateCount(string name)
    {
        _apply.Disabled = !UpdateNameCount(_count, name.StripEdges(), ClubNameLimit);
    }

    private void Apply()
    {
        if (_apply.Disabled)
            return;

        _clubs[_editing] = new Club(_name.Text.StripEdges(), _activity);
        Refresh(_editing);
        CloseEditor();
    }

    private void CloseEditor()
    {
        SetProcessInput(false);
        _editor.Hide();
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
        _slots[_editing].Card.GrabFocus();
    }

    public override void _Input(InputEvent input)
    {
        // LineEdit consumes Escape before it reaches the dialog.
        if (!input.IsActionPressed("ui_cancel"))
            return;

        GetViewport().SetInputAsHandled();
        CloseEditor();
    }

    public override void Back()
    {
        if (_editor.Visible)
            CloseEditor();
        else
            base.Back();
    }

    public IReadOnlyList<Club> ClubDetails() => _clubs;

    private readonly record struct Slot(Button Card, TextureRect Icon, Label Name, Label Activity);
}