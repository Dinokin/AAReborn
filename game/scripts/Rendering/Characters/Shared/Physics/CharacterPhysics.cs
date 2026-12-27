using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Physics;

internal partial class CharacterPhysics : Node3D
{
    internal NativeAnimation.BoundHead Head;

    internal TtyBody Secondary { get; } = new()
    {
        Name = "SecondaryMotion"
    };

    internal JoltHair Hair { get; set; } = null!;
    internal JoltGarment? Cloth { get; set; }

    internal NativeCharacter.WindTarget WindTarget => Secondary.Runtime?.WindBinding(Hair.AcceptsWind) ?? default;

    internal bool SimulationEnabled
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;

            if (!IsInsideTree())
                return;

            if (value)
                AttachSimulation();
            else
                ReleaseSimulation();
        }
    } = true;

    public override void _EnterTree()
    {
        SetPhysicsProcess(false);

        if (SimulationEnabled)
            AttachSimulation();
    }

    public override void _ExitTree()
    {
        _streams = 0;
        _effects.Clear();
        ReleaseSimulation();
    }

    private void AttachSimulation()
    {
        Secondary.Runtime = new NativeCharacter(this);
        Hair.Runtime = Secondary.Runtime;

        if (Cloth is not null)
            Cloth.Runtime = Secondary.Runtime;
    }

    private void ReleaseSimulation()
    {
        if (Secondary.Runtime is not { } runtime)
            return;

        Secondary.Runtime = null;
        Hair.Runtime = null;

        if (Cloth is not null)
            Cloth.Runtime = null;

        runtime.Release();
    }

    internal void SetSimulationPaused(bool paused)
    {
        Secondary.SetRunning(!paused);
        Hair.SetRunning(!paused);
        Cloth?.SetRunning(!paused);
        _liquidPaused = paused;
    }

    internal void ResetSprings()
    {
        // A detached fit has no simulated pose yet. Its first step already starts at the selected pose.
        bool invalidateGarment = Cloth is { AwaitingPose: false } cloth && cloth.MarkDirty();
        Secondary.Runtime?.ResetSprings(NativeCharacter.ActionKind.Reset, invalidateGarment);
    }

    internal void Refit()
    {
        Hair.MarkDirty();
        bool invalidateGarment = Cloth?.MarkDirty() == true;
        Secondary.Runtime?.ResetSprings(NativeCharacter.ActionKind.Invalidate, invalidateGarment);
    }

    internal void RebuildForPose(Action setPose)
    {
        ResetSprings();
        setPose();

        if (_streams > 0)
            SubmitTargets(Operation.Targets, 0);
    }
}