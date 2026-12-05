using Godot;
using AAReborn.Characters.Rendering.HighDetail;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int AccessoryThumbnailCacheLimit = 128;
    private const float AccessoryThumbnailMargin = 1.12f;
    private static readonly Basis AccessoryThumbnailView = Basis.LookingAt(new Vector3(-0.42f, -0.23f, -1), Vector3.Up);
    private readonly record struct AccessoryThumbnailTile(Button Button, string Source);
    private readonly record struct AccessoryIcon(bool HasMesh, ImageTexture? Texture = null, int ColorCount = 0);
    private readonly HashSet<AccessoryThumbnailTile> _accessoryTiles = [];
    private readonly Queue<AccessoryThumbnailTile> _visibleAccessoryTiles = [];
    private readonly HashSet<ScrollContainer> _accessoryScrolls = [];
    private readonly Dictionary<string, AccessoryIcon> _accessoryIcons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _accessoryIconOrder = [];
    private bool _accessoryLayoutChanged;
    private SubViewport? _accessoryViewport;
    private Camera3D? _accessoryCamera;
    private Node3D? _accessoryThumbnailModel;
    private AccessoryThumbnailTile _renderingAccessory;
    private Vector3 _accessoryThumbnailFocus;
    private bool _accessoryRearView;

    private void RequestAccessoryThumbnail(Button tile, string source)
    {
        if (_accessoryIcons.TryGetValue(source, out var icon))
        {
            ApplyAccessoryIcon(tile, icon);
            return;
        }

        _accessoryTiles.Add(new(tile, source));
        tile.VisibilityChanged += AccessoryLayoutChanged;
        tile.Resized += AccessoryLayoutChanged;
        tile.TreeExiting += AccessoryLayoutChanged;
        for (Node? parent = tile.GetParent(); parent is Control; parent = parent.GetParent())
        {
            if (parent is not ScrollContainer scroll || !_accessoryScrolls.Add(scroll))
                continue;

            scroll.GetHScrollBar().ValueChanged += AccessoryScrollChanged;
            scroll.GetVScrollBar().ValueChanged += AccessoryScrollChanged;
            scroll.Resized += AccessoryLayoutChanged;
            scroll.TreeExiting += Unregister;

            void Unregister()
            {
                _accessoryScrolls.Remove(scroll);
                AccessoryLayoutChanged();
            }
        }
        AccessoryLayoutChanged();
    }

    private void AccessoryLayoutChanged()
    {
        _accessoryLayoutChanged = true;
    }

    private void AccessoryScrollChanged(double offset)
    {
        AccessoryLayoutChanged();
    }

    private void ProcessAccessoryThumbnails()
    {
        if (_accessoryThumbnailModel is not null)
            return;

        if (_accessoryLayoutChanged)
        {
            _accessoryLayoutChanged = false;
            _visibleAccessoryTiles.Clear();
            _accessoryTiles.RemoveWhere(AccessoryTileGone);
            foreach (var tile in _accessoryTiles)
            {
                if (!tile.Button.IsVisibleInTree())
                    continue;

                var visible = tile.Button.GetGlobalRect();
                for (var parent = tile.Button.GetParentControl(); parent is not null && visible.HasArea(); parent = parent.GetParentControl())
                    if (parent.ClipContents)
                        visible = visible.Intersection(parent.GetGlobalRect());
                if (visible.HasArea())
                    _visibleAccessoryTiles.Enqueue(tile);
            }
        }

        while (_visibleAccessoryTiles.TryDequeue(out var tile))
        {
            if (AccessoryTileGone(tile))
                continue;
            if (_accessoryIcons.TryGetValue(tile.Source, out var icon))
            {
                ResolveAccessoryTile(tile, icon);
                continue;
            }

            _renderingAccessory = tile;
            if (_preview.GetAccessoryThumbnailScene(tile.Source) is { } scene)
            {
                if (DisplayServer.GetName() == "headless")
                {
                    FinishAccessoryThumbnail(new(true, ColorCount: CountAccessoryColors(scene)));
                    return;
                }

                _accessoryThumbnailModel = scene.Instantiate<Node3D>();
                if (_accessoryViewport is null)
                    CreateAccessoryViewport();
                _accessoryViewport!.AddChild(_accessoryThumbnailModel);
                Aabb? bounds = null;
                MeasureAccessory(_accessoryThumbnailModel, ref bounds);
                if (bounds is { } measured && Mathf.Max(measured.Size.X, measured.Size.Y) > 0)
                {
                    float extent = Mathf.Max(measured.Size.X, measured.Size.Y) * AccessoryThumbnailMargin;
                    float clearance = Mathf.Max(1, extent);
                    _accessoryCamera!.Size = extent;
                    _accessoryCamera.Far = measured.Size.Z + clearance * 2;
                    var position = measured.GetCenter();
                    _accessoryThumbnailFocus = AccessoryThumbnailView * position;
                    position.Z = measured.End.Z + clearance;
                    _accessoryCamera.Transform = new(AccessoryThumbnailView, AccessoryThumbnailView * position);
                    _accessoryRearView = false;
                    _accessoryViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                    RenderingServer.FramePostDraw += ReadAccessoryThumbnail;
                    return;
                }

                FinishAccessoryThumbnail(new(bounds.HasValue));
                return;
            }

            FinishAccessoryThumbnail(new(false));
            return;
        }
    }

    private void CreateAccessoryViewport()
    {
        _accessoryViewport = new SubViewport
        {
            Size = ThumbnailRenderSize,
            OwnWorld3D = true,
            TransparentBg = true,
            Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        AddChild(_accessoryViewport);
        var environment = new Godot.Environment();
        CharacterPreview.ConfigureAccessoryLighting(environment);
        _accessoryCamera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Environment = environment
        };
        _accessoryViewport.AddChild(_accessoryCamera);
        _accessoryViewport.AddChild(new DirectionalLight3D { Basis = Basis.LookingAt(new Vector3(0.4f, -0.7f, -1), Vector3.Up) });
    }

    private static void MeasureAccessory(Node node, ref Aabb? bounds)
    {
        if (node is Node3D { Visible: false })
            return;
        if (node is MeshInstance3D { Mesh: not null } mesh)
        {
            var cameraSpace = new Transform3D(AccessoryThumbnailView.Transposed(), Vector3.Zero) * mesh.GlobalTransform;
            var projected = cameraSpace * mesh.GetAabb();
            bounds = bounds?.Merge(projected) ?? projected;
        }
        for (int index = 0, count = node.GetChildCount(); index < count; index++)
            MeasureAccessory(node.GetChild(index), ref bounds);
    }

    private void ReadAccessoryThumbnail()
    {
        RenderingServer.FramePostDraw -= ReadAccessoryThumbnail;
        using var image = _accessoryViewport!.GetTexture().GetImage();
        if (image is not null && !image.IsEmpty())
        {
            if (image.GetUsedRect().HasArea())
            {
                FinishAccessoryThumbnail(new(true, ImageTexture.CreateFromImage(image)));
                return;
            }
            if (!_accessoryRearView)
            {
                // A single-sided replacement frame can face away from the catalog camera.
                _accessoryRearView = true;
                _accessoryCamera!.LookAtFromPosition(_accessoryThumbnailFocus * 2 - _accessoryCamera.Position, _accessoryThumbnailFocus, AccessoryThumbnailView.Y);
                _accessoryViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                RenderingServer.FramePostDraw += ReadAccessoryThumbnail;
                return;
            }
        }
        FinishAccessoryThumbnail(new(true));
    }

    private void FinishAccessoryThumbnail(AccessoryIcon icon)
    {
        if (_accessoryThumbnailModel is not null)
            icon = icon with { ColorCount = CountAccessoryColors(_accessoryThumbnailModel) };
        _accessoryThumbnailModel?.Free();
        _accessoryThumbnailModel = null;
        if (_accessoryIcons.Count == AccessoryThumbnailCacheLimit)
            _accessoryIcons.Remove(_accessoryIconOrder.Dequeue());
        _accessoryIcons.Add(_renderingAccessory.Source, icon);
        _accessoryIconOrder.Enqueue(_renderingAccessory.Source);
        ResolveAccessoryTile(_renderingAccessory, icon);
        _renderingAccessory = default;
    }

    private static int CountAccessoryColors(GodotObject model)
    {
        return model.HasMeta(AccessoryAssets.DyeSlots) ? model.GetMeta(AccessoryAssets.DyeSlots).AsGodotDictionary().Count : 0;
    }

    private void ResolveAccessoryTile(AccessoryThumbnailTile tile, AccessoryIcon icon)
    {
        _accessoryTiles.Remove(tile);
        if (!AccessoryTileGone(tile))
            ApplyAccessoryIcon(tile.Button, icon);
    }

    private static bool AccessoryTileGone(AccessoryThumbnailTile tile)
    {
        return !IsInstanceValid(tile.Button) || !tile.Button.IsInsideTree() || tile.Button.IsQueuedForDeletion();
    }

    private static void ApplyAccessoryIcon(Button tile, AccessoryIcon icon)
    {
        if (icon.HasMesh)
        {
            string colors = icon.ColorCount switch
            {
                0 => "Fixed colors",
                1 => "1 dye slot",
                _ => $"{icon.ColorCount} dye slots"
            };
            tile.TooltipText = $"{colors}\n{tile.TooltipText}";
            if (tile.IsInGroup("AccessoryBrowserTile"))
                tile.GetChild<Label>(0).Text = $"{tile.AccessibilityName}\n{colors}";
        }
        if (!icon.HasMesh)
        {
            tile.TooltipText = $"No previewable mesh · {tile.TooltipText}";
            if (tile.IsInGroup("AccessoryBrowserTile"))
            {
                tile.SetMeta("accessory_unavailable", true);
                tile.Hide();
            }
        }
        else if (icon.Texture is not null)
        {
            tile.Icon = icon.Texture;
        }
        else
        {
            tile.TooltipText = $"Preview unavailable · {tile.TooltipText}";
        }
    }

    private void ClearAccessoryThumbnails()
    {
        if (_accessoryThumbnailModel is not null)
            RenderingServer.FramePostDraw -= ReadAccessoryThumbnail;
        _accessoryViewport?.QueueFree();
        _accessoryViewport = null;
        _accessoryCamera = null;
        _accessoryThumbnailModel = null;
        _renderingAccessory = default;
        _accessoryIcons.Clear();
        _accessoryIconOrder.Clear();
        _accessoryTiles.Clear();
        _visibleAccessoryTiles.Clear();
    }
}
