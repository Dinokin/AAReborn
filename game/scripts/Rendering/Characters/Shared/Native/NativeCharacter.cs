using System.Runtime.InteropServices;
using AAReborn.Rendering.Characters.Shared.Physics;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal sealed unsafe class NativeCharacter
{
    private static readonly Api* Runtime = (Api*)NativeApi.Physics;
    private readonly ulong _actor;
    private readonly ulong _bodyNode;
    private readonly CharacterPhysics _physics;

    internal NativeCharacter(CharacterPhysics physics)
    {
        _physics = physics;
        CharacterSkeleton body = physics.Hair.Body;
        _bodyNode = body.GetInstanceId();
        _actor = Runtime->Create(body.Handle);
    }

    internal ulong WardrobeFrame { private get; set; }

    internal bool WarmingGarment => Runtime->Warming(_actor) != 0;

    internal bool Held { get; private set; }

    internal static void PrepareSprings(ulong rig, in ChestFit fit, in SpringBatch springs)
    {
        if (Runtime->Springs(rig, fit, springs) == 0)
            throw new InvalidOperationException("Invalid spring chain or skeleton.");
    }

    internal void Hold(bool hold)
    {
        if (Held == hold)
            return;

        if (Runtime->Snapshot(_actor, hold ? SnapshotAction.Hold : SnapshotAction.Resume, null, 0) < 0)
            throw new InvalidOperationException("Could not synchronize character physics.");

        Held = hold;
    }

    internal byte[] CaptureSimulation()
    {
        int length = Runtime->Snapshot(_actor, SnapshotAction.Measure, null, 0);

        if (length <= 0)
            throw new InvalidDataException("Could not measure character physics.");

        byte[] buffer = GC.AllocateUninitializedArray<byte>(length);

        fixed (byte* bytes = buffer)
        {
            if (Runtime->Snapshot(_actor, SnapshotAction.Save, bytes, length) != length)
                throw new InvalidDataException("Could not capture character physics.");
        }

        return buffer;
    }

    internal bool RestoreSimulation(byte[] buffer)
    {
        _physics.Cloth?.Prepare();
        _physics.Hair.Prepare(true);

        fixed (byte* bytes = buffer)
        {
            return Runtime->Snapshot(_actor, SnapshotAction.Restore, bytes, buffer.Length) == buffer.Length;
        }
    }

    internal void Release()
    {
        Runtime->Destroy(_actor);
    }

    internal void Bind<T>(Part part, ulong rig, int operation, ref T payload) where T : unmanaged
    {
        fixed (T* address = &payload)
        {
            Bind(_actor, new BindingInput(rig, (nint)address, sizeof(T), operation, part));
        }
    }

    internal static void BindGarment<T>(NativeCharacter? runtime, ulong rig, int operation, ref T payload) where T : unmanaged
    {
        fixed (T* address = &payload)
        {
            Bind(runtime?._actor ?? 0, new BindingInput(rig, (nint)address, sizeof(T), operation, Part.Garment));
        }
    }

    private static void Bind(ulong actor, in BindingInput input)
    {
        if (Runtime->Bind(actor, input) < 0)
            throw new InvalidOperationException($"Invalid character binding for {input.Target}, operation {input.Operation}.");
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

    internal static void ApplyWind(in NativePlayback.Wind wind, bool gust, ReadOnlySpan<WindTarget> targets)
    {
        fixed (WindTarget* start = targets)
        {
            Runtime->SetWind(wind, gust ? 1 : 0, start, targets.Length);
        }
    }

    internal void ResetSprings(ActionKind hair, bool invalidateGarment)
    {
        if (Runtime->ResetSprings(_actor, hair, invalidateGarment ? 1 : 0) == 0)
            throw new InvalidOperationException("Character reset failed.");
    }

    internal void Simulate(CharacterSkeleton rig, double seconds, bool preparing = false)
    {
        ref NativeRig.BoundHead head = ref _physics.Head;
        bool body = rig.Handle == head.Binding.Body;

        fixed (NativeRig.HeadPiece* pieces = body ? head.Pieces : null)
        {
            NativeRig.HeadBinding binding = body ? head.Binding : default;
            var input = new SimulationFrame(_actor, rig.Handle, _bodyNode, seconds, WardrobeFrame, preparing ? 1 : 0, body ? head.Pieces.Length : 0, body ? (nint)(&binding) : 0, (nint)pieces);

            if (Runtime->Run(input) < 0)
                throw new InvalidOperationException("Character simulation failed.");
        }
    }

    private enum SnapshotAction
    {
        Measure = 0,
        Save = 1,
        Restore = 2,
        Hold = 3,
        Resume = 4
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
        internal delegate* unmanaged[Cdecl]<in NativePlayback.Wind, int, WindTarget*, int, void> SetWind;
        internal delegate* unmanaged[Cdecl]<ulong, int> Warming;
        internal delegate* unmanaged[Cdecl]<ulong, SnapshotAction, byte*, int, int> Snapshot;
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
    internal readonly record struct SimulationFrame(ulong Actor, ulong Rig, ulong Body, double Seconds, ulong WardrobeFrame, int Preparing, int PieceCount, nint Head, nint Pieces);
}