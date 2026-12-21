using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using Godot;
using static AAReborn.Characters.Rendering.Shared.NativeCharacter;
using static AAReborn.Formats.Original.Models.TtyPreset;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class TtyBody : Node
{
    private const int ChestChains = 4;
    private const int GluteChains = 2;
    private const int SideCount = 2;
    private const int HelperOffset = 2;
    private const int PhysicsPriority = 10;

    // AA2Play 0x54AFD0 orders each figure's small, middle and large animation frames together.
    private static readonly string[] ChestSuffixes = ["_hosoS", "_hoso", "_hosoD", "_syou", "", "_dai", "_debuS", "_debu", "_debuD"];
    private static readonly string[] ChestBones = ["a01_J_MuneL_01", "a01_J_MuneL_02", "a01_J_ChikuL_01", "a01_J_ChikuL_02", "a01_J_MuneR_01", "a01_J_MuneR_02", "a01_J_ChikuR_01", "a01_J_ChikuR_02"];
    private readonly List<Chain> _chains = [];
    private Parameters _animated;
    private ChestPresets? _chestPresets;
    private CharacterSkeleton _rig = null!;
    private bool _running = true;

    internal NativeCharacter? Runtime
    {
        get;
        set
        {
            field = value;

            if (value is not null)
                Bind();
        }
    }

    internal BodyAnimation AnimatedSides
    {
        get;
        set
        {
            if (field == value)
                return;

            BodyAnimation previous = field;
            field = value;

            if (_chains.Count == 0 || Runtime is null)
                return;

            if (previous.Glutes != value.Glutes)
            {
                AnimationSides glutes = value.Glutes;
                Runtime.Bind(Part.Body, _rig.Handle, (int)Operation.Mask, ref glutes);
            }

            if (previous.Chest != value.Chest)
                BindChestAnimation();
        }
    }

    public override void _Ready()
    {
        _rig = GetParent<CharacterSkeleton>();
        ProcessPhysicsPriority = PhysicsPriority;
        _rig.VisibilityChanged += UpdateRunning;
        UpdateRunning();
    }

    public override void _ExitTree()
    {
        _rig.VisibilityChanged -= UpdateRunning;
        RequestReady();
    }

    internal void SetRunning(bool running)
    {
        _running = running;

        if (IsNodeReady())
            UpdateRunning();
    }

    private void UpdateRunning()
    {
        bool enabled = _running && _chains.Count != 0 && _rig.IsVisibleInTree();
        SetPhysicsProcess(enabled);
        Runtime?.Change(Part.Body, enabled ? ActionKind.Run : ActionKind.Suspend);
    }

    internal void AdoptFit(TtyBody source)
    {
        _chains.Clear();
        _chains.AddRange(source._chains);
        _chestPresets = source._chestPresets;
        _animated = source._animated;

        if (Runtime is not null)
            Bind();
    }

    internal void Refit()
    {
        Runtime?.Change(Part.Body, ActionKind.Reset);
    }

    public override void _PhysicsProcess(double delta)
    {
        var tick = new Tick(_rig.GlobalTransform, delta);
        Runtime?.Bind(Part.Body, _rig.Handle, (int)Operation.Advance, ref tick);
    }

    internal void Configure(CharacterSkeleton rig, Chest chest, Dictionary<string, Transform3D> rest, byte[]? glutes)
    {
        _rig = rig;
        _chestPresets = null;
        _chains.Clear();
        _chains.EnsureCapacity(SideCount * (ChestChains + GluteChains));

        if (Read(glutes, GluteChains) is { } glutePreset)
            AddGlutes(glutePreset, rest);

        if (Read(chest.Bytes, ChestChains) is { } chestPreset)
            AddChest(chestPreset, chest);

        if (Runtime is not null)
            Bind();
    }

    private static TtyPreset? Read(byte[]? bytes, int slots)
    {
        try
        {
            return bytes is null ? null : Decode(bytes, slots);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return null;
        }
    }

    private unsafe void Bind()
    {
        if (_rig is null)
            return;

        fixed (Chain* chains = CollectionsMarshal.AsSpan(_chains))
        {
            var input = new Binding((nint)chains, _chains.Count, AnimatedSides.Glutes, _animated);
            Runtime!.Bind(Part.Body, _rig.Handle, (int)Operation.Fit, ref input);
        }

        if (AnimatedSides.Chest != AnimationSides.None)
            BindChestAnimation();

        if (IsNodeReady())
            UpdateRunning();
    }

    private void AddGlutes(TtyPreset preset, Dictionary<string, Transform3D> rest)
    {
        const int animatedPreset = 0;
        const int springPreset = 1;

        if (!preset.Presets.TryGetValue(springPreset, out Preset? spring) || !preset.Presets.TryGetValue(animatedPreset, out Preset? animated))
            return;

        animated.Groups[0].Parameters.AsSpan().CopyTo(_animated);

        for (var side = 0; side < SideCount; side++)
        {
            for (var index = 0; index < GluteChains; index++)
            {
                string[] names = preset.Names[side, index];
                int bone = _rig.FindBone(names[0]);
                Group group = spring.Groups[index];
                int anchor = group.Anchor + HelperOffset;
                int output = group.OutputHelperSlot + HelperOffset;

                if (bone < 0 || anchor >= names.Length || output >= names.Length || !rest.TryGetValue(names[anchor], out Transform3D origin) || !rest.TryGetValue(names[output], out Transform3D target))
                    continue;

                int helper = _rig.FindBone(names[anchor]);

                if (helper < 0 || _rig.FindBone(names[output]) < 0)
                    continue;

                var chain = new Chain(bone, group, _chains.Count)
                {
                    Anchor = origin,
                    Output = target,
                    Parent = _rig.GetBoneParent(helper),
                    Side = side == 0 ? AnimationSides.Left : AnimationSides.Right,
                    Mode = PoseMode.Spring,
                    AnimatedRoot = index == 0 ? 1 : 0
                };

                if (index == 0)
                    BindContact(ref chain, side == 0, true);

                _chains.Add(chain);
            }
        }
    }

    private void BindContact(ref Chain chain, bool left, bool glute)
    {
        if (glute)
        {
            chain.LimbStart = _rig.FindBone(left ? "a01_J_UplegL_010" : "a01_J_UplegR_010");
            chain.LimbEnd = _rig.FindBone(left ? "a01_J_LegL_01" : "a01_J_LegR_01");
            chain.ContactTip = _rig.FindBone(left ? "a01_J_SiriL_020" : "a01_J_SiriR_020");
        }
        else
        {
            chain.LimbStart = _rig.FindBone(left ? "a01_J_ArmL_01" : "a01_J_ArmR_01");
            chain.LimbEnd = _rig.FindBone(left ? "a01_J_UdeL_01" : "a01_J_UdeR_01");
            chain.ContactTip = _rig.FindBone(left ? "a01_J_MuneL_02" : "a01_J_MuneR_02");
        }

        if (chain.LimbStart < 0 || chain.LimbEnd < 0)
            chain.ContactTip = -1;
    }

    private void AddChest(TtyPreset preset, Chest chest)
    {
        ChestPresets selected = SelectPresets(chest.Figure, chest.Size, chest.Clothed);

        if (!preset.Presets.TryGetValue(selected.Baseline, out Preset? baseline) || !preset.Presets.TryGetValue(selected.Lower, out Preset? lower) || !preset.Presets.TryGetValue(selected.Upper, out Preset? upper))
            return;

        _chestPresets = selected;

        for (var side = 0; side < SideCount; side++)
        {
            int first = _chains.Count;

            for (var index = 0; index < ChestChains; index++)
            {
                string[] names = preset.Names[side, index];
                int bone = _rig.FindBone(names[0]);
                bool tip = index == ChestChains - 1;

                if (bone < 0 || (!tip && baseline.Groups[index].Mode == PoseMode.Rest))
                    continue;

                Group group = baseline.Groups[index];
                var chain = new Chain(bone, group, baseline.PerChain ? _chains.Count : first);
                chain.Blend(lower.Groups[index], upper.Groups[index], selected.Weight);

                if (!chest.Clothed)
                    chest.Fit.Configure(chain.Spring, index);

                Transform3D? anchor = chest.Fit.ResolveHelper(names, index, group.Anchor);
                Transform3D? output = chest.Fit.ResolveHelper(names, index, group.OutputHelperSlot);
                int helper = _rig.FindBone(CharacterChestFit.HelperName(names, group.Anchor));
                chain.Parent = _rig.GetBoneParent(anchor.HasValue && helper >= 0 ? helper : bone);
                chain.Anchor = anchor.GetValueOrDefault();
                chain.Output = output.GetValueOrDefault();
                chain.TipDepth = tip ? chest.Fit.TipDepth : 0;
                chain.Reference = names.Length > 1 ? _rig.FindBone(names[1]) : -1;

                if (_chains.Count == first)
                    BindContact(ref chain, side == 0, false);

                chain.Mirrored = side;
                chain.HasAnchor = anchor.HasValue ? 1 : 0;
                chain.HasOutput = output.HasValue ? 1 : 0;
                _chains.Add(chain);
            }
        }
    }

    internal static bool IsAnimatedChestBone(string name, AnimationSides sides)
    {
        int index = Array.IndexOf(ChestBones, name);

        return index >= 0 && (sides & (index < ChestChains ? AnimationSides.Left : AnimationSides.Right)) != 0;
    }

    private void BindChestAnimation()
    {
        if (_chestPresets is not { } selected)
            return;

        string lower = ChestSuffixes[selected.Key];
        string upper = ChestSuffixes[selected.Key + 1];

        var input = new ChestBinding
        {
            Weight = selected.Weight
        };

        for (var side = 0; side < SideCount; side++)
        {
            AnimationSides selection = side == 0 ? AnimationSides.Left : AnimationSides.Right;

            if ((AnimatedSides.Chest & selection) == 0)
                continue;

            input.Sides |= selection;

            for (int index = side * ChestChains; index < (side + 1) * ChestChains; index++)
            {
                string name = ChestBones[index];
                int target = _rig.FindBone(name);
                var track = new ChestTrack(target, lower.Length == 0 ? target : _rig.FindBone(name + lower), upper.Length == 0 ? target : _rig.FindBone(name + upper));

                if (track.Target < 0 || track.Lower < 0 || track.Upper < 0)
                {
                    input.Sides &= ~selection;

                    break;
                }

                input.Tracks[index] = track;
            }
        }

        Runtime!.Bind(Part.Body, _rig.Handle, (int)Operation.ChestAnimation, ref input);
    }

    internal readonly record struct Chest(CharacterChestFit Fit, int Figure, int Size, bool Clothed, byte[]? Bytes);

    private readonly record struct ChestTrack(int Target, int Lower, int Upper);

    [InlineArray(SideCount * ChestChains)]
    private struct ChestTracks
    {
        private ChestTrack _first;
    }

    private struct ChestBinding
    {
        internal AnimationSides Sides;
        internal float Weight;
        internal ChestTracks Tracks;
    }

    private enum Operation
    {
        Fit = 0,
        Advance = 1,
        Mask = 2,
        ChestAnimation = 3
    }

    [InlineArray(GroupValueCount)]
    private struct Parameters
    {
        private float _first;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Binding(nint Chains, int Count, AnimationSides Mask, Parameters Animated);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Tick(Transform3D World, double Seconds);

    [StructLayout(LayoutKind.Sequential)]
    private struct Chain
    {
        internal Transform3D Anchor, Output;
        internal Parameters Spring;
        internal int Bone, Parent, Source, Reference, HasAnchor, HasOutput, Mirrored, AnimatedRoot;
        internal AnimationSides Side;
        internal PoseMode Mode;
        internal SpringResponse Response;
        internal byte SuppressPositive;
        internal float Translation, Upward, Rotation, Correction, TipDepth;
        internal int LimbStart, LimbEnd, ContactTip;

        internal Chain(int bone, Group group, int source)
        {
            Bone = bone;
            Source = source;
            Reference = -1;
            ContactTip = -1;
            Mode = group.Mode;
            Response = group.Response;
            Translation = group.Translation;
            Upward = group.UpwardTranslation;
            Rotation = group.Rotation;
            Correction = group.CorrectRotation ? group.CorrectionGain : 0;
            SuppressPositive = group.SuppressPositiveCorrection ? (byte)1 : (byte)0;
            group.Parameters.AsSpan().CopyTo(Spring);
        }

        internal unsafe void Blend(Group lower, Group upper, float blend)
        {
            fixed (Chain* chain = &this)
            {
                fixed (float* first = lower.Parameters, last = upper.Parameters)
                {
                    BlendSpring(chain, Endpoint(lower, first), Endpoint(upper, last), blend);
                }
            }

            static SpringEndpoint Endpoint(Group group, float* parameters) => new((nint)parameters, group.Translation, group.UpwardTranslation, group.Rotation)
            {
                Correction = group.CorrectionGain,
                Correct = group.CorrectRotation ? 1 : 0,
                Suppress = group.SuppressPositiveCorrection ? 1 : 0
            };
        }
    }
}