using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const int FirstSkirtLiftConversationClip = 45;
    private const int LastSkirtLiftConversationClip = 47;
    private const int ShowThatConversationClip = 50;
    private const int NoConversationClip = -1;
    private const float DefaultMouthWidthMaximum = 1.2f;
    private const float DefaultMouthWidthMinimum = 0.8f;
    private const int DefaultConversationClip = 59;
    private const int EditingClipOffset = 4;

    private static CharacterFaceExpression? ConversationRestingFace(OriginalPersonality? personality)
    {
        if (personality?.Face is not { } face)
            return null;

        return new CharacterFaceExpression(face.Eyes, face.EyeOpenness, face.Mouth, face.MouthOpenness, false)
        {
            Brow = face.Brow,
            MouthWidthMaximum = face.MouthWidthMaximum ?? DefaultMouthWidthMaximum,
            MouthWidthMinimum = face.MouthWidthMinimum ?? DefaultMouthWidthMinimum
        };
    }

    private static int PreviewClip(OriginalPersonality? personality, bool editing = false, bool conversation = false)
    {
        // The wardrobe opens on selector 4. Its general editing stance is selector 2 plus four.
        // 449B70 -> 53A2C0(selector 9) uses the conversation idle in HAK.
        int editingClipOffset = editing ? EditingClipOffset : 0;
        int? authoredClip = conversation ? personality?.StandingClip : editing ? personality?.EditingPose : personality?.CardPose;
        int? selectedClip = authoredClip + editingClipOffset;

        return selectedClip is { } clip && CharacterPose.IsClipIndex(clip) ? clip : (conversation ? DefaultConversationClip : editing ? 0 : 1) + editingClipOffset;
    }

    private static void AttachConversationCondomPackage(CharacterConversationAnimation animation, CharacterRig bodyRig, Appearance colors)
    {
        const string handFrame = "null_handR";
        const string packageFrame = "null_gomMidou";
        const string modelName = "item_00_00_00.xx";
        const string motionName = "HIK00_00_01_00.xa";

        if (bodyRig.Find(handFrame) < 0 || Assets.Instance.ReadMember(Clothing, modelName) is not { } modelBytes || Assets.Instance.ReadMember(Clothing, motionName) is not { } motionBytes)
            return;

        XxModel source = Assets.Instance.ReadModel(modelBytes, modelName: modelName);

        if (Frames(source.Root).FirstOrDefault(static frame => frame.Name == packageFrame) is not { } frame)
            return;

        // AA2 attaches null_item to the right-hand marker, leaving the package's own track local to it.
        var mount = new CharacterMount
        {
            Name = "CondomPackageMount",
            BoneName = handFrame
        };

        var package = new Node3D
        {
            Name = "CondomPackage"
        };

        AddMeshes(package, source, frame, Transform3D.Identity, colors, static _ => true);
        mount.AddChild(package);
        bodyRig.Skeleton.AddChild(mount);
        animation.BindCondomPackage(package, frame.Name, new CharacterAppearanceMotion.BoneAnimation([frame], motionBytes));
    }

    internal sealed record ConversationLiquid(CharacterSkinLiquidState? Skin, bool MouthVisible);

    internal readonly record struct ConversationPresentation(ConversationClothing? Clothing, ConversationLiquid? Liquid)
    {
        internal CharacterAppearanceState? Appearance { get; init; }
        internal bool Detached { get; init; }
        internal CharacterConversationAnimation? PreviousAnimation { get; init; }
    }

    internal sealed class ConversationPose(XxFrame root, Func<Dictionary<string, Transform3D>?> fittedChest)
    {
        private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
        private readonly List<SliderFrame> _sliders = [];
        private int _alternateRibbon;
        private Transform3D _authoredWaist;
        private Dictionary<string, Transform3D>? _chest;
        private bool _firstSample;
        private NativeAnimation.LocalSlot[] _locals = [];
        private int _ribbon;
        private ulong _rigVersion;
        private int[] _trackSlots = [];
        private int _waist;
        internal RibbonFit? Ribbons { get; set; }
        internal Vector3 WaistScale { get; set; } = Vector3.One;
        internal NativeAnimation.Frame[] Frames { get; private set; } = [];

        private void Bind(ulong rigVersion, ReadOnlySpan<CharacterPose.Track> tracks)
        {
            _indices.Clear();
            List<Entry> entries = [];
            Register(root, -1, true);
            Frames = new NativeAnimation.Frame[entries.Count];

            _sliders.Clear();

            for (var index = 0; index < entries.Count; index++)
            {
                Entry entry = entries[index];
                ref NativeAnimation.Frame frame = ref Frames[index];
                frame.Parent = entry.Parent;
                frame.Slot = entry.ApplyLocal ? entry.Slot : -1;
                frame.Rest = entry.ApplyLocal ? entry.Frame.Transform : Transform3D.Identity;

                if (entry.ApplyLocal && AauSliderTransform.ForFrame(entry.Frame) is { } slider)
                    _sliders.Add(new SliderFrame(index, slider));
            }

            _firstSample = true;
            _waist = Index(WaistBone);
            _ribbon = Index(RibbonBone);
            _alternateRibbon = Index(AlternateRibbonBone);

            _trackSlots = new int[tracks.Length];
            int nextSlot = Frames.Length;

            for (var index = 0; index < tracks.Length; index++)
            {
                string name = tracks[index].Name;

                if (!_indices.TryGetValue(name, out int slot))
                {
                    slot = nextSlot++;
                    _indices.Add(name, slot);
                }

                _trackSlots[index] = slot;
            }

            _locals = new NativeAnimation.LocalSlot[nextSlot];
            _rigVersion = rigVersion;

            void Register(XxFrame frame, int parent, bool isRoot)
            {
                int index = entries.Count;

                if (!_indices.TryGetValue(frame.Name, out int slot))
                {
                    slot = index;
                    _indices.Add(frame.Name, index);
                }

                entries.Add(new Entry(frame, parent, slot, !isRoot || frame.AauTransformParent));

                foreach (XxFrame child in frame.Children)
                    Register(child, index, isRoot && frame.AauTransformParent);
            }
        }

        internal void Sample(ulong rigVersion, CharacterConversationAnimation.Timeline timeline)
        {
            if (rigVersion != _rigVersion || Frames.Length == 0)
                Bind(rigVersion, timeline.Tracks);

            Array.Clear(_locals);
            RefreshSliders();

            timeline.Scatter(_trackSlots, new NativeAnimation.PoseFrames(Frames, _locals), new NativeAnimation.Ribbons(_ribbon, _alternateRibbon, Ribbons));

            _chest = fittedChest();

            if (_chest is not null)
                foreach ((string bone, Transform3D pose) in _chest)
                    Override(bone, pose);
        }

        internal void SetLocal(string bone, Transform3D pose)
        {
            if (CanOverride(bone))
                Override(bone, pose);
        }

        internal void Override(string name, Transform3D pose)
        {
            if (_indices.TryGetValue(name, out int slot))
                _locals[slot] = new NativeAnimation.LocalSlot(pose, 1);
        }

        internal Transform3D? Local(string name) => _indices.TryGetValue(name, out int slot) ? _locals[slot].Local : null;

        internal void AdjustPhoto(CharacterSkeleton rig, Span<NativeAnimation.PhotoJoint> joints)
        {
            NativeAnimation.AdjustPhoto(rig, joints, NativeAnimation.PhotoPhase.Adjust, _locals);
        }

        internal int Slot(string name) => _indices.GetValueOrDefault(name, -1);

        internal int Index(string name)
        {
            int index = Slot(name);

            return index < Frames.Length ? index : -1;
        }

        internal bool CanOverride(string name) => _chest?.ContainsKey(name) != true;

        internal void RefreshSliders()
        {
            foreach (SliderFrame binding in _sliders)
                Frames[binding.Index].Rest = binding.Slider.Transform;
        }

        internal unsafe bool UpdateView(in NativeAnimation.View view, ref CharacterConversationAnimation.ConversationState presentation, NativeAnimation.Neck* neck)
        {
            fixed (NativePlayback.BreathClock* state = &presentation.Breath)
            {
                return NativeAnimation.UpdateView(new NativeAnimation.PoseFrames(Frames, _locals), new NativeAnimation.Waist(_waist, WaistScale), view, new NativeAnimation.ViewState(state, neck));
            }
        }

        internal bool Submit(ref NativeAnimation.Submission submission)
        {
            if (_waist >= 0 && !_firstSample)
                Frames[_waist].Global = _authoredWaist;

            submission.First = _firstSample ? 1 : 0;
            bool extraJoints = NativeAnimation.Submit(ref submission, new NativeAnimation.PoseFrames(Frames, _locals), new NativeAnimation.Waist(_waist, WaistScale), ref _authoredWaist);
            _firstSample = false;

            return extraJoints;
        }

        private readonly record struct SliderFrame(int Index, AauSliderTransform Slider);
        private readonly record struct Entry(XxFrame Frame, int Parent, int Slot, bool ApplyLocal);
    }
}