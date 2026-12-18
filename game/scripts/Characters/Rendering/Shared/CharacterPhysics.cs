using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics : Node3D
{
    internal JoltBody Secondary { get; } = new() { Name = "SecondaryMotion" };
    internal JoltHair Hair { get; set; } = null!;
    internal JoltGarment? Cloth { get; set; }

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
        runtime?.Release();
    }

    internal void SetSimulationPaused(bool paused)
    {
        Secondary.SetRunning(!paused);
        Hair.SetRunning(!paused);
        Cloth?.SetRunning(!paused);
        SetPhysicsProcess(!paused && _streams > 0);
    }

    internal void RebuildForPose(Action setPose)
    {
        Secondary.Refit();
        Hair.Reset();
        Cloth?.Refit();
        setPose();

        if (_streams > 0)
            FitTargets();

        if (Secondary.IsNodeReady() && Secondary.GetParent() is CharacterSkeleton rig && rig.IsVisibleInTree())
            Secondary.Runtime?.Change(NativeCharacter.Part.Body, NativeCharacter.ActionKind.Prime);
    }

    internal void ApplyWind(Vector3 direction, float strength)
    {
        Secondary.Runtime?.SetWind(direction * strength);
        Hair.ApplyWind(direction, strength);
    }
}