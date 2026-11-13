using Godot;
using Timer = Godot.Timer;

public partial class BedroomScreen : ClassMenuScreen
{
    public event Action<string, Control>? ActionRequested;

    protected override Texture2D? LoadBackground()
    {
        var saves = ClassSaves.Instance;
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
        AddFooterButton("Quit", "sp_07_01_00.tga", 8);
        AddFooterButton("Title", "sp_07_01_01.tga", 80);
        AddFooterButton("Save", "sp_07_01_02.tga", 152);
        AddFooterButton("Load", "sp_07_01_03.tga", 224);
        base._Ready();
        if (MissingAssets)
        {
            return;
        }

        var roster = GetNode<TextureButton>("HUD/Roster");
        roster.TextureNormal = Texture("sp_07_00_00.tga");
        roster.Pressed += () => ActionRequested?.Invoke("roster", roster);
        var sleep = GetNode<TextureButton>("HUD/Sleep");
        sleep.TextureNormal = Texture("sp_07_00_02.tga");
        sleep.Pressed += () => ActionRequested?.Invoke("sleep", sleep);
        StyleButton(sleep, "sp_03_00_10.bmp", "sp_03_00_09.bmp");
        var depart = GetNode<TextureButton>("HUD/Depart");
        depart.Pressed += () => ActionRequested?.Invoke("depart", depart);
        StyleButton(depart, "sp_03_00_10.bmp", "sp_03_00_09.bmp");
        RefreshHud();
        GetNode<Timer>("SavedTimer").Timeout += GetNode<TextureRect>("Saved").Hide;
    }

    private void RefreshHud()
    {
        var saves = ClassSaves.Instance;
        bool morning = saves.IsMorning;
        bool sunday = saves.Weekday == DayOfWeek.Sunday;
        var weekday = GetNode<TextureRect>("HUD/Weekday");
        weekday.Texture = Texture($"sp_06_02_{(int)saves.Weekday:00}.tga");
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
            depart.TextureNormal = Texture(sunday ? "sp_07_00_03.tga" : "sp_07_00_01.tga");
            depart.AccessibilityName = sunday ? "Go out" : "Go to campus";
        }
    }

    public void ShowSaved()
    {
        GetNode<TextureRect>("Saved").Show();
        GetNode<Timer>("SavedTimer").Start();
    }

    private void AddFooterButton(string label, string asset, int x)
    {
        var button = new TextureButton
        {
            Name = label,
            AccessibilityName = label,
            Position = new Vector2(x, 664),
            Size = new Vector2(48, 48),
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = Texture(asset),
        };
        button.Pressed += () => ActionRequested?.Invoke(label.ToLowerInvariant(), button);
        AddChild(button);
    }
}
