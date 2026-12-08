using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private const int CardPortraitWidth = 740;
    private const int CardPortraitHeight = 900;
    private const int CardFullWidth = 800;
    private const int CardFullHeight = 1200;
    private const int CardSettleFrames = 100;
    private const int PortraitGazeIterations = 2;
    private const double CardGazeDeltaSeconds = 10;

    private bool _cardRender;
    private bool _cardPortrait;
    private Action<double>? _updateCardGaze;

    // Use a separate preview instance: this method never reads the creator's
    // camera, current outfit visibility, expression timers or animated model.
    internal void DisplayCard(RosterMember selected, bool portrait, int useCase = 0)
    {
        if (!IsInsideTree())
        {
            throw new InvalidOperationException("Add the card preview to the scene before rendering.");
        }

        using var assetContext = new Assets.CharacterAssetContext(selected);
        var pose = CharacterModel.ReadCardPose(selected, portrait);
        ClearModel();
        _cardRender = true;
        _cardPortrait = portrait;
        _conversation = false;
        SetProcess(false);
        SetProcessInput(false);
        MouseFilter = MouseFilterEnum.Ignore;
        _unavailable.Hide();
        _viewport.Size = portrait ? new(CardPortraitWidth, CardPortraitHeight) : new(CardFullWidth, CardFullHeight);
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        LightingProfile = 0;
        var lighting = PrepareLighting(true);
        var capture = CharacterModel.Build(
            selected,
            useCase,
            false,
            CharacterModel.WardrobePreviewMode.Edit,
            null,
            lighting: lighting,
            cardPose: pose);
        _model = capture.Model;
        _updateCardGaze = capture.UpdateCardGaze;
        _viewport.AddChild(_model);
        var accessories = selected.AccessoriesForLook(0);
        if (!accessories.IsEmpty)
        {
            _ruleOverrides = CardModelOverrides.FromMember(selected);
            SetAccessories(accessories);
        }
        var native = pose.Camera;
        // AA2Edit 4D2E90 consumes the same eight ICF floats as the conversation
        // camera. The CCameraNormal orbit is Tz * RyRxRz around the stored anchor.
        var rotation = new Basis(Vector3.Up, native.Yaw) * new Basis(Vector3.Right, native.Pitch) *
            new Basis(Vector3.Back, native.Roll);
        _camera.Fov = Mathf.RadToDeg(native.Fov);
        var cameraPosition = new Vector3(native.AnchorX, native.AnchorY, native.AnchorZ) +
            rotation.Z * native.Distance;
        _camera.Transform = new(rotation, cameraPosition);
        Texture = _viewport.GetTexture();
        Show();
    }

    internal async Task SettleCard(Action<float>? progress = null)
    {
        if (!_cardRender || _model is null)
        {
            throw new InvalidOperationException("No card render is active.");
        }

        var model = _model;
        int gazeIterations = _cardPortrait ? PortraitGazeIterations : CardSettleFrames;
        // Native card export settles secondary motion for 100 iterations. Godot
        // rigid bodies must run through real physics ticks, not direct callbacks.
        for (int settleFrameIndex = 0; settleFrameIndex < CardSettleFrames; settleFrameIndex++)
        {
            GodotObject physicsFrameTree = GetTree();
            await ToSignal(physicsFrameTree, SceneTree.SignalName.PhysicsFrame);
            if (!IsInstanceValid(model) || _model != model)
            {
                throw new InvalidOperationException("The card model changed during capture.");
            }

            // AA2Edit updates gaze in two portrait draws or 100 cover draws, with a 10000 ms delta.
            if (settleFrameIndex < gazeIterations)
                _updateCardGaze?.Invoke(CardGazeDeltaSeconds);

            if (progress is not null)
            {
                float fraction = (settleFrameIndex + 1) / (float)CardSettleFrames;
                progress.Invoke(fraction);
            }
        }
        GodotObject processFrameTree = GetTree();
        await ToSignal(processFrameTree, SceneTree.SignalName.ProcessFrame);
        foreach (var body in model.FindChildren(
            "*",
            "RigidBody3D",
            true,
            false).OfType<RigidBody3D>())
        {
            body.Freeze = true;
        }

        FreezeAnimation();
    }
}
