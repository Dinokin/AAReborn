using Godot;
using AAReborn.AssetLoading;
using AAReborn.Storage.Saves;
using AAReborn.Ui.Creator;

namespace AAReborn.Ui.Menus;

internal enum TitleChoice
{
    NewGame = 0,
    LoadGame = 1,
    Config = 2,
    Quit = 3,
    Creator = 4,
    Poser = 5,
}

public partial class TitleMenu : Control
{
    private static readonly string[] MenuActions = ["New Game", "Load Game", "Config", "Quit"];
    private static readonly Vector2 CreatorLauncherPosition = new(1224, 8);
    private static readonly Vector2 CreatorLauncherSize = new(48, 48);

    private TextureButton? _returnFocus;

    internal event Action<TitleChoice>? Chosen;

    internal bool BindButtons()
    {
        for (int choiceIndex = 0; choiceIndex < MenuActions.Length; choiceIndex++)
        {
            var button = GetChild<TextureButton>(choiceIndex);
            var normal = Assets.Instance.Texture($"sp_14_01_{choiceIndex:00}.tga");
            var hover = Assets.Instance.Texture($"sp_14_02_{choiceIndex:00}.tga");
            if (normal is null || hover is null)
                return false;

            button.TextureNormal = normal;
            button.TextureHover = hover;
            button.TextureFocused = hover;
            button.TextureDisabled = normal;
            button.AccessibilityName = MenuActions[choiceIndex];
            var choice = (TitleChoice)choiceIndex;
            button.Pressed += () => Choose(choice, button);
        }

        return true;
    }

    internal void AddEditorLaunchers()
    {
        var button = new TextureButton
        {
            Name = "CharacterCreator",
            AccessibilityName = "Character Creator",
            Position = CreatorLauncherPosition,
            Size = CreatorLauncherSize,
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = Assets.Instance.Texture("sp_07_01_19.tga")
        };
        AddChild(button);

        // Original circular buttons use an additive highlight, shared with the roster.
        var glow = new TextureRect
        {
            Texture = Assets.Instance.Texture("sp_07_02_00.bmp"),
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
        ButtonHighlight.Bind(button, glow);

        button.Pressed += () => Choose(TitleChoice.Creator, button);

        var poser = new TextureButton
        {
            Name = "PoserLauncher",
            AccessibilityName = "Poser",
            TooltipText = "Poser",
            Position = CreatorLauncherPosition - new Vector2(CreatorLauncherSize.X + 8, 0),
            Size = CreatorLauncherSize,
            TextureNormal = CreatorIcons.Get("photo"),
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered
        };
        AddChild(poser);
        poser.Pressed += () => Choose(TitleChoice.Poser, poser);
    }

    private void Choose(TitleChoice choice, TextureButton button)
    {
        if (choice == TitleChoice.LoadGame)
        {
            RefreshLoadAvailability();
            if (button.Disabled)
                return;
        }

        _returnFocus = button;
        Chosen?.Invoke(choice);
    }

    internal void RefreshLoadAvailability()
    {
        GetNode<TextureButton>("LoadGame").Disabled = !ClassSaveStore.HasSaves();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusIn && IsNodeReady() && Visible)
            RefreshLoadAvailability();
    }

    internal void RestoreFocus(bool mouseNavigation)
    {
        if (mouseNavigation)
        {
            _returnFocus = null;

            return;
        }

        if (_returnFocus is not null && IsInstanceValid(_returnFocus))
        {
            var focusButton = _returnFocus.Disabled ? GetNode<TextureButton>("NewGame") : _returnFocus;
            focusButton.GrabFocus();
            _returnFocus = null;
        }
    }

    internal void ReleasePointerFocus(InputEventMouse mouse)
    {
        // A focus exit cancels Godot's pending button press.
        if (mouse is InputEventMouseMotion motion && !motion.ButtonMask.HasFlag(MouseButtonMask.Left) && GetViewport().GuiGetFocusOwner() is TextureButton button && IsAncestorOf(button))
            button.ReleaseFocus();
    }

    internal bool TryFocusNavigation(InputEvent input)
    {
        if (!Visible || ProcessMode != ProcessModeEnum.Inherit || GetViewport().GuiGetFocusOwner() is not null ||
            (!input.IsActionPressed("ui_focus_next") && !input.IsActionPressed("ui_left") && !input.IsActionPressed("ui_right")))
        {
            return false;
        }

        GetNode<TextureButton>("NewGame").GrabFocus();

        return true;
    }
}
