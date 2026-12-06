using Godot;
using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Storage.Cards;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int AccessoryThumbnailCacheLimit = 128;
    private const float AccessoryThumbnailMargin = 1.12f;
    private static readonly Basis AccessoryThumbnailView = Basis.LookingAt(new Vector3(-0.42f, -0.23f, -1), Vector3.Up);
    private readonly record struct AccessoryThumbnailTile(Button Button, string Source);
    private readonly record struct AccessoryIcon(bool HasMesh, ImageTexture? Texture = null, int ColorCount = 0);
    private sealed record AccessoryManifest(int DyeSlots, AccessoryAssets.TextureDependency[] Textures);
    private readonly CreatorThumbnailStore _accessoryStore = new("accessories-v1");
    private readonly List<AccessoryAssets.TextureDependency> _accessoryTextures = [];
    private string? _accessoryCachePath;
    private sealed record AccessoryDiskRead(string Path, CreatorThumbnailFile<AccessoryManifest>? File);
    private Task _accessoryWriteQueued = Task.CompletedTask;
    private readonly HashSet<AccessoryThumbnailTile> _accessoryTiles = [];
    private readonly Queue<AccessoryThumbnailTile> _visibleAccessoryTiles = [];
    private readonly HashSet<ScrollContainer> _accessoryScrolls = [];
    private readonly Dictionary<string, AccessoryIcon> _accessoryIcons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _accessoryIconOrder = [];
    private CardModelOverrides? _iconOverrides;
    private CardModelOverrides? _renderOverrides;
    private bool _accessoryLayoutChanged;
    private SubViewport? _accessoryViewport;
    private Camera3D? _accessoryCamera;
    private Node3D? _accessoryThumbnailModel;
    private AccessoryThumbnailTile _renderingAccessory;
    private Vector3 _accessoryThumbnailFocus;
    private bool _accessoryRearView;

    private void RequestAccessoryThumbnail(Button tile, string source)
    {
        if (AccessoryFromMemory(source) is { } icon)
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
        if (_renderingAccessory.Button is not null || !_accessoryWriteQueued.IsCompleted)
            return;

        if (_accessoryLayoutChanged)
        {
            _accessoryLayoutChanged = false;
            _visibleAccessoryTiles.Clear();
            _accessoryTiles.RemoveWhere(AccessoryTileGone);
            foreach (var tile in _accessoryTiles)
            {
                if (AccessoryTileVisible(tile.Button))
                    _visibleAccessoryTiles.Enqueue(tile);
            }
        }

        while (_visibleAccessoryTiles.TryDequeue(out var tile))
        {
            if (AccessoryTileGone(tile))
                continue;
            if (AccessoryFromMemory(tile.Source) is { } icon)
            {
                ResolveAccessoryTile(tile, icon);
                continue;
            }

            BeginAccessoryThumbnail(tile);
            return;
        }
    }

    private async void BeginAccessoryThumbnail(AccessoryThumbnailTile tile)
    {
        _renderingAccessory = tile;
        var overrides = _preview.AccessoryOverrides;
        _renderOverrides = overrides;
        if (AccessoryAssets.ReadSource(tile.Source, overrides) is not { } bytes)
        {
            FinishAccessoryThumbnail(new(false));
            return;
        }

        string directory = _accessoryStore.CacheDirectory();
        var lookup = await Task.Run(ReadDisk);
        if (_renderingAccessory != tile || !IsInstanceValid(this))
            return;
        if (AccessoryTileGone(tile) || !AccessoryTileVisible(tile.Button) || overrides != _preview.AccessoryOverrides)
        {
            _renderingAccessory = default;
            _accessoryLayoutChanged = true;
            return;
        }
        _accessoryCachePath = lookup.Path;
        if (lookup.File is { } cached && MatchesTextures(cached.Manifest))
        {
            using var image = new Image();
            if (image.LoadPngFromBuffer(cached.Png) == Error.Ok && image.GetSize() == ThumbnailRenderSize)
            {
                FinishAccessoryThumbnail(new(true, ImageTexture.CreateFromImage(image), cached.Manifest.DyeSlots));
                return;
            }
        }
        using var scene = AccessoryAssets.Load(tile.Source, overrides, bytes, _accessoryTextures);
        if (scene is not null)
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

        AccessoryDiskRead ReadDisk()
        {
            string identity = tile.Source + "/" + CreatorAssetDependency.Hash(bytes);
            string path = Path.Combine(directory, CreatorAssetDependency.Hash(Encoding.UTF8.GetBytes(identity)));
            return new(path, CreatorThumbnailStore.Read<AccessoryManifest>(path));
        }

        bool MatchesTextures(AccessoryManifest manifest)
        {
            if (manifest.DyeSlots < 0 || manifest.Textures is null)
                return false;
            foreach (var dependency in manifest.Textures)
                if (dependency is null || dependency.Texture is null || AccessoryAssets.TextureDependency.From(dependency.Texture, overrides?.FindTexture(dependency.Texture)) != dependency)
                    return false;

            return true;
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
        if (_renderOverrides != _preview.AccessoryOverrides)
        {
            _accessoryThumbnailModel?.Free();
            _accessoryThumbnailModel = null;
            _renderingAccessory = default;
            _accessoryTextures.Clear();
            _accessoryLayoutChanged = true;
            return;
        }
        using var image = _accessoryViewport!.GetTexture().GetImage();
        if (image is not null && !image.IsEmpty())
        {
            if (image.GetUsedRect().HasArea())
            {
                var manifest = new AccessoryManifest(CountAccessoryColors(_accessoryThumbnailModel!), [.. _accessoryTextures]);
                string path = _accessoryCachePath!;
                FinishAccessoryThumbnail(new(true, ImageTexture.CreateFromImage(image), manifest.DyeSlots));
                _thumbnailWorker ??= CreatorThumbnailWorker.ForInstallation(Assets.Instance);
                _accessoryWriteQueued = _thumbnailWorker.QueueAccessoryWrite(path, image, manifest);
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
        if (_accessoryThumbnailModel is not null && icon.Texture is null)
            icon = icon with { ColorCount = CountAccessoryColors(_accessoryThumbnailModel) };
        _accessoryTextures.Clear();
        _accessoryCachePath = null;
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

    private AccessoryIcon? AccessoryFromMemory(string source)
    {
        if (_iconOverrides != _preview.AccessoryOverrides)
        {
            _iconOverrides = _preview.AccessoryOverrides;
            _accessoryIcons.Clear();
            _accessoryIconOrder.Clear();
        }

        return _accessoryIcons.TryGetValue(source, out var icon) ? icon : null;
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

    private static bool AccessoryTileVisible(Button button)
    {
        if (!button.IsVisibleInTree())
            return false;

        var visible = button.GetGlobalRect();
        for (var parent = button.GetParentControl(); parent is not null && visible.HasArea(); parent = parent.GetParentControl())
            if (parent.ClipContents)
                visible = visible.Intersection(parent.GetGlobalRect());

        return visible.HasArea();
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
        _accessoryTextures.Clear();
        _accessoryCachePath = null;
        _accessoryCamera = null;
        _accessoryThumbnailModel = null;
        _renderingAccessory = default;
        _accessoryIcons.Clear();
        _accessoryIconOrder.Clear();
        _iconOverrides = null;
        _renderOverrides = null;
        _accessoryTiles.Clear();
        _visibleAccessoryTiles.Clear();
    }
}
