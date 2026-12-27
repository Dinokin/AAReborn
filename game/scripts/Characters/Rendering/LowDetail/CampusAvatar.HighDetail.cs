using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Characters.Rendering.LowDetail;

public partial class CampusAvatar
{
    private readonly List<Node3D> _originalMeshes = [];
    private CampusModel? _campusModel;
    private bool _campusModelUnavailable;
    private float _height;
    private RosterMember _member = null!;
    private bool _originalUnavailable;

    private CharacterAppearanceState? _pendingWardrobe;
    private int _variant;

    internal CharacterModel.PreparedEncounterModels? ConversationModel => LoadingModel ? null : _campusModel?.Sources;
    internal NativeCharacter.WindTarget CampusWindTarget => _campusModel!.Physics.WindTarget;
    internal bool PreparingWardrobe => _pendingWardrobe.HasValue;

    internal bool LoadingModel { get; set; }
    internal bool NeedsCampusModel => PreparingWardrobe || (_campusModel is null && !_campusModelUnavailable);
    internal bool PreparingCampusModel => NeedsCampusModel || _campusModel?.WarmingGarment == true;
    internal bool UsesOriginal { get; private set; } = true;

    internal bool NeedsOriginal => !UsesOriginal && !_originalUnavailable;

    internal CharacterAppearanceState RequestedAppearance => _pendingWardrobe ?? Appearance;

    internal bool UpdateCampusModel(CharacterLightingBinding? lighting, bool paused, ReadOnlySpan<Plane> frustum)
    {
        if (UsesOriginal)
        {
            if (lighting is not null)
                ReleaseOriginal();

            return false;
        }

        if (_campusModel is null)
            return false;

        if (ActorVisible && lighting is not null && !ReferenceEquals(_campusModel.Lighting.Binding, lighting))
            _campusModel.Lighting.Configure(lighting);

        if (!ActorVisible || paused || !_campusModel.UpdateVisibility(this, frustum))
        {
            _campusModel.Suspend();

            return false;
        }

        _campusModel.Activate(this);

        return true;
    }

    internal void SetCampusPhysics(bool enabled)
    {
        if (_campusModel is not null)
            _campusModel.Physics.SimulationEnabled = enabled;
    }

    internal void PrepareCampusHair()
    {
        _campusModel?.PrepareHair();
    }

    internal ModelRequest CaptureModel(CharacterModel.CampusResources? resources, CharacterLightingBinding? lighting) => new(_member, RequestedAppearance with
    {
        Style = Appearance.ResolveStyle(_member),
        UseStoredStyle = true
    }, _footwear, _outdoorShoePalette)
    {
        Resources = resources,
        Lighting = lighting
    };

    internal CharacterModel.PreparedClothing PrepareWardrobe(ModelRequest request)
    {
        using var assets = new Assets.CharacterAssetContext(request.Member);

        return _campusModel!.PrepareBody(request);
    }

    internal void InstallWardrobe(ModelRequest request, CharacterModel.PreparedClothing? prepared)
    {
        using (prepared)
        {
            if (_pendingWardrobe is not { } appearance)
                return;

            // A newer request can return to the current body while the worker is busy.
            if (appearance.Clothing == Appearance.Clothing)
            {
                TryApplyAppearance(appearance);

                return;
            }

            if (appearance.Clothing != request.Appearance.Clothing || appearance.Skirt != request.Appearance.Skirt)
                return;

            _pendingWardrobe = null;

            if (prepared is null || !_campusModel!.TryChangeClothing(this, appearance, prepared))
                return;

            Appearance = appearance;
            SetMeta("clothing_state", (int)appearance.Clothing);
        }
    }

    internal void InstallCampusModel(LoadedModel? prepared)
    {
        if (prepared is null)
        {
            _campusModelUnavailable = true;

            return;
        }

        try
        {
            _campusModel = new CampusModel(this, prepared);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or ArgumentException or NotSupportedException)
        {
            _campusModelUnavailable = true;

            return;
        }

        AddChild(_campusModel.Model);
        MountBag(prepared.Built.MotionRig!.Body);
        _campusModel.PrepareRendering(this);
        _head.GetParent<CharacterSkeleton>().Show();
    }

