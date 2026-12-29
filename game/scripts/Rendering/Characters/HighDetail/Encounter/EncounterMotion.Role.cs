using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using LoopClock = AAReborn.Rendering.Characters.Shared.Native.NativePlayback.LoopClock;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed partial class EncounterMotion
{
    private sealed class Role : IDisposable
    {
        private readonly Dictionary<int, Prepared> _loopBindings = [];
        private readonly ParticipantModel _participant;
        private bool _bloodVisible;
        private bool _bodyRequested;
        private LoopClock _clock;
        private double _elapsed;
        private bool _encounterAccessoryVisible;
        private int _footwearMode;
        private MotionSet _motions = null!;
        private OuterwearMode _outerwearMode;
        private CharacterModel.PreparingCharacter? _preparation;
        private int _preparationGeneration;
        private CancellationTokenSource? _preparationStop;
        private int _preparingVariant;
        private Variation _variation;
        private Visual _visual = null!;

        internal Role(ParticipantModel participant, Motion motion, CharacterModel.EncounterOutfit outfit, CharacterModel.PreparedEncounterModels? prepared)
        {
            _participant = participant;

            _footwearMode = (int)(outfit.BodyVariant == (int)ClothingPreviewState.Naked
                ? FootwearMode.RemoveSocks
                : participant.Footwear switch
                {
                    CampusFootwearMode.Indoor or CampusFootwearMode.Outdoor => FootwearMode.Default,
                    CampusFootwearMode.SocksOnly => FootwearMode.KeepSocks,
                    CampusFootwearMode.Barefoot => FootwearMode.RemoveSocks,
                    _ => throw new ArgumentOutOfRangeException(nameof(participant))
                });

            _outerwearMode = (ClothingPreviewState)outfit.BodyVariant switch
            {
                ClothingPreviewState.Naked => OuterwearMode.Naked,
                ClothingPreviewState.Dressed or ClothingPreviewState.PartlyUndressed => OuterwearMode.Dressed,
                ClothingPreviewState.Underwear or ClothingPreviewState.ReducedUnderwear => OuterwearMode.FirstUnderwear,
                _ => throw new ArgumentOutOfRangeException(nameof(outfit))
            };

            Model = new Node3D
            {
                Name = "EncounterParticipant"
            };

            try
            {
                var motions = new MotionSet(motion);
                Prepared initialPreparedMotion = Prepare(motions, outfit, prepared);
                Commit(initialPreparedMotion);

                if (participant.Detached)
                    _participant = participant with
                    {
                        Detached = false
                    };
            }
            catch
            {
                Model.Free();

                throw;
            }
        }

        internal bool MatchesAppearance => _visual.MatchesAppearance;

        internal RoleTick Tick => new(_clock, _motions.Main.Duration, _motions.Main.Cycles);

        internal LoopClock Clock
        {
            set => _clock = value;
        }

        internal bool ActionBoundary { get; private set; }
        internal bool SoundBoundary { get; private set; }
        internal bool SlapBoundary { get; private set; }
        internal bool RestoreMouthLiquidOnReload { get; set; }

        internal RosterMember Member => _participant.Member;
        internal Node3D Model { get; }

        internal CharacterModel.PreparedEncounterModels? DialogueModels => _visual.DialogueModels;
        internal CharacterModel.EncounterOutfit Outfit => _visual.Outfit;
        internal int HalfDressVariant => Outfit.BodyVariant is (int)ClothingPreviewState.Dressed or (int)ClothingPreviewState.Underwear ? Outfit.BodyVariant + 1 : Outfit.BodyVariant;
        internal NativeCharacter? Simulation => _visual.Physics.Secondary.Runtime;
        internal LoopSequence? ActiveLoop { get; private set; }

        internal bool HasSkirt => _visual.Model.GetMeta("encounter_skirt_available", false).AsBool();
        internal bool DisplayVisible => Model.IsVisibleInTree() && _visual.Model.Visible;
        internal int WardrobeStyle => MemberOutfit().Style;
        internal int Slot => _motions.Main.Slot;
        internal bool ReachedClipEnd => _visual.ReachedEnd(_elapsed, _motions.Main);

        internal bool HasRecoveryVariations => _motions.FirstVariation is { } firstVariation && firstVariation.EndFrame > firstVariation.StartFrame && _motions.SecondVariation is { } secondVariation && secondVariation.EndFrame > secondVariation.StartFrame;

        internal bool IncludesStrapOn => _participant.IncludeStrapOn;

        private bool PreparationCurrent => _preparationGeneration == Assets.Instance.ClassCacheGeneration && _visual.MatchesAppearance;

        internal bool WaitingForBody => _bodyRequested && _preparation is { ReadyModels: null, Completion.IsCompleted: false } && PreparationCurrent;

        public void Dispose()
        {
            Model.Free();
        }

        internal void AttachLiquid()
        {
            Member.Liquid.Attach(_visual.Model);
        }

        internal void AnimateFace(CharacterFaceExpression expression, float eyes, float mouth, double delta)
        {
            _visual.AnimateFace(expression, eyes, mouth, delta);
        }

        internal float VariationDuration(bool useSecondVariation)
        {
            Motion motion = useSecondVariation ? _motions.SecondVariation! : _motions.FirstVariation!;

            return motion.Duration;
        }

        internal float VariationFrame(double elapsed, bool useSecondVariation)
        {
            Motion motion = useSecondVariation ? _motions.SecondVariation! : _motions.FirstVariation!;

            return motion.Frame(elapsed);
        }

        internal void ResetLoopSequence(LoopSequence? sequence)
        {
            _loopBindings.Clear();
            ActiveLoop = sequence;
            _clock = default;
            ActionBoundary = false;
            SoundBoundary = false;
            SlapBoundary = false;
            _variation = default;
        }

        internal void SampleCurrent(double elapsed, bool advanceClock)
        {
            AdvanceSequence(elapsed, advanceClock);
            double clipElapsedSeconds = ActiveLoop is null ? elapsed : _clock.Elapsed;
            ApplySample(clipElapsedSeconds, _variation, _motions);
        }

        internal void SampleLoop(double elapsed, float variation, float axis, float? variationFrame = null)
        {
            if (ActiveLoop is not null)
                AdvanceSequence(elapsed, false);

            ApplySample(ActiveLoop is null ? elapsed : _clock.Elapsed, new Variation(variation, axis, variationFrame), _motions);
        }

        private unsafe void AdvanceSequence(double elapsed, bool advanceClock)
        {
            ActionBoundary = false;
            SoundBoundary = false;
            SlapBoundary = false;

            if (ActiveLoop is null)
                return;

            Motion main = _motions.Main;

            if (advanceClock)
                Runtime->Advance(ref _clock, main.Window, elapsed);

            ActionBoundary = _clock.Boundary != 0 && main.Slot == ActiveLoop.VoiceSlot;
            SlapBoundary = ActionBoundary;
            SoundBoundary = _clock.Boundary != 0 && main.Slot == ActiveLoop.Initial.Slot;

            if (_clock.Overrun > 0 && main.NextSlot is { } nextClipSlot && ActiveLoop.Clips.TryGetValue(nextClipSlot, out MotionSet? following))
            {
                ActionBoundary = main.Slot == ActiveLoop.VoiceSlot || following.Main.Slot == ActiveLoop.VoiceSlot;
                SoundBoundary = following.Main.Slot == ActiveLoop.Initial.Slot;
                SlapBoundary = following.Main.Slot == ActiveLoop.VoiceSlot;
                // 6010F0 -> 600FF0 changes the clip on the existing model and preserves its physics bodies.
                SwitchClip(following);
                _clock.Elapsed = _clock.Overrun;
                _clock.Overrun = 0;
            }
        }

        private void SwitchClip(MotionSet following)
        {
            // Only loop advances have no fade. Position changes need separate outgoing cursors.
            if (!_loopBindings.TryGetValue(following.Main.Slot, out Prepared? prepared) || prepared.Animation != _visual.Physics.Secondary.AnimatedSides)
            {
                prepared = Prepare(following, Outfit);
                _loopBindings[following.Main.Slot] = prepared;
            }

            Commit(prepared, reset: PhysicsReset.Keep);
        }

        internal void PreloadOutfit(bool intro = false)
        {
            // Position selection can promote the current body before the outfit button becomes available.
            int halfDress = HalfDressVariant;

            CharacterModel.EncounterOutfit next = intro && Member.Gender == 1 && halfDress != Outfit.BodyVariant
                ? Outfit with
                {
                    BodyVariant = halfDress
                }
                : NextOutfit().Outfit;

            if (next.BodyVariant == Outfit.BodyVariant)
                CancelPreparation();
            else
                PrepareBody(next, false);
        }

        internal bool PrepareBody(CharacterModel.EncounterOutfit outfit, bool requested = true)
        {
            if (Outfit.BodyVariant == outfit.BodyVariant)
                return true;

            if (_preparation is not null)
            {
                if (_preparingVariant == outfit.BodyVariant && PreparationCurrent)
                {
                    _bodyRequested = requested;

                    return _preparation.ReadyModels is not null || _preparation.Completion.IsCompleted;
                }

                CancelPreparation();
            }

            if (!_visual.MatchesAppearance)
                return true;

            var request = new CharacterModel.EncounterModelRequest(Member, Member.ActiveAauAppearance, _participant.Appearance.Outfit, outfit.BodyVariant)
            {
                Replacement = outfit,
                Blood = _visual.BloodOverlay,
                Outdoor = _participant.Footwear == CampusFootwearMode.Outdoor
            };

            _preparationGeneration = Assets.Instance.ClassCacheGeneration;
            _preparingVariant = outfit.BodyVariant;
            _bodyRequested = requested;
            _preparationStop = new CancellationTokenSource();
            _preparation = new CharacterModel.PreparingCharacter(Assets.Instance, request.WithPartner(DialogueModels), _preparationStop.Token, true);

            return false;
        }

        internal void CancelPreparation()
        {
            _bodyRequested = false;
            _preparationStop?.Cancel();
            _preparation?.ReleaseUnclaimedBuffers();
            _preparation = null;
            _preparationStop?.Dispose();
            _preparationStop = null;
        }

        internal Prepared Prepare(MotionSet motions, CharacterModel.EncounterOutfit outfit, CharacterModel.PreparedEncounterModels? prepared = null, BodyAnimation? animation = null)
        {
            // Rebuilding clothing midway through a chained cycle must retain
            // the position's original fitting anchor, rather than refitting the
            // body against whichever half happens to be active at that instant.
            Motion fitting = motions.Sequence?.Initial ?? motions.Main;
            bool sameMotion = ReferenceEquals(_motions, motions);

            if (_visual is { } existing)
            {
                if (existing.Outfit == outfit)
                    return Bind(existing, null);

                if (_preparation is not null && existing.Outfit.BodyVariant != outfit.BodyVariant)
                {
                    if (PreparationCurrent)
                        prepared = _preparation.TakeReadyModels();

                    CancelPreparation();
                }

                if (existing.PrepareClothing(_participant, new OutfitFit(fitting, sameMotion), outfit, prepared) is { } clothing)
                    try
                    {
                        return Bind(existing, clothing);
                    }
                    catch
                    {
                        clothing.Discard();

                        throw;
                    }
            }

            var visual = new Visual(_participant, fitting, outfit, prepared);

            try
            {
                return Bind(visual, null);
            }
            catch
            {
                visual.Model.Free();

                throw;
            }

            Prepared Bind(Visual visual, ClothingChange? clothing)
            {
                if (sameMotion && !animation.HasValue && clothing is not null && visual.CanKeepTracks(motions, clothing))
                    return visual.KeepTracks(motions, clothing);

                BodyAnimation sides = animation ?? _visual?.Physics.Secondary.AnimatedSides ?? default;
                BoundLayer mainTracks = visual.Bind(motions.Main, clothing, sides.Chest);
                BoundLayer firstVariationTracks = motions.FirstVariation is { } firstVariation ? visual.Bind(firstVariation, clothing, sides.Chest) : BoundLayer.Empty;
                BoundLayer secondVariationTracks = motions.SecondVariation is { } secondVariation ? visual.Bind(secondVariation, clothing, sides.Chest) : BoundLayer.Empty;

                return new Prepared(visual, motions, mainTracks, firstVariationTracks, secondVariationTracks)
                {
                    Clothing = clothing,
                    Animation = sides
                };
            }
        }

        private bool RequiresNativeModelLoad(CharacterModel.EncounterOutfit outfit) => _visual is null || _visual.Outfit.BodyVariant != outfit.BodyVariant;

        internal void Commit(Prepared prepared, float fadeSeconds = 0, PhysicsReset reset = PhysicsReset.Rebuild)
        {
            bool replacingVisual = _visual != prepared.Visual;
            bool changingClothing = replacingVisual || prepared.Clothing is not null;
            bool sameMotion = prepared.Clothing?.Parts is not null && ReferenceEquals(_motions, prepared.Motions);
            bool reuseRig = prepared.Clothing is { ReuseRig: true } && prepared.Animation == _visual.Physics.Secondary.AnimatedSides;

            if (changingClothing && !reuseRig)
                _loopBindings.Clear();

            if (changingClothing && RequiresNativeModelLoad(prepared.Clothing?.Outfit ?? prepared.Visual.Outfit))
            {
                ResetLighting();
                _bloodVisible = false;

                if (prepared.Clothing is not null && Member.Gender == 1)
                    CharacterModel.SetMouthLiquidVisible(prepared.Visual.Model, Member.ModuleVisuals.Override(ModuleFacePart.MouthLiquid) == true);
            }

            if (replacingVisual)
            {
                if (_visual is { } prior)
                {
                    Model.RemoveChild(prior.Model);
                    prior.Model.Free();
                }

                _visual = prepared.Visual;
                // Godot renames the second model in a shared dialogue viewport. Encounter effects look it up by name.
                _visual.Model.Name = nameof(CharacterModel);
                Model.AddChild(_visual.Model);
            }
            else if (prepared.Clothing is { } change)
            {
                _visual.ApplyClothing(change, sameMotion || reuseRig);
            }

            _visual.Physics.Secondary.AnimatedSides = prepared.Animation;

            if (changingClothing && Member.Gender == 1 && RestoreMouthLiquidOnReload)
                ShowMouthLiquid();

            CharacterBodyVisibility.SetBloodVisible(_visual.Model, _bloodVisible);

            if (changingClothing && _encounterAccessoryVisible)
                CharacterModel.SetEncounterAccessoryVisible(_visual.Model, Member.Gender == 0, true);

            if (reuseRig)
            {
                Model.SetMeta("native_encounter_body_variant", Outfit.BodyVariant);

                return;
            }

            if (sameMotion)
            {
                _visual.UpdatePartTracks(prepared);

                return;
            }

            Motion? outgoing = _motions?.Main;
            _motions = prepared.Motions;

            if (prepared.Clothing is { PreservePhysics: true })
                reset = PhysicsReset.Keep;
            else if (changingClothing && reset == PhysicsReset.Keep)
                reset = PhysicsReset.Rebuild;

            _visual.SetTracks(prepared.Tracks, prepared.FirstVariationTracks, prepared.SecondVariationTracks, new TrackTransition(outgoing, _elapsed, fadeSeconds, reset));
            Model.SetMeta("native_encounter_member", _motions.Main.Member);
            Model.SetMeta("native_encounter_slot", _motions.Main.Slot);
            Model.SetMeta("native_encounter_body_variant", Outfit.BodyVariant);
        }

        internal void ShowBlood()
        {
            _bloodVisible = true;
            CharacterBodyVisibility.SetBloodVisible(_visual.Model, true);
        }

        internal void ShowMouthLiquid()
        {
            Member.ModuleVisuals.Observe(ModuleFacePart.MouthLiquid, true);
            CharacterModel.SetMouthLiquidVisible(_visual.Model, Member.ModuleVisuals.Override(ModuleFacePart.MouthLiquid) != false);
        }

        internal void SetEncounterAccessory(bool enabled)
        {
            if (_encounterAccessoryVisible == enabled)
                return;

            _encounterAccessoryVisible = enabled;
            CharacterModel.SetEncounterAccessoryVisible(_visual.Model, Member.Gender == 0, enabled);
        }

        internal void ChangeOutfit(CharacterModel.EncounterOutfit outfit)
        {
            if (outfit == Outfit)
                return;

            Prepared outfitPreparedMotion = Prepare(_motions, outfit);
            Commit(outfitPreparedMotion);
            ApplySample(_elapsed, _variation, _motions);
        }

        internal void ResetLighting()
        {
            _participant.Lighting?.Actor.Reset();
        }

        internal void CycleFootwear()
        {
            EncounterClothing.FootwearState current = _visual.Footwear;
            int nextFootwearMode = _footwearMode;

            while ((nextFootwearMode = (nextFootwearMode + 1) % FootwearModeCount) != (int)FootwearMode.Default)
            {
                bool changesFootwear = (FootwearMode)nextFootwearMode switch
                {
                    FootwearMode.Default => current.SocksChanged || current.Shoes,
                    FootwearMode.KeepSocks => current.Shoes,
                    FootwearMode.RemoveSocks => current.Socks || current.Shoes,
                    FootwearMode.RestoreSocks => current.SocksChanged || current.Shoes,
                    _ => throw new ArgumentOutOfRangeException(nameof(nextFootwearMode))
                };

                if (changesFootwear)
                    break;
            }

            CharacterModel.EncounterOutfit footwearOutfit = Outfit with
            {
                CampusBarefoot = (FootwearMode)nextFootwearMode == FootwearMode.KeepSocks && Outfit.CampusBarefoot,
                Socks = (FootwearMode)nextFootwearMode switch
                {
                    FootwearMode.Default => null,
                    FootwearMode.KeepSocks => Outfit.Socks,
                    FootwearMode.RemoveSocks => 0,
                    FootwearMode.RestoreSocks => null,
                    _ => null
                },
                Shoes = nextFootwearMode == (int)FootwearMode.Default ? null : 0
            };

            ChangeOutfit(footwearOutfit);
            _footwearMode = nextFootwearMode;
        }

        private WardrobeOutfit MemberOutfit() => _participant.Appearance.ReadOutfit(Member);

        internal OutfitStep NextOutfit()
        {
            // The male display button may have changed this actor's clothing before a role swap.
            OuterwearMode currentOuterwearMode = Member.Gender == 0
                ? (ClothingPreviewState)Outfit.BodyVariant switch
                {
                    ClothingPreviewState.Naked => OuterwearMode.Naked,
                    ClothingPreviewState.Dressed or ClothingPreviewState.PartlyUndressed => OuterwearMode.Dressed,
                    ClothingPreviewState.Underwear or ClothingPreviewState.ReducedUnderwear => _outerwearMode,
                    _ => throw new ArgumentOutOfRangeException(nameof(Outfit))
                }
                : _outerwearMode;

            var nextOuterwearMode = (OuterwearMode)(((int)currentOuterwearMode + 1) % OuterwearModeCount);

            if (nextOuterwearMode is OuterwearMode.FirstUnderwear or OuterwearMode.SecondUnderwear && MemberOutfit().UnderwearFlag == 0)
                nextOuterwearMode = (OuterwearMode)(((int)nextOuterwearMode + 1) % OuterwearModeCount);

            bool usesReducedBodyVariant = Outfit.BodyVariant is (int)ClothingPreviewState.PartlyUndressed or (int)ClothingPreviewState.ReducedUnderwear;

            CharacterModel.EncounterOutfit outerwearOutfit = Outfit with
            {
                BodyVariant = nextOuterwearMode switch
                {
                    OuterwearMode.Dressed => usesReducedBodyVariant ? (int)ClothingPreviewState.PartlyUndressed : (int)ClothingPreviewState.Dressed,
                    OuterwearMode.Naked => (int)ClothingPreviewState.Naked,
                    OuterwearMode.FirstUnderwear or OuterwearMode.SecondUnderwear => usesReducedBodyVariant ? (int)ClothingPreviewState.ReducedUnderwear : (int)ClothingPreviewState.Underwear,
                    _ => throw new ArgumentOutOfRangeException(nameof(nextOuterwearMode))
                },
                HideSkirt = nextOuterwearMode != OuterwearMode.Dressed,
                CampusBarefoot = false,
                Socks = nextOuterwearMode == OuterwearMode.Naked ? 0 : null,
                Shoes = nextOuterwearMode != OuterwearMode.Dressed ? 0 : null
            };

            return new OutfitStep(outerwearOutfit, nextOuterwearMode);
        }

        internal void CycleOutfit(OutfitStep step)
        {
            ChangeOutfit(step.Outfit);
            _outerwearMode = step.Mode;
        }

        internal void ApplyDisplay(bool visible, Color? color)
        {
            _visual.Model.Visible = visible;
            EncounterSimpleBody.Apply(_visual.Model, color);
        }

        internal void SampleMatching(Role primary)
        {
            // 601C80 advances the S clip once and samples both rigs at its absolute frame.
            if (Slot != primary.Slot && ActiveLoop is { } sequence && sequence.Clips.TryGetValue(primary.Slot, out MotionSet? following))
                SwitchClip(following);

            ApplySample(primary._elapsed, primary._variation, primary._motions);
        }

        private void ApplySample(double elapsed, Variation variation, MotionSet timing)
        {
            _elapsed = elapsed;
            _variation = variation;
            var playback = new Playback(elapsed, timing.Main.Window, timing.FirstVariation?.Window ?? default, timing.SecondVariation?.Window ?? default, variation.Weight, variation.Axis, variation.Frame ?? -1);
            _visual.Sample(_motions, playback);
        }

        internal readonly record struct OutfitStep(CharacterModel.EncounterOutfit Outfit, OuterwearMode Mode);

        private readonly record struct Variation(float Weight, float Axis, float? Frame);
    }

    private sealed record Prepared(Visual Visual, MotionSet Motions, BoundLayer Tracks, BoundLayer FirstVariationTracks, BoundLayer SecondVariationTracks)
    {
        internal ClothingChange? Clothing { get; init; }
        internal required BodyAnimation Animation { get; init; }

        internal void Discard()
        {
            if (Clothing is not null)
                Clothing.Discard();
            else if (Visual.Model.GetParent() is null)
                Visual.Model.Free();
        }
    }
}