using System.Runtime.InteropServices;
using Godot;
using static AAReborn.Characters.Rendering.Shared.CharacterPhysics;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed unsafe class NativeCharacter
{
    private readonly ulong _actor;

    internal NativeCharacter(CharacterSkeleton body)
    {
        Body = body;
        _actor = Runtime->Create(body.Handle);
    }

    private static Api* Runtime => (Api*)NativeAnimation.Simulation;
    private CharacterSkeleton Body { get; }

    internal static ChestPresets SelectPresets(int figure, int size, bool clothed)
    {
        ChestPresets presets;
        Runtime->Presets(figure, size, clothed ? 1 : 0, &presets);

        return presets;
    }

    internal static ChestFit FitChest(int figure, bool clothed, ReadOnlySpan<byte> fields)
    {
        if ((uint)figure >= 3 || fields.Length < 8)
            throw new ArgumentOutOfRangeException();

        ChestFit fit;

        fixed (byte* source = fields)
        {
            Runtime->Fit(figure, clothed ? 1 : 0, source, &fit);
        }

        return fit;
    }

    internal static void ConfigureChest(in ChestFit fit, Span<float> group, int chain)
    {
        if (group.Length < 21)
            throw new ArgumentException(nameof(group));

        fixed (float* parameters = group)
        {
            Runtime->Configure(fit, parameters, chain);
        }
    }

    internal static Transform3D BlendHelper(Transform3D lower, Transform3D upper, float blend)
    {
        Runtime->Helper(ref lower, upper, blend);

        return lower;
    }

    internal static Transform3D HairAnchor(Transform3D neck, Transform3D reference, Transform3D local)
    {
        Transform3D anchor = default;
        Runtime->Anchor(neck, reference, local, ref anchor);

        return anchor;
    }

    internal static void PrepareBody(ref LiquidBody body, in BodySource source, CharacterLiquidEffect.Binding* binding)
    {
        Runtime->PrepareBody(ref body, source, binding);
    }

    internal static void PrepareLink(ref Link link, in JointSource source, LiquidBody* bodies, Transform3D* anchors)
    {
        Runtime->PrepareLink(ref link, source, bodies, anchors);
    }

    internal static void PrepareParticle(ref Particle particle, in LiquidBody body, in CharacterLiquidEffect.Emitter emitter, in CharacterLiquidEffect.LaunchSample sample)
    {
        if (Runtime->PrepareParticle(ref particle, body, emitter, sample) == 0)
            throw new InvalidDataException("Unknown original liquid tail mode.");
    }

    internal static void BlendSpring(void* chain, in SpringEndpoint lower, in SpringEndpoint upper, float blend)
    {
        Runtime->Blend(chain, lower, upper, blend);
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

    internal void SetWind(in Vector3 direction, float strength)
    {
        Runtime->SetWind(_actor, direction, strength);
    }

    internal void Simulate(CharacterSkeleton rig, double seconds, JoltGarment? garment)
    {
        var input = new SimulationFrame(_actor, rig.Handle, Body.GetInstanceId(), seconds)
        {
            Stage = garment?.StageBinding ?? default
        };

        if (Runtime->Run(input) < 0)
            throw new InvalidOperationException("Character simulation failed.");
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ChestFit
    {
        internal byte* Slots;
        internal float Depth, Blend;
        internal int Shape, Control;
        internal fixed byte Fields[8];
    }

    internal struct ChestPresets
    {
        internal int Baseline, Lower, Upper, Key;
        internal float Weight;
    }

    internal readonly record struct SpringEndpoint(nint Parameters, float Translation, float Upward, float Rotation)
    {
        internal float Correction { get; init; }
        internal int Correct { get; init; }
        internal int Suppress { get; init; }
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
        internal delegate* unmanaged[Cdecl]<int, int, byte*, ChestFit*, void> Fit;
        internal delegate* unmanaged[Cdecl]<in ChestFit, float*, int, void> Configure;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, in Transform3D, float, void> Helper;
        internal delegate* unmanaged[Cdecl]<in Transform3D, in Transform3D, in Transform3D, ref Transform3D, void> Anchor;
        internal delegate* unmanaged[Cdecl]<ref LiquidBody, in BodySource, CharacterLiquidEffect.Binding*, void> PrepareBody;
        internal delegate* unmanaged[Cdecl]<ref Link, in JointSource, LiquidBody*, Transform3D*, void> PrepareLink;
        internal delegate* unmanaged[Cdecl]<ref Particle, in LiquidBody, in CharacterLiquidEffect.Emitter, in CharacterLiquidEffect.LaunchSample, int> PrepareParticle;
        internal delegate* unmanaged[Cdecl]<void*, in SpringEndpoint, in SpringEndpoint, float, void> Blend;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<int, int, int, ChestPresets*, void> Presets;
        internal delegate* unmanaged[Cdecl]<ulong, in Vector3, float, void> SetWind;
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
    internal readonly record struct SimulationFrame(ulong Actor, ulong Rig, ulong Body, double Seconds)
    {
        internal JoltGarment.Stage Stage { get; init; }
    }
}