    private void MountBag(CharacterSkeleton rig)
    {
        const string chest = "a01_J_Spin_020";

        foreach (Node3D bag in _bagMeshes)
        {
            if (bag is not CharacterMount mount)
                continue;

            CharacterSkeleton previousRig = mount.GetParent<CharacterSkeleton>();

            if (previousRig == rig)
                continue;

            Transform3D offset = Transform3D.Identity;

            if (!UsesOriginal)
            {
                // Preserve the item's authored placement across rigs, even when switching mid-animation.
                Transform3D placement = previousRig.RestOffset(previousRig.FindBone(BagFrame), Transform3D.Identity);
                offset = rig.RestOffset(rig.FindBone(chest), Transform3D.Identity).AffineInverse() * placement;
            }

            mount.BoneName = UsesOriginal ? BagFrame : chest;
            mount.GetChild<Node3D>(0).Transform = offset;
            mount.Reparent(rig, false);
        }
    }

    internal static void AnimateCampusModels(ReadOnlySpan<CampusAvatar> actors, Span<CampusMotion.FrameRequest> motions, bool corrected, double delta)
    {
        Span<NativeCampusDetail.Frame> frames = stackalloc NativeCampusDetail.Frame[actors.Length];
        // Reuse the completed clock batch for actors that need a source pose.
        var sourceCount = 0;

        for (var i = 0; i < actors.Length; i++)
        {
            CampusAvatar actor = actors[i];
            frames[i] = actor._campusModel!.Prepare(actor, corrected, delta);

            if (frames[i].Current.Bytes == 0)
                motions[sourceCount++] = actor._bodyMotion with
                {
                    HeadNode = 0
                };
        }

        CampusMotion.SamplePoses(motions[..sourceCount]);
        NativeCampusDetail.Submit(frames);

        for (var i = 0; i < actors.Length; i++)
            actors[i]._campusModel!.Publish(frames[i]);
    }

    private void ReleaseOriginal()
    {
        foreach (Node3D mesh in _originalMeshes)
            mesh.Free();

        _originalMeshes.Clear();
        _outfitFootwear = null!;
        _hairPhysics.Clear();
        _eyeMeshes.Clear();
        _hairBindings = [];
        _bodyMotion = _motion.Request(_animationRate, _headBinding, []);

        for (int index = _head.GetChildCount() - 1; index >= 0; index--)
            _head.GetChild(index).Free();

        ShowOriginal(false);
    }

    internal void RestoreOriginal(Prepared? prepared)
    {
        if (prepared is null)
        {
            _originalUnavailable = true;

            return;
        }

        using (prepared)
        {
            CharacterSkeleton rig = _head.GetParent<CharacterSkeleton>();
            UsesOriginal = true;

            if (_pendingWardrobe is { } appearance)
            {
                Appearance = appearance;
                _pendingWardrobe = null;
                SetMeta("clothing_state", (int)appearance.Clothing);
            }

            MountBag(rig);
            AddBody(rig, prepared.Body);
            AddHead(prepared.Head!);

            if (ActorVisible)
                ResumeOriginal(rig);

            BindHair();
        }

        if (_campusModel is { } previous)
        {
            previous.Model.Hide();
            previous.Model.QueueFree();
            _campusModel = null;
        }

        ShowOriginal(true);
    }

    private void ShowOriginal(bool visible)
    {
        UsesOriginal = visible;
        CharacterSkeleton rig = _head.GetParent<CharacterSkeleton>();
        rig.Visible = visible || _campusModel is not null;
        rig.SetProcess(visible && ActorVisible);
        _head.Visible = visible;

        // Props stay on the avatar when the campus switches color spaces.
        foreach (Node3D prop in _bagMeshes)
            SetPropColorSpace(prop, !visible);

        foreach (Node3D prop in _rings.Values)
            SetPropColorSpace(prop, !visible);

        if (visible)
            ApplyFootwear(_footwear);
    }

    private static void SetPropColorSpace(Node3D prop, bool displayRgb)
    {
        MeshInstance3D mesh = prop is CharacterMount ? prop.GetChild<MeshInstance3D>(0) : (MeshInstance3D)prop;
        mesh.SetInstanceShaderParameter(CampusRoomGeometry.DisplayRgb, displayRgb);
    }

    private static SkirtLength? ResolveSkirt(WardrobeOutfit outfit, CharacterModel.EncounterOutfit clothing, int gender)
    {
        if (gender == 0 || clothing.HideSkirt)
            return null;

        var length = (SkirtLength)(clothing.SkirtBranch ?? outfit.SkirtLength);

        return length == SkirtLength.Long || outfit.HasSkirt(gender) ? length : null;
    }

