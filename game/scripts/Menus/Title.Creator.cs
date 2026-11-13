using Godot;

public partial class Title
{
    private CreatorScreen? _creator;

    private void AddCreatorLauncher()
    {
        // Keep the four original menu entries and their artwork/layout intact.
        var button = new TextureButton
        {
            Name = "CharacterCreator",
            AccessibilityName = "Character Creator",
            Position = new(1224, 8),
            Size = new(48, 48),
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = Texture("sp_07_01_19.tga")
        };
        _menu.AddChild(button);
        // Original circular buttons use an additive highlight, shared with the roster.
        var glow = new TextureRect
        {
            Texture = Texture("sp_07_02_00.bmp"),
            Size = button.Size,
            Material = new CanvasItemMaterial
            {
                BlendMode = CanvasItemMaterial.BlendModeEnum.Add
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false
        };
        button.AddChild(glow);

        void Highlight()
        {
            glow.Visible = button.IsHovered() || button.HasFocus();
        }

        button.MouseEntered += Highlight;
        button.MouseExited += Highlight;
        button.FocusEntered += Highlight;
        button.FocusExited += Highlight;
        button.Pressed += () =>
        {
            _returnFocus = button;
            FadeTo(
                () =>
            {
                _music.Stop();
                _menu.Hide();
                _creator = new CreatorScreen
                {
                    Name = "CharacterCreator"
                };
                _creator.Closed += () => FadeTo(CloseCreator, _cancelSound);
                AddChild(_creator);
            },
                _confirmSound);
        };
    }

    private void CloseCreator()
    {
        if (_creator is null)
        {
            return;
        }

        RemoveChild(_creator);
        _creator.QueueFree();
        _creator = null;
        PlayMusic(TitleMusic);
        _menu.Show();
        SetMenuActive(true);
        RestoreFocus();
    }
}
