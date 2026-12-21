using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed unsafe class NativeCharacter
{
    private readonly ulong _actor;
    private readonly ulong _bodyNode;

    internal NativeCharacter(CharacterSkeleton body)
    {
        _bodyNode = body.GetInstanceId();
        _actor = Runtime->Create(body.Handle);
    }

    private static Api* Runtime => (Api*)NativeAnimation.Simulation;

    internal static void PrepareSprings(ulong rig, in ChestFit fit, in SpringBatch springs)
    {
        if (Runtime->Springs(rig, fit, springs) == 0)
            throw new InvalidOperationException("Invalid spring chain or skeleton.");
    }

    internal void Release()
    {
        Runtime->Destroy(_actor);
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

    internal void Change(Part part, ActionKind action)
    {
        var change = new SimulationChange(part, action);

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

    internal WindTarget WindBinding(bool hair) => new(_actor, hair ? 1 : 0);

    internal static void ApplyWind(in NativePlayback.Wind wind, bool gust, WindTarget first, WindTarget second)
    {
        Runtime->SetWind(wind, gust ? 1 : 0, first, second);
    }

    internal void ResetSprings(ActionKind hair, bool invalidateGarment)
    {
        if (Runtime->ResetSprings(_actor, hair, invalidateGarment ? 1 : 0) == 0)
            throw new InvalidOperationException("Character reset failed.");
    }

    internal void Simulate(CharacterSkeleton rig, double seconds)
    {
        var input = new SimulationFrame(_actor, rig.Handle, _bodyNode, seconds);

        if (Runtime->Run(input) < 0)
            throw new InvalidOperationException("Character simulation failed.");
    }

    internal readonly record struct WindTarget(ulong Actor, int Hair);

    internal enum SpringShape
    {
        Preset = 0,
        Curved = 1,
        Directional = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ChestFit
    {
        internal SpringShape Mode;
        internal int ShapeCurve, ControlCurve, TipCurve;
        internal float Weight, Blend, Roundness, Direction, Height, Spacing, Depth;
    }

    internal readonly record struct SpringBatch(nint Chains, nint Helpers, nint Endpoints, int Count);

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<ulong, ulong> Create;
        internal delegate* unmanaged[Cdecl]<ulong, void> Destroy;
        internal delegate* unmanaged[Cdecl]<ulong, in BindingInput, int> Bind;
        internal delegate* unmanaged[Cdecl]<ulong, in SimulationChange, int> Change;
        internal delegate* unmanaged[Cdecl]<in SimulationFrame, int> Run;
        internal delegate* unmanaged[Cdecl]<ulong, ActionKind, int, int> ResetSprings;
        internal delegate* unmanaged[Cdecl]<ulong, in PoseOutput, int> Capture;
        internal delegate* unmanaged[Cdecl]<ulong, in ChestFit, in SpringBatch, int> Springs;
        internal delegate* unmanaged[Cdecl]<in NativePlayback.Wind, int, in WindTarget, in WindTarget, void> SetWind;
    }

    internal enum Part
    {
        Body = 0,
        Garment = 1,
        Hair = 2,
        Liquid = 4
    }

    internal enum ActionKind
    {
        Run = 0,
        Suspend = 1,
        Reset = 2,
        Release = 3,
        Invalidate = 4
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct BindingInput(ulong Rig, nint PayloadAddress, int Size, int Operation, Part Target);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct SimulationChange(Part Part, ActionKind Action);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PoseOutput(ulong Rig, nint Joints, int Capacity);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct JointOffset(int Index, Vector3 Offset);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct SimulationFrame(ulong Actor, ulong Rig, ulong Body, double Seconds);
}