    private static float VisibilityRadius(CharacterModel.PreparedEncounterModels sources)
    {
        // Include oversized outfits and reserve half a body length for simulation to resume before frame entry.
        const float standingHeight = 20;
        const float warmupDistance = standingHeight / 2;
        float reachSquared = standingHeight * standingHeight;

        foreach (KeyValuePair<XxFrame, CharacterModel.RenderedFrame> pair in sources.Rendered!.Frames)
        {
            Aabb bounds = pair.Value.Instance.GetAabb();
            Vector3 extent = bounds.Position.Abs().Max(bounds.End.Abs());
            reachSquared = Math.Max(reachSquared, extent.LengthSquared());
        }

        return MathF.Sqrt(reachSquared) + warmupDistance;
    }

    internal sealed record ModelRequest(RosterMember Member, CharacterAppearanceState Appearance, CampusFootwearMode Footwear, bool Outdoor)
    {
        internal CharacterModel.CampusResources? Resources { get; init; }
        internal CharacterLightingBinding? Lighting { get; init; }
        private bool PhysicsEnabled { get; } = GameSettings.Instance.CampusPhysics;

        internal Prepared ReadOriginal() => Prepare(Member, Appearance, Appearance.Style, Preparation.RestoreOriginal);

        internal LoadedModel Load()
        {
            WardrobeOutfit outfit = (Appearance with
            {
                Skirt = null
            }).ReadOutfit(Member);

            var clothing = CharacterModel.EncounterOutfit.ForCampus(Appearance.Clothing, Footwear, outfit, Appearance.Skirt);

            CharacterModel.BuildResult built = CharacterModel.Build(Member, (int)Appearance.Outfit, Outdoor, CharacterModel.WardrobePreviewMode.Poser, null, lighting: Lighting, previewOutfit: clothing, creatorPreview: new CharacterModel.CreatorPreviewBinding(null, 0, null)
            {
                SequencePlayback = true,
                CampusResources = Resources,
                CampusOutfit = outfit
            }, conversation: new CharacterModel.ConversationPresentation
            {
                Appearance = Appearance
            });

            try
            {
                JoltGarment? cloth = built.MotionRig!.Physics.Cloth;
                SkirtLength? skirt = null;

                if (cloth is not null)
                {
                    skirt = ResolveSkirt(outfit, clothing, Member.ModelGender);

                    if (skirt == SkirtLength.Standard)
                        cloth.SetDrape(JoltGarment.Drape.Hanging);

                    cloth.PrepareBinding(true, PhysicsEnabled);
                }

                OrderedCharacterMesh.PrepareDraws(built.Model, cloth, GameSettings.ShadowsEnabled);

                return new LoadedModel(built, Footwear, skirt, VisibilityRadius(built.Partner!));
            }
            catch
            {
                built.Model.Free();

                throw;
            }
        }
    }

    internal enum SkirtLength : byte
    {
        Long = 0,
        Standard = 1,
        Raised = 2
    }

    internal sealed record LoadedModel(CharacterModel.BuildResult Built, CampusFootwearMode Footwear, SkirtLength? Skirt, float VisibilityRadius) : IDisposable
    {
        public void Dispose()
        {
            Built.Model.Free();
        }
    }

    // DEVIATION: AA2 uses low-detail campus models. The optional detailed rig follows the same clock so modded clips retain their timing.
    private sealed class CampusModel
    {
        internal readonly CharacterLighting Lighting;
        internal readonly Node3D Model;
        internal readonly CharacterModel.PreparedEncounterModels Sources;
        private readonly CampusAnimationBank _bank;
        private readonly CharacterModel.MotionRig _rig;

        private CampusFootwearMode _footwear;
        private bool _hasSkirtTracks;
        private int _lastSlot = -1;
        private bool _onScreen = true;
        private float _openness = -1;
        private SkirtLength? _skirt;
        private bool _suspended;
        private float _visibilityRadius;

