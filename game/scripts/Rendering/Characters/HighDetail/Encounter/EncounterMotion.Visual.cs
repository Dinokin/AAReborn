using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using CharacterPhysics = AAReborn.Rendering.Characters.Shared.Physics.CharacterPhysics;
using TtyBody = AAReborn.Rendering.Characters.Shared.Physics.TtyBody;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed partial class EncounterMotion
{
    private const int FaceOnlyClip = -1;
    private const int FitBatchSize = 32;

    private enum PhysicsReset
    {
        Keep,
        Rebuild,
        ClearSkirt
    }

    private readonly record struct TrackTransition(Motion? Outgoing, double Elapsed, float FadeSeconds, PhysicsReset Reset);

    private readonly record struct OutfitFit(Motion Motion, bool SameMotion);

    private sealed record ClothingChange(CharacterModel.EncounterOutfit Outfit, CharacterModel.BuildResult? Body, EncounterClothing.Change? Parts)
    {
        internal CharacterModel.EncounterBinding? Binding { get; init; }
        internal Motion? Fitting { get; init; }
        internal bool PreservePhysics { get; init; }
        internal bool ReuseRig { get; init; }
        internal CharacterRig? StagedRig => Body?.Clothing?.Rig ?? Parts?.Staging?.Rig;

        internal void Discard()
        {
            Body?.Model.Free();
            Parts?.Staging?.Model.Free();
        }
    }

    private readonly record struct BoundLayer(BoundTrack[] Tracks, Transform3D[] Fits)
    {
        internal static readonly BoundLayer Empty = new([], []);
        internal int RequiredBones { get; init; }
        internal bool AnimatesSkirt { get; init; }
        internal bool AnimatesAnatomy { get; init; }
    }

    private sealed class Visual
    {
        private readonly byte[]? _card;
        private readonly AauMemberAppearance? _cardStyle;
        private readonly Action<int, CharacterFaceExpression?>? _changeFace;
        private readonly Dictionary<int, Transform3D> _fit = [];
        private CharacterModel.EncounterAnatomyAttachment? _anatomyAttachment;
        private bool _anatomyFollowsPelvis;
        private Action<float, float, double>? _animateFace;
        private NativeRig.HeadPiece[] _attachments = [];
        private Transform3D[] _baseline = [];
        private CharacterModel.EncounterBinding _binding;
        private EncounterClothing _clothing;
        private CharacterFaceExpression? _faceExpression;
        private int _fadeMatches;
        private float _fadeSeconds;
        private float _fadingFrame;
        private Motion? _fadingMotion;
        private BoundLayer _fadingTracks = BoundLayer.Empty;
        private BoundLayer _firstVariationTracks = BoundLayer.Empty;
        private Motion _fittingMotion;
        private int _neck;
        private Transform3D _neckInverse;
        private int[] _outgoingByBone = [];
        private PhysicsReset _pendingPhysicsReset;
        private CharacterSkeleton _rig = null!;
        private BoundLayer _secondVariationTracks = BoundLayer.Empty;
        private BoundLayer _tracks = BoundLayer.Empty;

        internal Visual(ParticipantModel participant, Motion motion, CharacterModel.EncounterOutfit outfit, CharacterModel.PreparedEncounterModels? prepared)
        {
            Member = participant.Member;
            Outfit = outfit;
            _fittingMotion = motion;
            _card = Member.ModelCard;
            _cardStyle = Member.ActiveAauAppearance;
            Dictionary<string, Transform3D> pose = motion.PreparePose();

            _binding = new CharacterModel.EncounterBinding(pose, BindRig, outfit, () => RelativeMotionFrame)
            {
                IncludeStrapOn = participant.IncludeStrapOn,
                Textures = participant.Textures
            };

            CharacterModel.BuildResult built = CharacterModel.Build(Member, (int)participant.Appearance.Outfit, participant.Footwear == CampusFootwearMode.Outdoor, CharacterModel.WardrobePreviewMode.ReadOnly, null, _binding, lighting: participant.Lighting, bindFaceAnimation: BindFace, preparedModels: prepared, conversation: new CharacterModel.ConversationPresentation
            {
                Detached = participant.Detached
            });

            Model = built.Model;
            DialogueModels = built.Partner;
            _clothing = built.Clothing!;
            Physics = Model.GetNode<CharacterPhysics>("CharacterPhysics");
            _changeFace = built.ChangeConversationPose;

            void BindFace(Action<float, float, double> animate)
            {
                _animateFace = animate;
            }

            void BindRig(CharacterSkeleton rig, NativeRig.BoundHead head, CharacterModel.EncounterAnatomyAttachment? anatomyAttachment)
            {
                _rig = rig;
                _neck = head.Binding.Neck;
                _neckInverse = head.Binding.InverseNeck;
                _attachments = head.Pieces;
                _anatomyAttachment = anatomyAttachment;
                _baseline = new Transform3D[rig.GetBoneCount()];
                rig.CopyPoses(_baseline);

                BindFittingCorrections(0);
            }
        }

        internal RosterMember Member { get; }
        internal Node3D Model { get; }
        internal CharacterModel.PreparedEncounterModels? DialogueModels { get; }
        internal CharacterPhysics Physics { get; }
        internal EncounterClothing.FootwearState Footwear => _clothing.CurrentFootwear;
        internal float RelativeMotionFrame { get; set; }

        internal CharacterModel.EncounterOutfit Outfit { get; private set; }

        internal CharacterModel.BloodOverlay? BloodOverlay => _binding.Blood;
        internal bool MatchesAppearance => ReferenceEquals(_card, Member.ModelCard) && ReferenceEquals(_cardStyle, Member.ActiveAauAppearance) && _binding.Textures.Matches(_card, _cardStyle);

        internal void AnimateFace(CharacterFaceExpression expression, float eyes, float mouth, double delta)
        {
            if (_faceExpression != expression)
            {
                _changeFace?.Invoke(FaceOnlyClip, expression);
                _faceExpression = expression;
            }

            _animateFace?.Invoke(eyes, mouth, delta);
        }

        internal ClothingChange? PrepareClothing(ParticipantModel participant, OutfitFit fit, CharacterModel.EncounterOutfit outfit, CharacterModel.PreparedEncounterModels? prepared)
        {
            if (!MatchesAppearance)
                return null;

            bool sameBody = Outfit.BodyVariant == outfit.BodyVariant;

            // An intro can set the lift flag even for a model without a skirt.
            if (sameBody && _clothing.Matches(outfit))
                return new ClothingChange(outfit, null, _clothing.Prepare(outfit));

            // A garment control uses the live fit. A simultaneous position and clothing change uses the incoming position's fit.
            bool refit = (!sameBody || !fit.SameMotion) && !SameFittingPose(fit.Motion);

            if (sameBody && !refit)
                return new ClothingChange(outfit, null, _clothing.Prepare(outfit));

            CharacterModel.EncounterBinding binding = _binding with
            {
                Outfit = outfit,
                Pose = refit ? fit.Motion.PreparePose() : _binding.Pose,
                BodyOnly = true,
                Refit = refit,
                Replacing = _clothing,
                PreviousMeshes = DialogueModels?.Rendered
            };

            CharacterModel.BuildResult body = CharacterModel.Build(Member, (int)participant.Appearance.Outfit, participant.Footwear == CampusFootwearMode.Outdoor, CharacterModel.WardrobePreviewMode.ReadOnly, null, binding, preparedModels: prepared ?? DialogueModels);

            EncounterClothing incoming = body.Clothing!;

            bool sameBase = incoming.BaseBoneCount == _clothing.BaseBoneCount;
            bool reuseRig = sameBase && fit.SameMotion && !refit && incoming.Rig.Skeleton.GetBoneCount() == _baseline.Length && _clothing.Rig.MatchesPrefix(incoming.Rig, _baseline.Length, false);

            if (reuseRig || (sameBase && _clothing.Rig.MatchesPrefix(incoming.Rig, incoming.BaseBoneCount, refit)))
                return new ClothingChange(outfit, body, null)
                {
                    Binding = binding,
                    Fitting = refit ? fit.Motion : _fittingMotion,
                    PreservePhysics = fit.SameMotion && !refit,
                    ReuseRig = reuseRig
                };

            body.Model.Free();

            return null;
        }

        private bool SameFittingPose(Motion motion)
        {
            if (ReferenceEquals(motion, _fittingMotion))
                return true;

            if (motion.Tracks.Length != _binding.Pose.Count)
                return false;

            foreach ((string name, Transform3D initial) in motion.PreparePose())
            {
                if (!_binding.Pose.TryGetValue(name, out Transform3D pose) || pose != initial)
                    return false;
            }

            return true;
        }

        internal void ApplyClothing(ClothingChange change, bool sameMotion)
        {
            if (change.Body is null && _clothing.Matches(change.Outfit))
            {
                Outfit = change.Outfit;

                return;
            }

            int firstNewBone = _rig.GetBoneCount();

            if (change.Body is { } body)
            {
                EncounterClothing next = body.Clothing!;

                if (!ReferenceEquals(change.Fitting, _fittingMotion) && Model.GetNodeOrNull<CharacterTongue>("TongueAttachment") is { } tongue)
                {
                    tongue.ResetExpression();
                    _faceExpression = null;
                }

                _binding = change.Binding!;
                _fittingMotion = change.Fitting!;
                _clothing.ReplaceBody(next, Physics, change.PreservePhysics, change.ReuseRig);
                Physics.Secondary.AdoptFit(body.Model.GetNode<CharacterPhysics>("CharacterPhysics").Secondary, change.PreservePhysics);
                DialogueModels?.AdoptOutfit(body.Replacement!);
                _clothing = next;
                body.Model.Free();

                if (!change.ReuseRig)
                {
                    _fit.Clear();
                    firstNewBone = 0;
                }
            }
            else
            {
                _clothing.Apply(change.Parts!, Physics);
            }

            Array.Resize(ref _baseline, _rig.GetBoneCount());

            if (firstNewBone < _baseline.Length)
            {
                _rig.CopyRests(firstNewBone, _baseline.AsSpan(firstNewBone));
                BindFittingCorrections(firstNewBone);
            }

            if (!sameMotion)
            {
                _tracks = BoundLayer.Empty;
                _firstVariationTracks = BoundLayer.Empty;
                _secondVariationTracks = BoundLayer.Empty;
            }

            Outfit = change.Outfit;
            EncounterClothing.RefreshMeshes(Model);
        }

        internal void UpdatePartTracks(Prepared prepared)
        {
            BindMainTracks(prepared.Tracks);
            _firstVariationTracks = prepared.FirstVariationTracks;
            _secondVariationTracks = prepared.SecondVariationTracks;
        }

        internal bool CanKeepTracks(MotionSet motions, ClothingChange change)
        {
            if (change.Parts is not null)
                return change.StagedRig is not { } staged || staged.Skeleton.GetBoneCount() == _baseline.Length;

            if (change.ReuseRig)
                return true;

            if (!change.PreservePhysics)
                return false;

            // Only garment bones changed. Each active layer must still resolve entirely within the verified base rig.
            CharacterRig incoming = change.StagedRig!;

            return FitsBase(motions.Main, _tracks) && FitsBase(motions.FirstVariation, _firstVariationTracks) && FitsBase(motions.SecondVariation, _secondVariationTracks);

            bool FitsBase(Motion? motion, BoundLayer layer)
            {
                if (motion is null || motion.MissingAsset)
                    return true;

                if (layer.RequiredBones > incoming.SharedBoneCount)
                    return false;

                if (layer.Tracks.Length == motion.Tracks.Length)
                    return true;

                // A previously missing track may have acquired a bone on the incoming garment.
                foreach (Track track in motion.Tracks)
                {
                    if (incoming.Find(track.Name) >= incoming.SharedBoneCount)
                        return false;
                }

                return true;
            }
        }

        internal Prepared KeepTracks(MotionSet motions, ClothingChange clothing) => new(this, motions, _tracks, _firstVariationTracks, _secondVariationTracks)
        {
            Clothing = clothing,
            Animation = Physics.Secondary.AnimatedSides
        };

        private static bool IsFittedTrack(string name) => name is CharacterModel.RibbonBone or CharacterModel.AlternateRibbonBone || name.StartsWith("a01_J_Mune", StringComparison.Ordinal) || name.StartsWith("a01_J_Chiku", StringComparison.Ordinal);

        private void BindFittingCorrections(int firstBone)
        {
            if (Member.Gender != 1)
                return;

            Span<FitRequest> requests = stackalloc FitRequest[FitBatchSize];
            var count = 0;

            foreach ((string name, Transform3D unscaled) in _binding.Pose)
            {
                if (!IsFittedTrack(name))
                    continue;

                int bone = _rig.FindBone(name);

                if (bone < firstBone)
                    continue;

                requests[count++] = new FitRequest(bone, unscaled, _baseline[bone]);

                if (count == requests.Length)
                {
                    ApplyFits(requests, null);
                    count = 0;
                }
            }

            if (count > 0)
                ApplyFits(requests[..count], null);
        }

        private unsafe void ApplyFits(Span<FitRequest> requests, List<Transform3D>? corrections, ulong staged = 0)
        {
            fixed (FitRequest* start = requests)
            {
                Runtime->Fit(start, requests.Length, staged);
            }

            foreach (ref readonly FitRequest request in requests)
            {
                if (corrections is null)
                    _fit[request.Index] = request.Baseline;
                else
                    corrections[request.Index] = request.Baseline;
            }
        }

        internal BoundLayer Bind(Motion motion, ClothingChange? clothing, AnimationSides animatedChest)
        {
            if (motion.MissingAsset)
                return BoundLayer.Empty;

            CharacterRig? stagedRig = clothing?.StagedRig;
            CharacterRig rig = stagedRig ?? _clothing.Rig;
            BoundTrack[] bound = GC.AllocateUninitializedArray<BoundTrack>(motion.Tracks.Length);
            var boundCount = 0;
            var requiredBones = 0;
            List<Transform3D>? corrections = null;
            Span<FitRequest> requests = stagedRig is not null && Member.Gender == 1 ? stackalloc FitRequest[FitBatchSize] : [];
            var count = 0;
            var animatesSkirt = false;
            var animatesAnatomy = false;

            foreach (Track track in motion.Tracks)
            {
                int bone = rig.Find(track.Name);

                if (bone < 0)
                    continue;

                Transform3D fit = default;
                bool fitted = stagedRig is null && _fit.TryGetValue(bone, out fit);
                bool staged = !requests.IsEmpty && IsFittedTrack(track.Name);

                // The regular-build middle key is the animated bone itself. Fitting it here would apply size twice.
                if ((fitted || staged) && animatedChest != AnimationSides.None && TtyBody.IsAnimatedChestBone(track.Name, animatedChest))
                {
                    fitted = false;
                }
                else if (staged && (clothing?.Binding ?? _binding).Pose.TryGetValue(track.Name, out Transform3D unscaled))
                {
                    requests[count++] = new FitRequest(corrections?.Count ?? 0, unscaled, default, bone);
                    fitted = true;
                }

                if (fitted)
                    (corrections ??= []).Add(fit);

                animatesSkirt = animatesSkirt || track.Name.Contains("a01_J_SK_", StringComparison.Ordinal);
                animatesAnatomy |= bone == _anatomyAttachment?.Bone;
                requiredBones = Math.Max(requiredBones, bone + 1);
                bound[boundCount++] = new BoundTrack(track.Keys, bone, 0, fitted ? corrections!.Count : 0);

                if (count == FitBatchSize)
                {
                    ApplyFits(requests, corrections, stagedRig!.Skeleton.Handle);
                    count = 0;
                }
            }

            if (count > 0)
                ApplyFits(requests[..count], corrections, stagedRig!.Skeleton.Handle);

            if (_neck < 0 || boundCount == 0)
            {
                var rigMismatchMessage = $"Encounter animation '{motion.Member}' does not match its character rig.";

                throw new InvalidDataException(rigMismatchMessage);
            }

            Array.Resize(ref bound, boundCount);

            return new BoundLayer(bound, corrections?.ToArray() ?? [])
            {
                RequiredBones = requiredBones,
                AnimatesSkirt = animatesSkirt,
                AnimatesAnatomy = animatesAnatomy
            };
        }

        internal unsafe void SetTracks(BoundLayer tracks, BoundLayer firstVariationTracks, BoundLayer secondVariationTracks, TrackTransition transition)
        {
            _fadingTracks = transition.FadeSeconds > 0 ? _tracks : BoundLayer.Empty;
            _fadingMotion = transition.FadeSeconds > 0 ? transition.Outgoing : null;
            _fadingFrame = _fadingMotion?.Frame(transition.Elapsed) ?? 0;

            _fadeSeconds = transition.FadeSeconds;

            fixed (Transform3D* baseline = _baseline)
            {
                fixed (BoundTrack* main = _tracks.Tracks, first = _firstVariationTracks.Tracks, second = _secondVariationTracks.Tracks)
                {
                    Bindings* layers = stackalloc Bindings[]
                    {
                        new((nint)main, _tracks.Tracks.Length),
                        new((nint)first, _firstVariationTracks.Tracks.Length),
                        new((nint)second, _secondVariationTracks.Tracks.Length)
                    };

                    Runtime->ResetTracks(new Baseline(_rig.Handle, (nint)baseline, _baseline.Length), layers, 3);
                }
            }

            BindMainTracks(tracks);

            if (Physics.Cloth is { } cloth)
                cloth.Authored = tracks.AnimatesSkirt;

            _firstVariationTracks = firstVariationTracks;
            _secondVariationTracks = secondVariationTracks;
            _anatomyFollowsPelvis = _anatomyAttachment is not null && !tracks.AnimatesAnatomy;

            if (transition.Reset != PhysicsReset.Keep)
                _pendingPhysicsReset = transition.Reset;
        }

        private unsafe void BindMainTracks(BoundLayer tracks)
        {
            _tracks = tracks;

            if (_fadingMotion is null || _fadingTracks.Tracks.Length == 0)
            {
                _fadeMatches = 0;

                return;
            }

            if (_outgoingByBone.Length < _baseline.Length)
                _outgoingByBone = GC.AllocateUninitializedArray<int>(_baseline.Length);

            fixed (BoundTrack* previous = _fadingTracks.Tracks, current = tracks.Tracks)
            {
                fixed (int* map = _outgoingByBone)
                {
                    _fadeMatches = Runtime->BindFade(new Bindings((nint)previous, _fadingTracks.Tracks.Length), new Bindings((nint)current, tracks.Tracks.Length), map, _outgoingByBone.Length);
                }
            }
        }

        internal bool ReachedEnd(double elapsed, Motion motion) => (_fadingMotion is null || elapsed >= _fadeSeconds) && RelativeMotionFrame >= motion.EndFrame - motion.MouthMotionOrigin;

        internal void Sample(MotionSet motions, Playback timing)
        {
            bool resetPhysics = _pendingPhysicsReset != PhysicsReset.Keep && (_fadingTracks.Tracks.Length == 0 || timing.Elapsed >= _fadeSeconds);

            if (resetPhysics && Model.IsInsideTree())
                RebuildPose(motions, timing);
            else
                ApplyPose(motions, timing, resetPhysics);

            if (resetPhysics)
                _pendingPhysicsReset = PhysicsReset.Keep;
        }

        private void RebuildPose(MotionSet motions, Playback timing)
        {
            Physics.RebuildForPose(Apply);

            void Apply()
            {
                ApplyPose(motions, timing, true);
            }
        }

        private unsafe void ApplyPose(MotionSet motions, Playback timing, bool resetPhysics)
        {
            PoseRequest request;

            fixed (Transform3D* mainFits = _tracks.Fits, firstFits = _firstVariationTracks.Fits, secondFits = _secondVariationTracks.Fits, outgoingFits = _fadingTracks.Fits)
            {
                fixed (BoundTrack* main = _tracks.Tracks, first = _firstVariationTracks.Tracks, second = _secondVariationTracks.Tracks, outgoing = _fadingTracks.Tracks)
                {
                    fixed (NativeAnimation.TransformKeyframe* mainKeys = motions.Main.Keys, firstKeys = motions.FirstVariation?.Keys, secondKeys = motions.SecondVariation?.Keys, outgoingKeys = _fadingMotion?.Keys)
                    {
                        fixed (int* map = _outgoingByBone)
                        {
                            fixed (NativeRig.HeadPiece* pieces = _attachments)
                            {
                                CharacterModel.EncounterAnatomyAttachment anatomy = _anatomyAttachment.GetValueOrDefault();

                                request = new PoseRequest
                                {
                                    Rig = _rig.Handle,
                                    Timing = timing,
                                    Main = new Layer((nint)main, (nint)mainKeys, _tracks.Tracks.Length, (nint)mainFits),
                                    First = new Layer((nint)first, (nint)firstKeys, _firstVariationTracks.Tracks.Length, (nint)firstFits),
                                    Second = new Layer((nint)second, (nint)secondKeys, _secondVariationTracks.Tracks.Length, (nint)secondFits),
                                    Outgoing = new FadeSource((nint)outgoing, (nint)outgoingKeys, _fadeMatches, (nint)outgoingFits),
                                    OutgoingByBone = map,
                                    MapSize = _outgoingByBone.Length,
                                    Previous = _fadingMotion?.Window ?? default,
                                    FadeStart = _fadingFrame,
                                    FadeSeconds = _fadeSeconds,
                                    MouthOrigin = motions.Main.MouthMotionOrigin,
                                    Reset = resetPhysics ? 1 : 0,
                                    Neck = _neck,
                                    NeckInverse = _neckInverse,
                                    Anatomy = _anatomyFollowsPelvis ? anatomy.Bone : -1,
                                    Pelvis = anatomy.Pelvis,
                                    FromPelvis = anatomy.FromPelvis,
                                    Head = pieces,
                                    PieceCount = _attachments.Length
                                };

                                if (Runtime->Apply(&request) == 0)
                                    throw new InvalidOperationException("Encounter animation rig is unavailable.");
                            }
                        }
                    }
                }
            }

            RelativeMotionFrame = request.RelativeFrame;
        }
    }
}