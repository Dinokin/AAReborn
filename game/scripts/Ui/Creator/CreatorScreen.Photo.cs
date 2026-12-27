using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Creator.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Textures;
using AAReborn.Gameplay.Campus;
using AAReborn.Ui.Campus;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const string NoBackdrop = "None";

    private static readonly string[] ImageFilters = ["*.png,*.jpg,*.jpeg,*.webp,*.bmp,*.tga,*.dds ; Images ; image/png,image/jpeg,image/webp,image/bmp,image/x-ms-bmp,image/tga,image/x-tga,image/vnd-ms.dds,image/x-dds,application/octet-stream"];
    private readonly OriginalCampusRooms _photoRooms = new();
    private Button? _automaticPhoto;
    private CreatorCardRenderer.Images? _automaticPreviews;
    private Vector2 _backgroundPan;
    private float _backgroundZoom = 1;
    private int _editorPoseBeforePhoto;
    private Button _exportPhoto = null!;
    private CreatorCoverOverlay? _framedCover;
    private bool _loadingAutomaticPreviews;
    private PhotoBackdrop? _localPhotoBackground;
    private string? _localPhotoName;
    private PhotoBackdrop? _photoBackground;
    private string _photoBackgroundName = "Editor";
    private int _photoBackgroundRequest;
    private Button _photoButton = null!;
    private Control? _photoFrame;
    private int _photoLookIndex;
    private PanelContainer? _photoPanel;
    private bool _photoPortrait;
    private int _photoSession;
    private int _photoTab;
    private float _shotEyes = 9, _shotRightEye = 9, _shotMouth, _shotTongue;
    private CharacterFaceExpression _shotFace = CharacterPreview.NeutralPhotoFace();
    private float _shotFrame;
    private int? _shotPose;
    private CardCover? _shotThumbnail;
    private bool _takingPhoto;
    private CreatorCoverOverlay? _thumbnailCover;
    private bool _thumbnailHasBase;

    private void RequestCreatorBack()
    {
        if (_photoPanel is null)
        {
            Guard(() => Closed?.Invoke());

            return;
        }

        CardSheet sheet = OpenCardSheet("Return to title?", PhotoPromptSize, "Keep editing", true);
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
        ClearModelRuleTools();
        _status.Hide();
        _inspectorPanel.Hide();
        _editorPoseBeforePhoto = _preview.EditorPoseNumber;
        _preview.PhotoMode(true);

        if (_shotPose.HasValue)
            _preview.ApplyEditorPose(_shotPose.Value, true, _shotFrame);

        ApplyShotFace();
        ApplyPreviewBackdrop(true);

        _photoFrame = new Control
        {
            Name = "PhotoFrame",
            MouseFilter = MouseFilterEnum.Ignore
        };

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
        _preview.ApplyEditorPose(_editorPoseBeforePhoto, _preview.PhotoJoints.Count > 0);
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
        Layout();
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
        _photoBackground?.ReleaseTexture();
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

        Vector2I output = _photoPortrait ? CreatorCardRenderer.PortraitOutputSize : CreatorCardRenderer.CoverOutputSize;
        UiLayout.ControlInsets insets = _inspectorPanel.Insets;
        _photoPanel.Visible = !_toggleInspector.ButtonPressed;
        _photoPanel.Size = new Vector2(InspectorWidth, Size.Y - insets.Top - insets.Bottom);
        _photoPanel.Position = _inspectorPanel.Position;

        float scale = Mathf.Min(_previewArea.Size.X / output.X, _previewArea.Size.Y / output.Y);
        _photoFrame.Size = (Vector2)output * scale;
        _photoFrame.Position = _previewArea.GetCenter() - _photoFrame.Size / 2;
        _preview.ResizeEditorViewport(_photoFrame.GetRect());
        _framedCover?.Fit(_photoFrame.Size);
        _photoFrame.QueueRedraw();
        ApplyBackgroundFraming();
    }

    private void ApplyBackgroundFraming()
    {
        if (_photoFrame is { } frame && _preview.Size.X > 0 && _preview.Size.Y > 0)
            _preview.FramePhotoBackdrop(new Rect2((frame.Position - _preview.Position) / _preview.Size, frame.Size / _preview.Size), _backgroundZoom, _backgroundPan);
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
            _framedCover = new CreatorCoverOverlay(_photoFrame!, Document);
            _photoLookIndex = Document.StyleIndex;
            _photoSession++;
            _automaticPreviews = null;
            _loadingAutomaticPreviews = false;
        }

        _photoPanel = new PanelContainer
        {
            Name = "PhotoInspector"
        };

        StyleBoxFlat chrome = Chrome();
        chrome.SetContentMarginAll(InspectorPadding);
        _photoPanel.AddThemeStyleboxOverride("panel", chrome);
        AddChild(_photoPanel);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", PropertiesSeparation);
        _photoPanel.AddChild(stack);
        HBoxContainer navigation = ToolbarRow(stack);
        AddPropertyDivider(stack);

        var tabs = new TabContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            TabsVisible = false,
            UseHiddenTabsForMinSize = false
        };

        tabs.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        stack.AddChild(tabs);
        VBoxContainer shot = PhotoPage(tabs, "Shot");
        VBoxContainer pose = PhotoPage(tabs, "Pose");
        VBoxContainer face = PhotoPage(tabs, "Face");
        var targets = new HBoxContainer();
        shot.AddChild(targets);
        var targetGroup = new ButtonGroup();
        AddTarget("Cover", false);
        AddTarget("Portrait", true);

        _shotThumbnail = new CardCover
        {
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        };

        shot.AddChild(_shotThumbnail);
        _thumbnailCover = new CreatorCoverOverlay(_shotThumbnail, Document);

        var imageActions = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center
        };

        shot.AddChild(imageActions);
        _automaticPhoto = PhotoAction(imageActions, "Use automatic", RestoreAutomatic);
        PhotoAction(imageActions, "Choose image…", ChooseCardImage);
        _exportPhoto = PhotoAction(imageActions, "Export PNG", ExportPhoto);
        _coverSettings = new VBoxContainer();
        shot.AddChild(_coverSettings);
        BuildCoverSettings(_coverSettings);
        RefreshShotThumbnail();
        AddPropertyDivider(shot);

        var background = new OptionButton
        {
            AccessibilityName = "Photo background",
            FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        PhotoRow(shot, "Background").AddChild(background);
        var backdropCount = 0;
        AddBackdrop("Editor");

        for (var index = 0; index <= 5; index++)
            AddBackdrop(index == 5 ? "Rainbow card" : $"Card background {index + 1}");

        int noBackdropIndex = AddBackdrop(NoBackdrop);
        const string roomsLabel = "Campus rooms";
        background.AddSeparator(roomsLabel);
        MatchBackdrop(roomsLabel);

        foreach (int room in _photoRooms.Rooms.Keys.Order())
        {
            int roomIndex = AddBackdrop(CampusRoomNames.Format((CampusRoom)room));
            background.SetItemMetadata(roomIndex, room);
        }

        if (_localPhotoName is not null)
            AddBackdrop(_localPhotoName);

        int AddBackdrop(string name)
        {
            background.AddItem(name);

            return MatchBackdrop(name);
        }

        int MatchBackdrop(string name)
        {
            if (name == _photoBackgroundName)
                background.Select(backdropCount);

            return backdropCount++;
        }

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
        Layout();

        void AddTab(Control page, string icon)
        {
            Node scroll = page.GetParent();
            int index = scroll.GetIndex();
            Button button = ToolbarAction(navigation, scroll.Name, icon, () => tabs.CurrentTab = index);
            button.Flat = false;
            button.CustomMinimumSize = new Vector2(0, CategoryButtonHeight);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.ThemeTypeVariation = index == _photoTab ? ActiveNavigationTheme : InactiveNavigationTheme;
        }

        void AddFramingSlider(string label, int minimum, float initial, Action<float> update)
        {
            bool zoom = minimum > 0;
            HBoxContainer row = PhotoRow(shot, label);

            var slider = new HSlider
            {
                AccessibilityName = label,
                MinValue = minimum,
                MaxValue = zoom ? 1600 : 100,
                ExpEdit = zoom,
                Step = zoom ? 1 : .1,
                Value = initial,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(50, CreatorControlHeight),
                Scrollable = false
            };

            row.AddChild(slider);
            BindPhotoGesture(slider);
            Label display = Text(row, $"{initial:0}%");
            display.CustomMinimumSize = new Vector2(42, 0);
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

            foreach (Node child in navigation.GetChildren())
                ((Button)child).ThemeTypeVariation = child.GetIndex() == _photoTab ? ActiveNavigationTheme : InactiveNavigationTheme;

            LayoutPhoto();
        }

        void AddTarget(string label, bool portrait)
        {
            var button = new Button
            {
                Text = label,
                ToggleMode = true,
                ButtonGroup = targetGroup,
                ButtonPressed = _photoPortrait == portrait,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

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
            var index = (int)selected;
            int request = ++_photoBackgroundRequest;

            try
            {
                if (index == noBackdropIndex)
                {
                    SetPhotoBackdrop(null, NoBackdrop);

                    return;
                }

                Variant room = background.GetItemMetadata(index);
                PhotoBackdrop? texture;

                if (room.VariantType == Variant.Type.Int)
                {
                    texture = await RenderRoomBackdrop(room.AsInt32(), request, background);
                }
                else if (index <= 6)
                {
                    Texture2D? art = index == 0 ? _previewBackdrop.Texture : Assets.Instance.CreatorCardArt($"sp_04_01_{index - 1:00}.bmp");
                    texture = art is null ? null : new PhotoBackdrop(art);
                }
                else
                {
                    texture = _localPhotoBackground;
                }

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
        var scroll = new ScrollContainer
        {
            ScrollDeadzone = EditorScrollDeadzone,
            FollowFocus = Mobile,
            Name = title,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };

        tabs.AddChild(scroll);

        var content = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        content.AddThemeConstantOverride("separation", PropertiesSeparation);
        scroll.AddChild(content);

        return content;
    }

    internal static HBoxContainer PhotoRow(Container page, string label)
    {
        var row = new HBoxContainer();
        page.AddChild(row);
        Label caption = Text(row, label);
        caption.CustomMinimumSize = new Vector2(106, CreatorRowHeight);
        caption.VerticalAlignment = VerticalAlignment.Center;

        return row;
    }

    internal static Button PhotoAction(Container parent, string label, Action action)
    {
        var button = new Button
        {
            Text = label,
            MouseFilter = MouseFilterEnum.Pass,
            CustomMinimumSize = new Vector2(0, CreatorControlHeight)
        };

        parent.AddChild(button);
        button.Pressed += action;

        return button;
    }

    private void RefreshShotThumbnail()
    {
        byte[] png = _photoPortrait ? Document.Portrait : Document.Cover;
        _automaticPhoto!.Disabled = png.Length == 0;
        _exportPhoto.Disabled = png.Length == 0;
        const float mobileCoverScale = 0.6f;
        _shotThumbnail!.CustomMinimumSize = _photoPortrait ? CreatorCardRenderer.PortraitOutputSize : (Vector2)CreatorCardRenderer.CoverOutputSize * (Mobile ? mobileCoverScale : 1);
        _coverSettings.Visible = !_photoPortrait;

        if (png.Length == 0 && _automaticPreviews is { } previews)
            png = _photoPortrait ? previews.Portrait : previews.Cover;

        _thumbnailHasBase = !_photoPortrait && png.Length > 0;
        RefreshCoverOverlay();
        _shotThumbnail.ShowPng(png);

        if (_thumbnailHasBase && _shotThumbnail.Texture is { } texture)
        {
            Vector2 box = _shotThumbnail.CustomMinimumSize;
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
        CreatorDocument document = Document.Clone();
        document.Cover = [];
        document.Portrait = [];

        try
        {
            _loadingAutomaticPreviews = true;
            CreatorCardRenderer.Images previews = await CreatorCardRenderer.RenderMissing(this, document, new CreatorCardRenderer.RenderOptions(_useCase), CheckPreviewSession);

            if (session == _photoSession && IsInstanceValid(this) && IsInsideTree())
            {
                _automaticPreviews = previews;
                RefreshShotThumbnail();
            }
        }
        catch (OperationCanceledException) when (session != _photoSession || !IsInstanceValid(this) || !IsInsideTree())
        {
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
        PhotoFileDialog(_photoPortrait ? "Choose portrait image" : "Choose cover image", FileDialog.FileModeEnum.OpenFile, ImageFilters, ImportCardImage);
    }

    private void ImportCardImage(string path)
    {
        using Image image = ReadPhotoImage(path);

        Vector2I output = _photoPortrait ? CreatorCardRenderer.PortraitOutputSize : CreatorCardRenderer.CoverOutputSize;
        Vector2I dimensions = image.GetSize();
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
        canvas.BlitRect(image, new Rect2I(Vector2I.Zero, fitted), (output - fitted) / 2);
        SetShot(canvas.SavePngToBuffer());
    }

    private void ExportPhoto()
    {
        byte[] png = _photoPortrait ? Document.Portrait : Document.Cover;
        FileDialog dialog = CharacterCardBrowser.CreateFileDialog(this, "Export PNG", ["*.png ; PNG image ; image/png"], FileDialog.FileModeEnum.SaveFile);
        dialog.CurrentFile = _photoPortrait ? "Portrait.png" : "Cover.png";
        CharacterCardBrowser.ShowFileDialog(dialog, SavePhoto);

        void SavePhoto(string path)
        {
            if (!path.StartsWith("content://", StringComparison.Ordinal) && !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                path += ".png";

            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);

            if (file is null || !file.StoreBuffer(png))
                ShowError($"Could not export PNG ({file?.GetError() ?? FileAccess.GetOpenError()}).");
        }
    }

    private async void CapturePhoto()
    {
        if (_takingPhoto || !_preview.PreviewAvailable || _photoFrame is not { } guide)
            return;

        bool portrait = _photoPortrait;
        Rect2 bounds = guide.GetGlobalRect();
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
            foreach (Control control in obscuring)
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
                foreach (Control control in obscuring)
                {
                    if (IsInstanceValid(control) && !control.IsQueuedForDeletion())
                        control.Show();
                }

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
        using Image screen = transparent ? _preview.Capture() : GetViewport().GetTexture().GetImage();
        Rect2 bounds;

        if (transparent)
        {
            Vector2 scale = screen.GetSize() / _preview.Size;
            bounds = new Rect2((guide.Position - _preview.Position) * scale, guide.Size * scale);
        }
        else
        {
            Transform2D transform = GetViewport().GetFinalTransform() * guide.GetGlobalTransformWithCanvas();
            bounds = transform * new Rect2(Vector2.Zero, guide.Size);
        }

        var region = new Rect2I((Vector2I)bounds.Position.Ceil(), (Vector2I)bounds.End.Floor() - (Vector2I)bounds.Position.Ceil());
        region = region.Intersection(new Rect2I(Vector2I.Zero, screen.GetSize()));

        if (!region.HasArea())
            return;

        using Image photo = screen.GetRegion(region);
        Vector2I output = _photoPortrait ? CreatorCardRenderer.PortraitOutputSize : CreatorCardRenderer.CoverOutputSize;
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

    private async Task<PhotoBackdrop?> RenderRoomBackdrop(int roomId, int request, OptionButton background)
    {
        SubViewport viewport = CampusRoomView.CreateBackdropSnapshot(this, roomId);

        try
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

            if (!IsInstanceValid(viewport) || request != _photoBackgroundRequest || !IsInstanceValid(background) || !background.IsInsideTree())
                return null;

            return new PhotoBackdrop(viewport.GetTexture().GetImage());
        }
        finally
        {
            if (IsInstanceValid(viewport))
                viewport.QueueFree();
        }
    }

    private void SetPhotoBackdrop(PhotoBackdrop? texture, string name)
    {
        if (texture is null && name != NoBackdrop)
            throw new InvalidDataException("This background could not be loaded.");

        if (!ReferenceEquals(texture, _photoBackground))
            _photoBackground?.ReleaseTexture();

        _photoBackground = texture;
        _photoBackgroundName = name;
        PhotoChanged();
        ApplyPreviewBackdrop(true);
        ApplyBackgroundFraming();
    }

    private void ApplyPreviewBackdrop(bool photoMode)
    {
        bool usePhotoBackdrop = photoMode && _photoBackgroundName != "Editor";
        _preview.SetBackdrop(usePhotoBackdrop ? _photoBackground?.Texture : _previewBackdrop.Texture, usePhotoBackdrop ? null : _previewBackdrop.Material);
        UpdatePreviewBackdropVisibility(photoMode);
    }

    private void UpdatePreviewBackdropVisibility(bool photoMode)
    {
        _previewBackdrop.Visible = !_preview.PreviewAvailable && (!photoMode || _photoBackgroundName != NoBackdrop);
    }

    private void ChooseImage()
    {
        PhotoFileDialog("Choose background", FileDialog.FileModeEnum.OpenFile, ImageFilters, LoadPhotoBackground);
    }

    private void LoadPhotoBackground(string path)
    {
        Image image = ReadPhotoImage(path);
        _photoBackgroundRequest++;
        _localPhotoBackground = new PhotoBackdrop(image);
        _localPhotoName = Path.GetFileName(path);
        SetPhotoBackdrop(_localPhotoBackground, _localPhotoName);
        BuildPhotoPanel();
    }

    private static Image ReadPhotoImage(string path)
    {
        // TGA has no required signature. For opaque Android document URIs, the other five formats identify themselves.
        string name = path.StartsWith("content://", StringComparison.Ordinal) ? "image.tga" : path;

        return CharacterTextureFormat.DecodeImage(name, FileAccess.GetFileAsBytes(path), true) ?? throw new InvalidDataException("Could not read the selected PNG, JPEG, WebP, BMP, TGA, or DDS image.");
    }

    private void PhotoFileDialog(string title, FileDialog.FileModeEnum mode, string[] filters, Action<string> select)
    {
        FileDialog dialog = CharacterCardBrowser.CreateFileDialog(this, title, filters, mode);
        CharacterCardBrowser.ShowFileDialog(dialog, Selected);

        void Selected(string path)
        {
            try
            {
                select(path);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or JsonException)
            {
                ShowError(error.Message);
            }
        }
    }
}