        internal CampusModel(CampusAvatar avatar, LoadedModel prepared)
        {
            _footwear = prepared.Footwear;
            _visibilityRadius = prepared.VisibilityRadius;
            Model = prepared.Built.Model;
            Lighting = CharacterLighting.ForModel(Model)!;
            Sources = prepared.Built.Partner!;
            _rig = prepared.Built.MotionRig!;
            Physics.SimulationEnabled = GameSettings.Instance.CampusPhysics;

            try
            {
                _bank = CampusAnimationBank.Get(avatar._gender != 0, avatar._variant);
                _hasSkirtTracks = NativeCampusDetail.Bind(_rig.Body, avatar._head.GetParent<CharacterSkeleton>(), _bank, avatar._height) > CampusAnimationBank.BodyCount;
                _skirt = prepared.Skirt;
            }
            catch
            {
                Model.Free();

                throw;
            }
        }

        internal CharacterPhysics Physics => _rig.Physics;
        internal bool WarmingGarment => Physics.Cloth?.Runtime?.WarmingGarment == true;
        internal Vector3 HeadPosition => _rig.Body.ToGlobal(_rig.Body.GetBoneGlobalPose(_rig.Head.Binding.Neck).Origin);

        internal CharacterModel.PreparedClothing PrepareBody(ModelRequest request)
        {
            CharacterAppearanceState appearance = request.Appearance;
            var clothing = CharacterModel.EncounterOutfit.ForCampus(appearance.Clothing, request.Footwear, _rig.Footwear!.Outfit, appearance.Skirt);

            return _rig.PrepareCampusBody!(clothing);
        }

        internal bool TryChangeClothing(CampusAvatar avatar, CharacterAppearanceState appearance, CharacterModel.PreparedClothing? prepared = null)
        {
            WardrobeOutfit outfit = _rig.Footwear!.Outfit;
            var clothing = CharacterModel.EncounterOutfit.ForCampus(appearance.Clothing, avatar._footwear, outfit, appearance.Skirt);

            if (prepared is null && (Sources.Skirt is null || (appearance.Skirt ?? outfit.SkirtLength) == (avatar.Appearance.Skirt ?? outfit.SkirtLength)))
                return true;

            ulong version = _rig.Body.GetVersion();
            CharacterModel.RenderedMeshes? rendered = Sources.Rendered;

            try
            {
                if (!(prepared?.Install() ?? _rig.ChangeCampusClothing!(clothing)))
                    return false;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                return false;
            }

            if (_rig.Body.GetVersion() != version)
                _hasSkirtTracks = NativeCampusDetail.BindTargets(_rig.Body, _bank) > CampusAnimationBank.BodyCount;

            if (Sources.Rendered != rendered)
                _visibilityRadius = VisibilityRadius(Sources);

            _footwear = avatar._footwear;
            _rig.Footwear.Select(_footwear);
            _skirt = ResolveSkirt(outfit, clothing, avatar._gender);
            _lastSlot = -1;

            if (_skirt is null && Physics.Cloth is { } cloth)
            {
                cloth.Authored = false;
                cloth.SetDrape(JoltGarment.Drape.Normal);
            }

            PrepareRendering(avatar);

            return true;
        }

        internal void PrepareRendering(CampusAvatar avatar)
        {
            // Quicksave reveals the room with processing paused. Publish the saved pose before the first draw.
            AnimateCampusModels([avatar], stackalloc CampusMotion.FrameRequest[1], GameSettings.Instance.CorrectCampusAnimations, 0);

            if (Physics.Secondary.Runtime is { } runtime)
            {
                Physics.Cloth?.Prepare();
                runtime.Simulate(_rig.Body, 0);
            }
            else
            {
                _rig.Body.PublishPose();
            }

            for (int index = 0, count = Model.GetChildCount(); index < count; index++)
            {
                if (Model.GetChild(index) is CharacterSkeleton skeleton && skeleton != _rig.Body)
                    skeleton.PublishPose();
            }
        }

        internal bool UpdateVisibility(CampusAvatar avatar, ReadOnlySpan<Plane> frustum)
        {
            if (frustum.IsEmpty)
                return SetOnScreen(true);

            Vector3 feet = avatar.GlobalPosition;

            foreach (Plane plane in frustum)
            {
                if (plane.DistanceTo(feet) > _visibilityRadius)
                    return SetOnScreen(false);
            }

            return SetOnScreen(true);
        }

        private bool SetOnScreen(bool visible)
        {
            // Keep the avatar visible to room logic while excluding its model from ordered mesh sorting.
            if (_onScreen != visible)
            {
                Model.Visible = visible;
                _onScreen = visible;
            }

            return visible;
        }

