using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics : Node3D
{
    internal TtyBody Secondary { get; } = new()
    {
        Name = "SecondaryMotion"
    };

    internal JoltHair Hair { get; set; } = null!;
    internal JoltGarment? Cloth { get; set; }

    internal NativeCharacter.WindTarget WindTarget => Secondary.Runtime?.WindBinding(Hair.AcceptsWind) ?? default;

    public override void _EnterTree()
    {
        SetPhysicsProcess(false);
        Secondary.Runtime = new NativeCharacter(Hair.Body);
        Hair.Runtime = Secondary.Runtime;

        if (Cloth is not null)
            Cloth.Runtime = Secondary.Runtime;
    }

    public override void _ExitTree()
    {
        NativeCharacter? runtime = Secondary.Runtime;
        Secondary.Runtime = null;
        Hair.Runtime = null;

        if (Cloth is not null)
            Cloth.Runtime = null;

        _streams = 0;
        _effects.Clear();
        runtime?.Release();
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
        bool invalidateGarment = Cloth?.MarkDirty() == true;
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