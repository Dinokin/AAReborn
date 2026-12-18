using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed unsafe class NativeCharacter
{
    private static Api* Runtime => (Api*)NativeAnimation.Simulation;
    private readonly ulong _actor;
    private Vector3 _wind;
    private ulong _windTick;
    private CharacterSkeleton Body { get; }

    internal NativeCharacter(CharacterSkeleton body)
    {
        Body = body;
        _actor = Runtime->Create(body.Handle);
    }

    internal void Release()
    {
        Runtime->Destroy(_actor);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<ulong, ulong> Create;
        internal delegate* unmanaged[Cdecl]<ulong, void> Destroy;
        internal delegate* unmanaged[Cdecl]<ulong, in BindingInput, int> Bind;
        internal delegate* unmanaged[Cdecl]<ulong, in SimulationChange, int> Change;
        internal delegate* unmanaged[Cdecl]<in SimulationFrame, int> Run;
        internal delegate* unmanaged[Cdecl]<ulong, in PoseOutput, int> Capture;
    }

    internal void Bind<T>(Part part, ulong rig, int operation, ref T payload) where T : unmanaged
    {
        fixed (T* address = &payload)
        {
            var input = new BindingInput(rig, (nint)address, sizeof(T), operation, part);

            if (Runtime->Bind(_actor, input) < 0)
                throw new InvalidOperationException($"Invalid character binding for {part}, operation {operation}.");
        }
    }

    internal void Change(Part part, ActionKind action, ulong target = 0)
    {
        var change = new SimulationChange(part, action, target);

        if (Runtime->Change(_actor, change) < 0)
            throw new InvalidOperationException($"Invalid {part} change {action}.");
    }

    internal int CaptureGarment(ulong rig, Span<JointOffset> joints)
    {
        fixed (JointOffset* output = joints)
        {
            var request = new PoseOutput(rig, (nint)output, joints.Length);
            int count = Runtime->Capture(_actor, request);

            if (count < 0)
                throw new InvalidOperationException("Invalid garment capture.");

            return count;
        }
    }

    internal void SetWind(Vector3 wind)
    {
        _wind = wind;
        _windTick = Engine.GetPhysicsFrames();
    }

    internal void Simulate(CharacterSkeleton rig, double seconds, JoltGarment? garment)
    {
        if (_wind != Vector3.Zero && _windTick != Engine.GetPhysicsFrames())
            _wind = Vector3.Zero;

        var stage = garment?.StageContact() ?? default;
        var input = new SimulationFrame(_actor, rig.Handle, Body.GlobalTransform, seconds, Engine.GetProcessFrames(), stage.Point, stage.Normal, _wind);
        if (Runtime->Run(input) < 0)
            throw new InvalidOperationException("Character simulation failed.");
    }

    internal enum Part
    {
        Body = 0,
        Garment = 1,
        Hair = 2,
        Mount = 3,
    }

    internal enum ActionKind
    {
        Run = 0,
        Suspend = 1,
        Reset = 2,
        Release = 3,
        Invalidate = 4,
        Prime = 5
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct BindingInput(ulong Rig, nint PayloadAddress, int Size, int Operation, Part Target);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct SimulationChange(Part Part, ActionKind Action, ulong Target);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PoseOutput(ulong Rig, nint Joints, int Capacity);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct JointOffset(int Index, Vector3 Offset);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct SimulationFrame(ulong Actor, ulong Rig, Transform3D World, double Seconds, ulong Frame, Vector3 StagePoint, Vector3 StageNormal, Vector3 Wind);
}