using AAReborn.Characters.Creator;
using AAReborn.Rendering;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;
using OutfitView = AAReborn.Rendering.Characters.HighDetail.CharacterPreview.OutfitView;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private readonly List<PhotoState> _photoSteps = [];
    private bool _photoChanged, _photoJointsChanged, _restoringPhoto;
    private bool _photoControlDragging;
    private byte[] _photoEntryCover = [];
    private byte[] _photoEntryPortrait = [];
    private CoverStyle _photoEntryStyle;
    private int _photoStep;

    private void StartPhotoHistory()
    {
        RememberPhotoImages();
        _photoSteps.Add(ReadPhotoState(new Dictionary<string, Transform3D>(_preview.PhotoJoints)));
        _preview.PhotoCameraMoved += PhotoChanged;
        _preview.PhotoRotationChanged += PhotoJointsChanged;
        RefreshHistory();
    }

    private void RememberPhotoImages()
    {
        _photoEntryStyle = Document.CoverStyle;
        _photoEntryCover = Document.Cover;
        _photoEntryPortrait = Document.Portrait;
    }

    private void CommitPhotoImages()
    {
        if (_photoPanel is null)
            return;

        _history.RecordPhotoImages(_photoEntryCover, _photoEntryPortrait, _photoEntryStyle);
        RememberPhotoImages();
    }

    private void ClearPhotoHistory()
    {
        _preview.PhotoCameraMoved -= PhotoChanged;
        _preview.PhotoRotationChanged -= PhotoJointsChanged;
        _photoSteps.Clear();
        _photoStep = 0;
        _photoChanged = _photoJointsChanged = _photoControlDragging = false;
        _photoEntryCover = [];
        _photoEntryPortrait = [];
    }

    private void PhotoJointsChanged()
    {
        _photoJointsChanged = true;
        PhotoChanged();
    }

    private void PhotoChanged()
    {
        if (!_restoringPhoto && _photoPanel is not null && _photoSteps.Count > 0)
            _photoChanged = true;
    }

    private void BindPhotoGesture(Slider slider)
    {
        slider.DragStarted += () => _photoControlDragging = true;
        slider.DragEnded += _ => _photoControlDragging = false;
    }

    private PhotoState ReadPhotoState(Dictionary<string, Transform3D> joints) => new(_shotFace, _shotEyes, _shotRightEye, _shotMouth, _shotTongue, _photoBackground, _photoBackgroundName, _localPhotoBackground, _localPhotoName, _backgroundZoom, _backgroundPan, _preview.EditorPoseNumber, _preview.PhotoAnimationFrame, joints, _preview.PhotoCamera, _cameraView, Document.StyleIndex, _clothingState, _photoPortrait, _preview.PhotoPhysicsPaused, Document.CoverStyle, Document.Cover, Document.Portrait);

    private void RecordPhotoStep()
    {
        if (!_photoChanged)
            return;

        _photoChanged = false;
        PhotoState previous = _photoSteps[_photoStep];
        PhotoState current = ReadPhotoState(_photoJointsChanged ? new Dictionary<string, Transform3D>(_preview.PhotoJoints) : previous.Joints);
        _photoJointsChanged = false;

        if (current == previous)
            return;

        _photoSteps.RemoveRange(_photoStep + 1, _photoSteps.Count - _photoStep - 1);
        _photoSteps.Add(current);

        if (_photoSteps.Count > 61)
            _photoSteps.RemoveAt(0);

        _photoStep = _photoSteps.Count - 1;
        RefreshHistory();
    }

    private void StepPhotoHistory(int direction)
    {
        _preview.FinishRuleDrag();
        RecordPhotoStep();
        int index = _photoStep + direction;

        if ((uint)index >= (uint)_photoSteps.Count)
            return;

        PhotoState previous = _photoSteps[_photoStep];
        _photoStep = index;
        PhotoState state = _photoSteps[index];
        _restoringPhoto = true;

        try
        {
            _photoBackgroundRequest++;
            _shotFace = state.Face;
            _shotEyes = state.LeftEye;
            _shotRightEye = state.RightEye;
            _shotMouth = state.Mouth;
            _shotTongue = state.Tongue;
            _localPhotoBackground = state.LocalImage;
            _localPhotoName = state.LocalName;

            if (!ReferenceEquals(_photoBackground, state.Background))
                _photoBackground?.ReleaseTexture();

            _photoBackground = state.Background;
            _photoBackgroundName = state.BackgroundName;
            _backgroundZoom = state.Zoom;
            _backgroundPan = state.Pan;
            _photoPortrait = state.PortraitTarget;
            _preview.SetPhotoPhysicsPaused(state.PhysicsPaused);
            bool outfitChanged = Document.StyleIndex != state.Style || _clothingState != state.Clothing;

            if (outfitChanged)
            {
                Document.SelectStyle(state.Style);
                _clothingState = state.Clothing;
                RefreshClothingStates();
                RefreshPreview(false);
                RefreshPreviewStyles();
            }

            ApplyPreviewBackdrop(true);

            if (outfitChanged || previous.Joints != state.Joints || previous.Clip != state.Clip || previous.Frame != state.Frame)
            {
                _preview.PhotoJoints.Clear();

                foreach (KeyValuePair<string, Transform3D> joint in state.Joints)
                    _preview.PhotoJoints.Add(joint.Key, joint.Value);

                _preview.ApplyEditorPose(state.Clip, true, state.Frame);
            }

            _cameraView = state.CameraView;
            _cameraButtons[_cameraView].ButtonPressed = true;
            _preview.PhotoCamera = state.Camera;
            ApplyShotFace();
            Document.CoverStyle = state.CoverStyle;

            if (previous.Cover != state.Cover)
                Document.Cover = state.Cover;

            if (previous.Portrait != state.Portrait)
                Document.Portrait = state.Portrait;

            if (outfitChanged ||
                previous.Face != state.Face ||
                previous.LeftEye != state.LeftEye ||
                previous.RightEye != state.RightEye ||
                previous.Mouth != state.Mouth ||
                previous.Tongue != state.Tongue ||
                previous.PortraitTarget != state.PortraitTarget ||
                previous.PhysicsPaused != state.PhysicsPaused ||
                previous.CoverStyle != state.CoverStyle ||
                previous.LocalImage != state.LocalImage ||
                previous.BackgroundName != state.BackgroundName ||
                previous.Zoom != state.Zoom ||
                previous.Pan != state.Pan ||
                previous.Joints != state.Joints ||
                previous.Clip != state.Clip ||
                previous.Frame != state.Frame)
                BuildPhotoPanel();
            else if (previous.Cover != state.Cover || previous.Portrait != state.Portrait)
                RefreshShotThumbnail();

            RefreshPreviewPoseControls();
            RefreshHistory();
        }
        finally
        {
            _restoringPhoto = false;
        }
    }

    private sealed class PhotoBackdrop
    {
        private readonly Image? _source;
        private Texture2D? _texture;

        internal PhotoBackdrop(Image source) => _source = source;

        internal PhotoBackdrop(Texture2D shared) => _texture = shared;

        internal Texture2D Texture => _texture ??= ImageTexture.CreateFromImage(_source!);

        internal void ReleaseTexture()
        {
            if (_source is null)
                return;

            _texture?.Dispose();
            _texture = null;
        }
    }

    private sealed record PhotoState(CharacterFaceExpression Face, float LeftEye, float RightEye, float Mouth, float Tongue, PhotoBackdrop? Background, string BackgroundName, PhotoBackdrop? LocalImage, string? LocalName, float Zoom, Vector2 Pan, int Clip, float Frame, Dictionary<string, Transform3D> Joints, GameCameraPose Camera, OutfitView CameraView, int Style, int Clothing, bool PortraitTarget, bool PhysicsPaused, CoverStyle CoverStyle, byte[] Cover, byte[] Portrait);
}