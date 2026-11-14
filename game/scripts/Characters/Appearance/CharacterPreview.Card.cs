using Godot;

public partial class CharacterPreview
{
    private bool _cardRender;

    // Use a separate preview instance: this method never reads the creator's
    // camera, current outfit visibility, expression timers or animated model.
    internal void DisplayCard(CharacterCard selected, bool portrait, int useCase = 0)
    {
        if (!IsInsideTree())
        {
            throw new InvalidOperationException("Add the card preview to the scene before rendering.");
        }

        var pose = CharacterModel.ReadCardPose(selected, portrait);
        if (_model is not null)
        {
            _viewport.RemoveChild(_model);
            _model.QueueFree();
            _model = null;
        }
        _cardRender = true;
        _conversation = false;
        _blinkMeshes = [];
        _wardrobeActions = null;
        SetProcess(false);
        SetProcessInput(false);
        MouseFilter = MouseFilterEnum.Ignore;
        _unavailable.Hide();
        _viewport.Size = portrait ? new(740, 900) : new(800, 1200);
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        LightingProfile = 0;
        _model = CharacterModel.Build(
            selected,
            useCase,
            false,
            false,
            out _,
            null,
            out _,
            lighting: PrepareLighting(true),
            cardPose: pose);
        _viewport.AddChild(_model);
        var native = pose.Camera;
        // AA2Edit 4D2E90 consumes the same eight ICF floats as the conversation
        // camera. The CCameraNormal orbit is Tz * RyRxRz around the stored anchor.
        var rotation = new Basis(Vector3.Up, native.Yaw) * new Basis(Vector3.Right, native.Pitch) *
            new Basis(Vector3.Back, native.Roll);
        _camera.Fov = Mathf.RadToDeg(native.Fov);
        _camera.Transform = new(rotation, new Vector3(native.AnchorX, native.AnchorY, native.AnchorZ) +
            rotation.Z * native.Distance);
        Texture = _viewport.GetTexture();
        Show();
    }

    internal async System.Threading.Tasks.Task SettleCard(Action<float>? progress = null)
    {
        if (!_cardRender || _model is null)
        {
            throw new InvalidOperationException("No card render is active.");
        }

        var model = _model;
        // Native card export settles secondary motion for 100 iterations. Godot
        // rigid bodies must run through real physics ticks, not direct callbacks.
        for (int i = 0; i < 100; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (!GodotObject.IsInstanceValid(model) || _model != model)
            {
                throw new InvalidOperationException("The card model changed during capture.");
            }

            progress?.Invoke((i + 1) / 100f);
        }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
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
