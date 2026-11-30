using Godot;
using Timer = Godot.Timer;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Class;

namespace AAReborn.Ui.Menus;

public partial class BedroomScreen : ClassMenuScreen
{
    private const int QuitButtonX = 8;
    private const int TitleButtonX = 80;
    private const int SaveButtonX = 152;
    private const int LoadButtonX = 224;
    private const int FooterButtonY = 664;
    private const int FooterButtonSize = 48;

    public event Action<MenuAction, Control>? ActionRequested;

    protected override Texture2D? LoadBackground()
    {
        var saves = GameSession.Instance;
        var active = saves.ActiveDetails();
        var room = active is not null && active.Roster.TryGetValue(active.PlayerSeat, out var player) && player.Gender == 1
            ? "MP44_00.bmp"
            : "MP43_00.bmp";
        if (!saves.IsMorning)
        {
            room = "Y_" + room;
        }

        return Assets.Instance.Texture("jg2p08_00_00", room);
    }

    public void RefreshRoom()
    {
        GetNode<TextureRect>("Background").Texture = LoadBackground();
        RefreshHud();
    }

    public override void _Ready()
    {
        AddFooterButton(MenuAction.Quit, "sp_07_01_00.tga", QuitButtonX);
        AddFooterButton(MenuAction.Title, "sp_07_01_01.tga", TitleButtonX);
        AddFooterButton(MenuAction.Save, "sp_07_01_02.tga", SaveButtonX);
        AddFooterButton(MenuAction.Load, "sp_07_01_03.tga", LoadButtonX);
        base._Ready();
        if (MissingAssets)
        {
            return;
        }

        var roster = GetNode<TextureButton>("HUD/Roster");
        roster.TextureNormal = Assets.Instance.Texture("sp_07_00_00.tga");
        roster.Pressed += () => ActionRequested?.Invoke(MenuAction.Roster, roster);
        StyleButton(roster, "sp_03_00_10.bmp", "sp_03_00_09.bmp");
        var sleep = GetNode<TextureButton>("HUD/Sleep");
        sleep.TextureNormal = Assets.Instance.Texture("sp_07_00_02.tga");
        sleep.Pressed += () => ActionRequested?.Invoke(MenuAction.Sleep, sleep);
        StyleButton(sleep, "sp_03_00_10.bmp", "sp_03_00_09.bmp");
        var depart = GetNode<TextureButton>("HUD/Depart");
        depart.Pressed += () => ActionRequested?.Invoke(MenuAction.Depart, depart);
        StyleButton(depart, "sp_03_00_10.bmp", "sp_03_00_09.bmp");
        RefreshHud();
        GetNode<Timer>("SavedTimer").Timeout += GetNode<TextureRect>("Saved").Hide;
    }

    private void RefreshHud()
    {
        var saves = GameSession.Instance;
        bool morning = saves.IsMorning;
        bool sunday = saves.Weekday == DayOfWeek.Sunday;
        var weekday = GetNode<TextureRect>("HUD/Weekday");
        string weekdayArt = $"sp_06_02_{(int)saves.Weekday:00}.tga";
        weekday.Texture = Assets.Instance.Texture(weekdayArt);
        weekday.AccessibilityName = saves.Weekday.ToString();

        GetNode<TextureButton>("Save").Visible = !morning;
        GetNode<TextureButton>("Load").Visible = !morning;
        var sleep = GetNode<TextureButton>("HUD/Sleep");
        sleep.Visible = !morning;
        sleep.Disabled = !saves.CanSleep;
        sleep.TooltipText = sleep.Disabled ? "Add a character to the roster to sleep." : "";
        RefreshButtonArt(sleep);

        var depart = GetNode<TextureButton>("HUD/Depart");
        depart.Visible = morning;
        depart.Disabled = !saves.CanLeaveBedroom;
        RefreshButtonArt(depart);
        if (morning)
        {
            string departArt = sunday ? "sp_07_00_03.tga" : "sp_07_00_01.tga";
            depart.TextureNormal = Assets.Instance.Texture(departArt);
            depart.AccessibilityName = sunday ? "Go out" : "Go to campus";
        }
    }

    public void ShowSaved()
    {
        GetNode<TextureRect>("Saved").Show();
        GetNode<Timer>("SavedTimer").Start();
    }

    private void AddFooterButton(MenuAction action, string asset, int x)
    {
        string label = action.ToString();
        var button = new TextureButton
        {
            Name = label,
            AccessibilityName = label,
            Position = new Vector2(x, FooterButtonY),
            Size = new Vector2(FooterButtonSize, FooterButtonSize),
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = Assets.Instance.Texture(asset),
        };
        button.Pressed += () => ActionRequested?.Invoke(action, button);
        AddChild(button);
    }
}
