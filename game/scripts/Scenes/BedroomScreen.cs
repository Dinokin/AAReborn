using Godot;
using Timer = Godot.Timer;

public partial class BedroomScreen : ClassMenuScreen
{
    public event Action<string, Control>? ActionRequested;

    protected override Texture2D? LoadBackground()
    {
        var active = ClassSaves.Instance.ActiveDetails();
        // New and loaded classes enter the evening bedroom before the first sleep.
        var room = active is not null && active.Roster.TryGetValue(active.PlayerSeat, out var player) && player.Gender == 1
            ? "Y_MP44_00.bmp"
            : "Y_MP43_00.bmp";
        return Assets.Instance.Texture("jg2p08_00_00", room);
    }

    public void RefreshBackground() => GetNode<TextureRect>("Background").Texture = LoadBackground();

    public override void _Ready()
    {
        AddFooterButton("Quit", "sp_07_01_00.tga", 8);
        AddFooterButton("Title", "sp_07_01_01.tga", 80);
        AddFooterButton("Save", "sp_07_01_02.tga", 152);
        AddFooterButton("Load", "sp_07_01_03.tga", 224);
        base._Ready();

        var roster = GetNode<TextureButton>("HUD/Roster");
        roster.TextureNormal = Texture("sp_07_00_00.tga");
        roster.Pressed += () => ActionRequested?.Invoke("roster", roster);
        var sleep = GetNode<TextureButton>("HUD/Sleep");
        sleep.TextureNormal = Texture("sp_07_00_02.tga");
        Overlay(sleep, "DisabledShade", "sp_03_00_09.bmp", Shade);
        GetNode<Timer>("SavedTimer").Timeout += GetNode<TextureRect>("Saved").Hide;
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