        internal void PrepareHair()
        {
            SetOnScreen(true);
            Physics.Hair.Prepare(true);
        }

        internal void Suspend()
        {
            if (_suspended)
                return;

            Model.ProcessMode = ProcessModeEnum.Disabled;
            _suspended = true;
        }

        internal void Activate(CampusAvatar avatar)
        {
            if (_footwear != avatar._footwear)
            {
                _rig.Footwear!.Select(avatar._footwear);
                _footwear = avatar._footwear;
            }

            if (!_suspended)
                return;

            // The clock can advance during a conversation while the room physics is paused.
            Physics.Hair.Reset();

            Model.ProcessMode = ProcessModeEnum.Inherit;
            _suspended = false;
        }

        internal NativeCampusDetail.Frame Prepare(CampusAvatar avatar, bool corrected, double delta)
        {
            CampusMotion motion = avatar._motion;
            CampusAnimationBank.Clip? current = corrected ? Find(avatar, motion.CurrentSlot) : null;
            CampusAnimationBank.Clip? incoming = null;
            int pending = motion.PendingSlot;

            if (current is not null && pending >= 0)
            {
                incoming = Find(avatar, pending);

                if (incoming is null)
                    current = null;
            }

            // Remember a fade's destination as soon as blending starts so completion isn't treated as a cut.
            int slot = pending >= 0 ? pending : motion.CurrentSlot;
            bool cut = slot != _lastSlot && _lastSlot >= 0 && pending < 0;

            if (_skirt.HasValue)
                SelectDrape(slot, incoming ?? current, cut);
            else if (cut)
                Physics.Hair.Reset();

            _lastSlot = slot;

            bool closed = avatar._eyeExpression == CampusEyeExpression.Closed || motion.CurrentSlot == (int)CampusGesture.DeskSleep;
            var input = new NativeCampusDetail.Playback(current, incoming, delta, closed);

            return NativeCampusDetail.Prepare(_rig.Body, avatar._bodyMotion, input);
        }

        private void SelectDrape(int slot, CampusAnimationBank.Clip? clip, bool cut)
        {
            JoltGarment cloth = Physics.Cloth!;
            bool authored = _skirt == SkirtLength.Raised && _hasSkirtTracks && clip?.Count > CampusAnimationBank.BodyCount;

            if (_lastSlot == slot && cloth.Authored == authored)
                return;

            // Authored transitions already reset the simulation. For other cuts, restart the bound cloth and body together.
            if (cut && !authored && !cloth.Authored && cloth.Runtime is { } runtime)
            {
                runtime.Change(NativeCharacter.Part.Garment, NativeCharacter.ActionKind.Reset);
                runtime.ResetSprings(NativeCharacter.ActionKind.Reset, false);
            }

            cloth.Authored = authored;

            const int dignifiedGait = 3;

            JoltGarment.Drape fit = (CampusGesture)slot switch
            {
                CampusGesture.KaraokeSeated or CampusGesture.KaraokeSinging or CampusGesture.DeskSleep => authored ? JoltGarment.Drape.Normal : JoltGarment.Drape.Seated,
                _ when _skirt != SkirtLength.Standard => JoltGarment.Drape.Normal,
                CampusGesture.FightReceive0 or CampusGesture.FightReceive1 or CampusGesture.FightReceive2 => JoltGarment.Drape.Pivot,
                _ when slot == OriginalPersonalityCatalog.DefaultCampusClips.Running + dignifiedGait => JoltGarment.Drape.RunningStride,
                _ => JoltGarment.Drape.Hanging
            };

            cloth.SetDrape(fit);
        }

        internal void Publish(in NativeCampusDetail.Frame frame)
        {
            if (frame.Reset != 0)
                Physics.Secondary.Runtime?.ResetSprings(NativeCharacter.ActionKind.Reset, false);

            float openness = frame.Openness;

            if (_openness != openness)
            {
                _rig.FaceAnimation?.Apply(openness, 0);
                _openness = openness;
            }

            _rig.MoveHead(false);

            // Other actors need live leg contacts before the display pose is published.
            if (Physics.SimulationEnabled)
                _rig.Body.PlaceMounts();
        }

        private CampusAnimationBank.Clip? Find(CampusAvatar avatar, int slot) => _bank.Find(slot, slot == avatar._motion.Locomotion.Standing ? avatar._member.Personality : -1);
    }
}