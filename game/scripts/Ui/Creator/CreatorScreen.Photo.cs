using AAReborn.AssetLoading;
using AAReborn.Characters.Creator.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Campus;
using AAReborn.Ui.Campus;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private Button _photoButton = null!;
    private PanelContainer? _photoPanel;
    private Control? _photoFrame;
    private Button? _automaticPhoto;
    private TextureRect? _shotThumbnail;
    private CreatorCoverOverlay? _framedCover;
    private CreatorCoverOverlay? _thumbnailCover;
    private const string NoBackdrop = "None";
    private bool _thumbnailHasBase;
    private CreatorCardRenderer.Images? _automaticPreviews;
    private bool _loadingAutomaticPreviews;
    private int _photoSession;
    private int _photoLookIndex;
    private Texture2D? _photoBackground;
    private Texture2D? _localPhotoBackground;
    private string? _localPhotoName;
    private bool _takingPhoto;
    private string _photoBackgroundName = "Editor";
    private float _backgroundZoom = 1;
    private Vector2 _backgroundPan;
    private bool _photoPortrait;
    private readonly OriginalCampusRooms _photoRooms = new();
    private int _photoBackgroundRequest;
    private int _photoTab;
    private CharacterFaceExpression _shotFace = CharacterPreview.NeutralPhotoFace();
    private float _shotEyes = 9, _shotRightEye = 9, _shotMouth, _shotTongue;
    private int _editorPoseBeforePhoto;
    private int? _shotPose;
    private float _shotFrame;

    private void RequestCreatorBack()
    {
        if (_photoPanel is null)
        {
            Guard(() => Closed?.Invoke());
            return;
        }
        var sheet = OpenCardSheet("Return to title?", PhotoPromptSize, "Keep editing", photoPrompt: true);
        string message = _history.Dirty ? "Your unsaved character and photo changes will be discarded." : "Your current photo setup will be closed.";
        Confirm(sheet, message, "Return to title", () => Closed?.Invoke());
    }

    private void SetPhotoToolbar(bool active)
    {
        _photoButton.Icon = CreatorIcons.Get(active ? "edit" : "photo");
        _photoButton.AccessibilityName = _photoButton.TooltipText = active ? "Return to character editor" : "Photo mode";
        _photoButton.SetPressedNoSignal(active);
    }

    private void TogglePhotoMode()
    {
        if (_photoPanel is not null)
        {
            ClosePhoto();
            BuildProperties();
            return;
        }

        CloseCreatorPopover(false);
        CloseModuleVariables();
        StopDecalPlacement();
        ClearModelRuleTools();
        _status.Hide();
        _inspectorPanel.Hide();
        _editorPoseBeforePhoto = _preview.EditorPoseNumber;
        _preview.PhotoMode(true);
        if (_shotPose.HasValue)
            _preview.ApplyEditorPose(_shotPose.Value, restorePhotoPose: true, frame: _shotFrame);
        ApplyShotFace();
        ApplyPreviewBackdrop(true);
        _photoFrame = new Control { Name = "PhotoFrame", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_photoFrame);
        _photoFrame.Draw += DrawPhotoFrame;
        BuildPhotoPanel();
        SetPhotoToolbar(true);
        StartPhotoHistory();
        RefreshPreviewPoseControls();
    }

    private void ClosePhoto()
    {
        if (_photoPanel is null)
            return;

        _photoSession++;
        _automaticPreviews = null;
        _loadingAutomaticPreviews = false;
        _photoBackgroundRequest++;
        CommitPhotoImages();
        _shotPose = _preview.EditorPoseNumber;
        _shotFrame = _preview.PhotoAnimationFrame;
        _preview.PhotoMode(false);
        _preview.ApplyEditorPose(_editorPoseBeforePhoto, restorePhotoPose: _preview.PhotoJoints.Count > 0);
        ApplyPreviewBackdrop(false);
        _photoPanel.Hide();
        _photoPanel.QueueFree();
        _photoFrame!.Hide();
        _photoFrame.QueueFree();
        _photoPanel = null;
        _photoFrame = null;
        _framedCover = _thumbnailCover = null;
        SetPhotoToolbar(false);
        ClearPhotoHistory();
        RefreshHistory();
        _inspectorPanel.Show();
        RefreshPreviewPoseControls();
    }

    private void ResetPhotoSession()
    {
        ClosePhoto();
        _preview.PhotoJoints.Clear();
        _shotPose = null;
        _shotFace = CharacterPreview.NeutralPhotoFace();
        _shotEyes = _shotRightEye = 9;
        _shotMouth = _shotTongue = 0;
        _photoBackground = null;
        _localPhotoBackground = null;
        _localPhotoName = null;
        _photoBackgroundName = "Editor";
        _backgroundZoom = 1;
        _backgroundPan = Vector2.Zero;
        _photoTab = 0;
        _photoPortrait = false;
    }

    private void LayoutPhoto()
    {
        if (_photoPanel is null || _photoFrame is null)
            return;

        var output = _photoPortrait ? CreatorCardRenderer.PortraitOutputSize : CreatorCardRenderer.CoverOutputSize;
        float width = Mathf.Max(1, _inspectorPanel.Position.X - FloatingInset * 2);
        float height = Mathf.Max(1, Size.Y - 2 * (ToolbarButtonSize + FloatingInset * 3));
        float scale = Mathf.Min(width / output.X, height / output.Y);
        _photoFrame.Size = (Vector2)output * scale;
        _photoFrame.Position = (new Vector2(Size.X - InspectorWidth - FloatingInset, Size.Y) - _photoFrame.Size) / 2;
        _framedCover?.Fit(_photoFrame.Size);
        _photoFrame.QueueRedraw();
        ApplyBackgroundFraming();
    }

    private void ApplyBackgroundFraming()
    {
        if (_photoFrame is { } frame && _preview.Size.X > 0 && _preview.Size.Y > 0)
            _preview.FramePhotoBackdrop(new((frame.Position - _preview.Position) / _preview.Size, frame.Size / _preview.Size), _backgroundZoom, _backgroundPan);
    }

    private void DrawPhotoFrame()
    {
        if (_photoFrame is not { } guide)
            return;

        var bounds = new Rect2(Vector2.Zero, guide.Size);
        guide.DrawRect(bounds.Grow(2), new Color(0, 0, 0, .65f), false, 2);
        guide.DrawRect(bounds.Grow(1), Colors.White, false, 1);
    }

    private void BuildPhotoPanel()
    {
        if (_photoPanel is { } old)
        {
            RemoveChild(old);
            old.QueueFree();
        }
        if (_framedCover is null || _photoLookIndex != Document.StyleIndex)
        {
            _framedCover?.Remove();
            _framedCover = new(_photoFrame!, Document);
            _photoLookIndex = Document.StyleIndex;
            _photoSession++;
            _automaticPreviews = null;
            _loadingAutomaticPreviews = false;
        }
        _photoPanel = new PanelContainer
        {
            Name = "PhotoInspector",
            AnchorLeft = 1,
            AnchorRight = 1,
            OffsetLeft = -FloatingInset - InspectorWidth,
            OffsetRight = -FloatingInset,
            OffsetTop = FloatingInset,
            OffsetBottom = FloatingInset,
            GrowHorizontal = GrowDirection.Begin
        };
        var chrome = Chrome();
        chrome.SetContentMarginAll(InspectorPadding);
        _photoPanel.AddThemeStyleboxOverride("panel", chrome);
        AddChild(_photoPanel);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", PropertiesSeparation);
        _photoPanel.AddChild(stack);
        var navigation = ToolbarRow(stack);
        AddPropertyDivider(stack);
        var tabs = new TabContainer { TabsVisible = false, UseHiddenTabsForMinSize = false };
        tabs.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        stack.AddChild(tabs);
        var shot = PhotoPage(tabs, "Shot");
        var pose = PhotoPage(tabs, "Pose");
        var face = PhotoPage(tabs, "Face");
        var targets = new HBoxContainer();
        shot.AddChild(targets);
        var targetGroup = new ButtonGroup();
        AddTarget("Cover", false);
        AddTarget("Portrait", true);
        _shotThumbnail = new TextureRect { SizeFlagsHorizontal = SizeFlags.ShrinkCenter, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
        shot.AddChild(_shotThumbnail);
        _thumbnailCover = new(_shotThumbnail, Document);
        var imageActions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        shot.AddChild(imageActions);
        _automaticPhoto = PhotoAction(imageActions, "Use automatic", RestoreAutomatic);
        PhotoAction(imageActions, "Choose image…", ChooseCardImage);
        _coverSettings = new VBoxContainer();
        shot.AddChild(_coverSettings);
        BuildCoverSettings(_coverSettings);
        RefreshShotThumbnail();
        AddPropertyDivider(shot);
        var background = new OptionButton { AccessibilityName = "Photo background", FitToLongestItem = false, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PhotoRow(shot, "Background").AddChild(background);
        background.AddItem("Editor");
        for (int index = 0; index <= 5; index++)
            background.AddItem(index == 5 ? "Rainbow card" : $"Card background {index + 1}");
        int noBackdropIndex = background.ItemCount;
        background.AddItem(NoBackdrop);
        background.AddSeparator("Campus rooms");
        foreach (int room in _photoRooms.Rooms.Keys.Order())
        {
            background.AddItem(CampusRoomNames.Format((CampusRoom)room));
            background.SetItemMetadata(background.ItemCount - 1, room);
        }
        if (_localPhotoName is not null)
            background.AddItem(_localPhotoName);
        for (int i = 0; i < background.ItemCount; i++)
            if (background.GetItemText(i) == _photoBackgroundName)
                background.Select(i);
        background.ItemSelected += SelectBackdrop;
        PhotoAction(shot, "Choose background image…", ChooseImage);
        AddFramingSlider("Background zoom", 100, _backgroundZoom * 100, zoom => _backgroundZoom = zoom);
        AddFramingSlider("Horizontal position", -100, _backgroundPan.X * 100, pan => _backgroundPan.X = pan);
        AddFramingSlider("Vertical position", -100, _backgroundPan.Y * 100, pan => _backgroundPan.Y = pan);
        BuildPhotoPose(pose);
        BuildPhotoFace(face);
        AddTab(shot, "photo");
        AddTab(pose, "Body");
        AddTab(face, "Face");
        tabs.CurrentTab = _photoTab;
        tabs.TabChanged += ChangeTab;
        PhotoAction(stack, "Use photo", CapturePhoto);
        LayoutPhoto();

        void AddTab(Control page, string icon)
        {
            var scroll = page.GetParent();
            int index = scroll.GetIndex();
            var button = ToolbarAction(navigation, scroll.Name, icon, () => tabs.CurrentTab = index);
            button.Flat = false;
            button.CustomMinimumSize = new(0, CategoryButtonHeight);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.ThemeTypeVariation = index == _photoTab ? ActiveNavigationTheme : InactiveNavigationTheme;
        }

        void AddFramingSlider(string label, int minimum, float initial, Action<float> update)
        {
            bool zoom = minimum > 0;
            var row = PhotoRow(shot, label);
            var slider = new HSlider { AccessibilityName = label, MinValue = minimum, MaxValue = zoom ? 1600 : 100, ExpEdit = zoom, Step = zoom ? 1 : .1, Value = initial, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new(50, CreatorControlHeight), Scrollable = false };
            row.AddChild(slider);
            BindPhotoGesture(slider);
            var display = Text(row, $"{initial:0}%");
            display.CustomMinimumSize = new(42, 0);
            slider.ValueChanged += Adjust;

            void Adjust(double percent)
            {
                update((float)percent / 100);
                PhotoChanged();
                display.Text = $"{percent:0}%";
                ApplyBackgroundFraming();
            }
        }

        void ChangeTab(long tab)
        {
            _photoTab = (int)tab;
            if (_photoTab == 0)
                RefreshShotThumbnail();
            foreach (var child in navigation.GetChildren())
                ((Button)child).ThemeTypeVariation = child.GetIndex() == _photoTab ? ActiveNavigationTheme : InactiveNavigationTheme;
            LayoutPhoto();
        }

        void AddTarget(string label, bool portrait)
        {
            var button = new Button { Text = label, ToggleMode = true, ButtonGroup = targetGroup, ButtonPressed = _photoPortrait == portrait, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            targets.AddChild(button);
            button.Pressed += () =>
            {
                _photoPortrait = portrait;
                PhotoChanged();
                LayoutPhoto();
                RefreshShotThumbnail();
            };
        }

        async void SelectBackdrop(long selected)
        {
            int index = (int)selected;
            int request = ++_photoBackgroundRequest;
            try
            {
                if (index == noBackdropIndex)
                {
                    SetPhotoBackdrop(null, NoBackdrop);
                    return;
                }
                var room = background.GetItemMetadata(index);
                Texture2D? texture = room.VariantType == Variant.Type.Int ? await RenderRoomBackdrop(room.AsInt32())
                    : index == 0 ? _previewBackdrop.Texture : index <= 6 ? Assets.Instance.CreatorCardArt($"sp_04_01_{index - 1:00}.bmp") : _localPhotoBackground;
                if (request != _photoBackgroundRequest || !IsInstanceValid(background) || !background.IsInsideTree())
                    return;
                SetPhotoBackdrop(texture, background.GetItemText(index));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
            {
                if (request == _photoBackgroundRequest)
                    ShowError(error.Message);
            }
        }
    }

    private static VBoxContainer PhotoPage(TabContainer tabs, string title)
    {
        var scroll = new ScrollContainer { Name = title, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        tabs.AddChild(scroll);
        var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", PropertiesSeparation);
        scroll.AddChild(content);
        content.MinimumSizeChanged += FitPage;
        tabs.Resized += FitPage;
        FitPage();
        return content;

        void FitPage()
        {
            if (IsInstanceValid(scroll) && scroll.IsInsideTree())
                scroll.CustomMinimumSize = new(0, Mathf.Min(content.GetCombinedMinimumSize().Y, Mathf.Max(60, tabs.GetViewportRect().Size.Y - 145)));
        }
    }

    internal static HBoxContainer PhotoRow(Container page, string label)
    {
        var row = new HBoxContainer();
        page.AddChild(row);
        var caption = Text(row, label);
        caption.CustomMinimumSize = new(106, CreatorRowHeight);
        caption.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    internal static Button PhotoAction(Container parent, string label, Action action)
    {
        var button = new Button { Text = label, CustomMinimumSize = new(0, CreatorControlHeight) };
        parent.AddChild(button);
        button.Pressed += action;
        return button;
    }

    private void RefreshShotThumbnail()
    {
        byte[] png = _photoPortrait ? Document.Portrait : Document.Cover;
        _automaticPhoto!.Disabled = png.Length == 0;
        _shotThumbnail!.CustomMinimumSize = _photoPortrait ? CreatorCardRenderer.PortraitOutputSize : CreatorCardRenderer.CoverOutputSize;
        _coverSettings.Visible = !_photoPortrait;
        if (png.Length == 0 && _automaticPreviews is { } previews)
            png = _photoPortrait ? previews.Portrait : previews.Cover;
        _thumbnailHasBase = !_photoPortrait && png.Length > 0;
        RefreshCoverOverlay();
        using var image = new Image();
        _shotThumbnail.Texture = png.Length > 0 && image.LoadPngFromBuffer(png) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
        if (_thumbnailHasBase && _shotThumbnail.Texture is { } texture)
        {
            Vector2 box = CreatorCardRenderer.CoverOutputSize;
            Vector2 size = texture.GetSize();
            size *= Mathf.Min(box.X / size.X, box.Y / size.Y);
            _thumbnailCover!.Fit(size, (box - size) / 2);
        }
        if (png.Length == 0 && _automaticPreviews is null && !_loadingAutomaticPreviews && _photoTab == 0)
            LoadAutomaticPreviews();
    }

    private async void LoadAutomaticPreviews()
    {
        int session = _photoSession;
        var document = Document.Clone();
        document.Cover = [];
        document.Portrait = [];
        try
        {
            _loadingAutomaticPreviews = true;
            var previews = await CreatorCardRenderer.RenderMissing(this, document, new(_useCase), CheckPreviewSession);
            if (session == _photoSession && IsInstanceValid(this) && IsInsideTree())
            {
                _automaticPreviews = previews;
                RefreshShotThumbnail();
            }
        }
        catch (OperationCanceledException) when (session != _photoSession || !IsInstanceValid(this) || !IsInsideTree())
        {
            return;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException)
        {
            if (session == _photoSession && IsInstanceValid(this) && IsInsideTree())
                SetStatus(error.Message);
        }
        finally
        {
            if (session == _photoSession)
                _loadingAutomaticPreviews = false;
        }

        void CheckPreviewSession(float progress, string stage)
        {
            if (session != _photoSession || !IsInstanceValid(this) || !IsInsideTree())
                throw new OperationCanceledException();
        }
    }

    private void ChooseCardImage()
    {
        PhotoFileDialog(_photoPortrait ? "Choose portrait image" : "Choose cover image", FileDialog.FileModeEnum.OpenFile, ["*.png,*.jpg,*.jpeg,*.webp ; Images ; image/png,image/jpeg,image/webp"], ImportCardImage);
    }

    private void ImportCardImage(string path)
    {
        using var image = ReadPhotoImage(path);

        var output = _photoPortrait ? CreatorCardRenderer.PortraitOutputSize : CreatorCardRenderer.CoverOutputSize;
        var dimensions = image.GetSize();
        float scale = Math.Min((float)output.X / dimensions.X, (float)output.Y / dimensions.Y);
        var fitted = new Vector2I(Math.Max(1, Mathf.RoundToInt(dimensions.X * scale)), Math.Max(1, Mathf.RoundToInt(dimensions.Y * scale)));
        image.Resize(fitted.X, fitted.Y, Image.Interpolation.Lanczos);
        if (fitted == output)
        {
            SetShot(image.SavePngToBuffer());
            return;
        }

        image.Convert(Image.Format.Rgba8);
        using var canvas = Image.CreateEmpty(output.X, output.Y, false, Image.Format.Rgba8);
        canvas.Fill(Colors.Transparent);
        canvas.BlitRect(image, new(Vector2I.Zero, fitted), (output - fitted) / 2);
        SetShot(canvas.SavePngToBuffer());
    }

    private async void CapturePhoto()
    {
        if (_takingPhoto || !_preview.PreviewAvailable || _photoFrame is not { } guide)
            return;

        bool portrait = _photoPortrait;
        var bounds = guide.GetGlobalRect();
        List<Control>? obscuring = null;
        for (int i = _preview.GetIndex() + 1; i < GetChildCount(); i++)
        {
            if (GetChild(i) is Control control && control != guide && control.Visible && control.GetGlobalRect().Intersects(bounds))
                (obscuring ??= []).Add(control);
        }
        bool pivotVisible = _preview.PhotoPivotVisible;
        if (_photoBackgroundName != NoBackdrop && _preview.PhotoBone is null && obscuring is null && !pivotVisible && _framedCover?.Visible != true)
        {
            CaptureFramedPixels(guide);
            return;
        }
        _takingPhoto = true;
        if (pivotVisible)
            _preview.ShowPhotoPivot(false);
        _preview.SelectPhotoBone(null);
        guide.Hide();
        if (obscuring is not null)
            foreach (var control in obscuring)
                control.Hide();
        try
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (_photoFrame == guide && _photoPortrait == portrait && IsInsideTree())
                CaptureFramedPixels(guide);
        }
        finally
        {
            _takingPhoto = false;
            if (obscuring is not null)
                foreach (var control in obscuring)
                    if (IsInstanceValid(control) && !control.IsQueuedForDeletion())
                        control.Show();
            if (_photoFrame == guide && IsInstanceValid(guide))
            {
                guide.Show();
                if (pivotVisible && Input.GetMouseButtonMask() != 0)
                    _preview.ShowPhotoPivot(true);
                if (_photoTab == 1)
                    _preview.SelectPhotoBone(_shotJoint, _shotJointTool);
            }
        }
    }

    private void CaptureFramedPixels(Control guide)
    {
        bool transparent = _photoBackgroundName == NoBackdrop;
        using var screen = transparent ? _preview.Capture() : GetViewport().GetTexture().GetImage();
        Rect2 bounds;
        if (transparent)
        {
            Vector2 scale = (Vector2)screen.GetSize() / _preview.Size;
            bounds = new((guide.Position - _preview.Position) * scale, guide.Size * scale);
        }
        else
        {
            var transform = GetViewport().GetFinalTransform() * guide.GetGlobalTransformWithCanvas();
            bounds = transform * new Rect2(Vector2.Zero, guide.Size);
        }
        var region = new Rect2I((Vector2I)bounds.Position.Ceil(), (Vector2I)bounds.End.Floor() - (Vector2I)bounds.Position.Ceil());
        region = region.Intersection(new(Vector2I.Zero, screen.GetSize()));
        if (!region.HasArea())
            return;

        using var photo = screen.GetRegion(region);
        var output = _photoPortrait ? CreatorCardRenderer.PortraitOutputSize : CreatorCardRenderer.CoverOutputSize;
        photo.Resize(output.X, output.Y, Image.Interpolation.Lanczos);
        if (transparent)
            CreatorPhotoImage.RestoreStraightAlpha(photo);
        SetShot(photo.SavePngToBuffer());
    }

    private void RestoreAutomatic()
    {
        SetShot([]);
    }

    private void SetShot(byte[] png)
    {
        if (_photoPortrait)
            Document.Portrait = png;
        else
            Document.Cover = png;
        RefreshShotThumbnail();
        RefreshHistory();
        PhotoChanged();
    }

    private async Task<Texture2D?> RenderRoomBackdrop(int roomId)
    {
        var viewport = new SubViewport { Size = OriginalCampusRooms.FrameSize, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, OwnWorld3D = true };
        AddChild(viewport);
        try
        {
            var room = new CampusRoomView { Size = OriginalCampusRooms.FrameSize };
            viewport.AddChild(room);
            var layers = room.CreateEncounterBackdrop(roomId, false, includeStaticGeometry: true);
            room.AddChild(layers);
            layers.Size = OriginalCampusRooms.FrameSize;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!IsInstanceValid(viewport))
                return null;
            using var image = viewport.GetTexture().GetImage();
            return ImageTexture.CreateFromImage(image);
        }
        finally
        {
            if (IsInstanceValid(viewport))
                viewport.QueueFree();
        }
    }

    private void SetPhotoBackdrop(Texture2D? texture, string name)
    {
        if (texture is null && name != NoBackdrop)
            throw new InvalidDataException("This background could not be loaded.");
        _photoBackground = texture;
        _photoBackgroundName = name;
        PhotoChanged();
        ApplyPreviewBackdrop(true);
        ApplyBackgroundFraming();
    }

    private void ApplyPreviewBackdrop(bool photoMode)
    {
        bool usePhotoBackdrop = photoMode && _photoBackgroundName != "Editor";
        _previewBackdrop.Visible = !usePhotoBackdrop || _photoBackgroundName != NoBackdrop;
        _preview.SetBackdrop(usePhotoBackdrop ? _photoBackground : _previewBackdrop.Texture, usePhotoBackdrop);
    }

    private void ChooseImage()
    {
        PhotoFileDialog("Choose background", FileDialog.FileModeEnum.OpenFile, ["*.png,*.jpg,*.jpeg,*.webp ; Images ; image/png,image/jpeg,image/webp"], LoadPhotoBackground);
    }

    private void LoadPhotoBackground(string path)
    {
        using var image = ReadPhotoImage(path);
        _photoBackgroundRequest++;
        _localPhotoBackground = ImageTexture.CreateFromImage(image);
        _localPhotoName = System.IO.Path.GetFileName(path);
        SetPhotoBackdrop(_localPhotoBackground, _localPhotoName);
        BuildPhotoPanel();
    }

    private static Image ReadPhotoImage(string path)
    {
        if (!path.StartsWith("content://", StringComparison.Ordinal))
        {
            var fileImage = Image.LoadFromFile(path);
            if (fileImage is not null && !fileImage.IsEmpty())
                return fileImage;

            fileImage?.Dispose();
            throw new InvalidDataException("Could not read the selected image.");
        }

        // Android document providers can return an opaque URI without a file extension.
        var bytes = Godot.FileAccess.GetFileAsBytes(path);
        var image = new Image();
        var decoded = bytes.AsSpan() switch
        {
            [0x89, 0x50, 0x4e, 0x47, ..] => image.LoadPngFromBuffer(bytes),
            [0xff, 0xd8, ..] => image.LoadJpgFromBuffer(bytes),
            [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => image.LoadWebpFromBuffer(bytes),
            _ => Error.FileUnrecognized
        };
        if (decoded == Error.Ok)
            return image;

        image.Dispose();
        throw new InvalidDataException("Choose a PNG, JPEG, or WebP image.");
    }

    private void PhotoFileDialog(string title, FileDialog.FileModeEnum mode, string[] filters, Action<string> select)
    {
        var dialog = new FileDialog { Title = title, Access = FileDialog.AccessEnum.Filesystem, FileMode = mode, Filters = filters, UseNativeDialog = true, Exclusive = true };
        AddChild(dialog);
        dialog.Canceled += dialog.QueueFree;
        dialog.FileSelected += Selected;
        dialog.PopupCenteredRatio(.7f);

        void Selected(string path)
        {
            dialog.QueueFree();
            try
            {
                select(path);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
            {
                ShowError(error.Message);
            }
        }
    }
}
