using Godot;
using AAReborn.AssetLoading;

namespace AAReborn.Ui;

public partial class ClassMenuScreen : Control
{
    private const string HoverArt = "sp_07_02_00.bmp";
    private const string DisabledArt = "sp_07_02_01.bmp";

    [Export]
    public string PanelArt
    {
        get;
        set;
    } = "";
    [Export]
    public string BackgroundArt
    {
        get;
        set;
    } = "sp_01_05_00.bmp";
    [Export]
    public bool CloseOnEscape
    {
        get;
        set;
    } = true;
    [Export]
    public Godot.Collections.Dictionary<NodePath, string> AccessoryArt
    {
        get;
        set;
    } = new();

    public event Action? Closed;

    protected CanvasItemMaterial Glow
    {
        get;
    } = new();
    protected ShaderMaterial Shade
    {
        get;
    } = new();
    protected bool MissingAssets
    {
        get
        {
            return GetNode<Label>("MissingAssets").Visible;
        }
    }

    public override void _Ready()
    {
        var background = GetNode<TextureRect>("Background");
        background.Texture = LoadBackground();
        TextureRect? panel = null;
        if (PanelArt.Length > 0)
        {
            panel = GetNode<TextureRect>("PanelArt");
            panel.Texture = Texture(PanelArt);
        }

        foreach (var (path, file) in AccessoryArt)
        {
            GetNode<TextureRect>(path).Texture = Texture(file);
        }

        PrepareButtonArt();
        foreach (var child in GetChildren())
        {
            if (child is TextureButton button)
            {
                StyleButton(button);
            }
        }

        var cancel = GetNodeOrNull<TextureButton>("Cancel");
        if (cancel is not null)
        {
            cancel.Pressed += Back;
        }

        if (background.Texture is null || (panel is not null && panel.Texture is null))
        {
            foreach (var child in GetChildren())
            {
                if (child is CanvasItem visibleItem)
                {
                    visibleItem.Hide();
                }
            }
            GetNode<Label>("MissingAssets").Show();
            CloseOnEscape = true;
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!CloseOnEscape || !input.IsActionPressed("ui_cancel"))
        {
            return;
        }

        GetViewport().SetInputAsHandled();
        Back();
    }

    public virtual void Back()
    {
        EmitClosed();
    }

    public virtual void RestoreActionFocus()
    {
    }

    protected void EmitClosed()
    {
        Closed?.Invoke();
    }

    protected virtual Texture2D? LoadBackground()
    {
        return Texture(BackgroundArt);
    }

    protected void PrepareButtonArt()
    {
        Glow.BlendMode = CanvasItemMaterial.BlendModeEnum.Add;
        Shade.Shader = GD.Load<Shader>("res://game/shaders/class_button_dim.gdshader");
    }

    protected void StyleButton(TextureButton button, string hoverArt = HoverArt, string disabledArt = DisabledArt)
    {
        Overlay(
            button,
            "HoverGlow",
            hoverArt,
            Glow);
        Overlay(
            button,
            "DisabledShade",
            disabledArt,
            Shade);

        void Refresh()
        {
            RefreshButtonArt(button);
        }

        button.MouseEntered += Refresh;
        button.MouseExited += () =>
        {
            button.ReleaseFocus();
            Refresh();
        };
        button.FocusEntered += Refresh;
        button.FocusExited += Refresh;
        Refresh();
    }

    protected virtual void RefreshButtonArt(TextureButton button)
    {
        button.GetNode<TextureRect>("DisabledShade").Visible = button.Disabled;
        button.GetNode<TextureRect>("HoverGlow").Visible = !button.Disabled && (button.IsHovered() || button.HasFocus());
    }

    protected void Overlay(
        TextureButton button,
        string name,
        string file,
        Material material)
    {
        global::Godot.TextureButton overlayButton = button;
        global::Godot.Node overlayTexture = new TextureRect
        {
            Name = name,
            Texture = Texture(file),
            Material = material,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        overlayButton.AddChild(overlayTexture);
    }

    protected Texture2D? Texture(string file)
    {
        return Assets.Instance.Texture(file);
    }
}
