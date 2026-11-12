using Godot;

public partial class Title
{
    private CreatorScreen? _creator;
    private void AddCreatorLauncher()
    {
        // Keep the four original menu entries and their artwork/layout intact.
        var button = new TextureButton
        {
            Name = "CharacterCreator", AccessibilityName = "Character Creator",
            Position = new(1224, 8), Size = new(48, 48), IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = Texture("sp_03_00_10.bmp"), TextureHover = Texture("sp_03_00_09.bmp"),
            TextureFocused = Texture("sp_03_00_09.bmp")
        };
        _menu.AddChild(button);
        // Show the existing person emblem in the square launcher, without tooltip text.
        var person = new TextureRect { Texture = Texture("sp_07_01_19.tga"), Position = new(3, 3), Size = new(42, 42),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore };
        button.AddChild(person);
        button.Pressed += () =>
        {
            _returnFocus = button;
            FadeTo(() =>
            {
                _menu.Hide(); _creator = new CreatorScreen { Name = "CharacterCreator" };
                _creator.Closed += () => FadeTo(CloseCreator, _cancelSound);
                AddChild(_creator);
            }, _confirmSound);
        };
    }
    private void CloseCreator()
    {
        if (_creator is null) return;
        RemoveChild(_creator); _creator.QueueFree(); _creator = null;
        _menu.Show(); SetMenuActive(true); RestoreFocus();
    }
}
