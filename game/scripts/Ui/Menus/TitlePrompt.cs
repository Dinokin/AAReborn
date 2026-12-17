using Godot;

namespace AAReborn.Ui.Menus;

public partial class TitlePrompt : ColorRect
{
    internal event Action? Confirmed;
    internal event Action? Cancelled;

    internal void BindArt(Texture2D panel, Texture2D yesArt, Texture2D noArt)
    {
        GetNode<TextureRect>("PanelArt").Texture = panel;
        TextureButton yes = GetNode<TextureButton>("Yes");
        TextureButton no = GetNode<TextureButton>("No");
        yes.TextureHover = yes.TextureFocused = yesArt;
        no.TextureHover = no.TextureFocused = noArt;
        yes.Pressed += () => Confirmed?.Invoke();
        no.Pressed += () => Cancelled?.Invoke();
    }

    internal void Open(Texture2D panel)
    {
        GetNode<TextureRect>("PanelArt").Texture = panel;
        GetParent().MoveChild(this, -1);
        Show();
        GetNode<TextureButton>("No").GrabFocus();
    }

    internal bool TryCancel(InputEvent input)
    {
        if (!Visible || !input.IsActionPressed("ui_cancel"))
            return false;

        Cancelled?.Invoke();

        return true;
    }
}