using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.LowDetail;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Settings;
using Godot;
using BitOperations = System.Numerics.BitOperations;
using Environment = System.Environment;

namespace AAReborn.Ui.Campus;

internal readonly record struct CampusAnimationPresentation(CampusAvatar? PlayerAvatar, bool AdvancesWhileRoomPaused);

internal sealed class CampusWind
{
    internal NativePlayback.Wind State;

    internal CampusWind()
    {
        State.Initialize();
    }
}

public partial class CampusPopulation : Node3D
{
    internal const int RosterAnimationPriority = 1;
    private const int MaxModelWorkers = 3;
    private const int LogicalProcessorsPerWorker = 2;
    private readonly CampusAvatar?[] _animationSeats = new CampusAvatar?[GameSession.SeatCount];
    private readonly AvatarRequest?[] _arrivalRequests = new AvatarRequest?[GameSession.SeatCount];
    private readonly Dictionary<int, AvatarRequest> _avatarRequests = [];
    private readonly Dictionary<int, CampusAvatar?> _avatars = [];
    private readonly CampusAvatar[] _detailed = new CampusAvatar[GameSession.SeatCount];
    private readonly CampusMotion.FrameRequest[] _frames = new CampusMotion.FrameRequest[GameSession.SeatCount];

    private readonly HashSet<int> _manualIdleActors = [];
    private readonly Dictionary<int, float> _standingPhases = [];
    private double _animationTimeRemainder;
    private bool _backgroundSuppressed;
    private uint _checkedArrivals;
    private int? _destinationRoom;
    private ClassData _details = null!;
    private uint _failedReplacements;
    private bool _highPoly;
    private int? _markedSeat;
    private CampusAssetWorker?[] _modelWorkers = [];
    private IReadOnlyDictionary<int, CampusAvatarCheckpoint>? _pendingAnimations;
    private uint _pendingReplacements;
    private Func<CampusAnimationPresentation>? _readAnimationPresentation;
    private CharacterModel.CampusResources? _resources;
    private Node3D? _visibleActors;
    private int _visibleRoom = -1;
    private bool _warmingModels;
    private CampusWind? _wind;

    private CampusWorld _world = null!;

    private CampusSchoolDay SchoolDay => _world.SchoolDay;

    internal CampusAvatar? AlternatePlayer { get; private set; }

    internal CampusRoomView Room { private get; init; } = null!;
    internal bool HasAssetWorker { get; init; }
    internal bool DeferVisibleAvatarAssembly { get; set; }
    internal bool AvatarsReady => _pendingReplacements == 0 && _avatars.Count == _details.Roster.Count - 1 && !_avatars.ContainsKey(_details.PlayerSeat);
    internal bool NearbyAvatarsReady { get; private set; }

    internal void SetCampusPhysics(CampusAvatar? player, bool enabled)
    {
        player?.SetCampusPhysics(enabled);
        AlternatePlayer?.SetCampusPhysics(enabled);

        foreach (CampusAvatar? avatar in _animationSeats)
            avatar?.SetCampusPhysics(enabled);
    }

    internal void ParkPlayer(CampusAvatar? avatar)
    {
        AlternatePlayer?.QueueFree();
        AlternatePlayer = avatar;

        if (avatar is null)
            return;

        avatar.ActorVisible = false;
        avatar.ProcessMode = ProcessModeEnum.Disabled;
    }

    internal CampusAvatar? TakePlayer(CharacterAppearanceState appearance)
    {
        if (AlternatePlayer is not { } avatar || avatar.Appearance != appearance)
            return null;

        AlternatePlayer = null;
        avatar.ProcessMode = ProcessModeEnum.Inherit;
        avatar.ActorVisible = true;

        return avatar;
    }

    internal void SetBackgroundSuppressed(bool suppressed)
    {
        _backgroundSuppressed = suppressed;

        // Room membership can change while the encounter hides background actors.
        for (var seat = 0; seat < _animationSeats.Length; seat++)
        {
            if (_animationSeats[seat] is { } avatar && avatar.GetParent() == _visibleActors)
                avatar.SetRoomVisible(!suppressed && InVisibleRoom(seat, _world.Locations[seat].Room));
        }
    }

    private bool InVisibleRoom(int seat, int room) => room == _visibleRoom && (room != (int)CampusRoom.Karaoke || _world.IsKaraokeActorVisible(seat));

    internal void RemoveClassmate(int actorSeat)
    {
        RemoveAvatar(actorSeat);

        if (_markedSeat == actorSeat)
            _markedSeat = null;
    }

    internal void RemoveAvatar(int actorSeat)
    {
        NearbyAvatarsReady = false;
        DiscardArrivals(1u << actorSeat);
        _avatarRequests.Remove(actorSeat);
        _failedReplacements &= ~(1u << actorSeat);
        _pendingReplacements &= ~(1u << actorSeat);
        _animationSeats[actorSeat] = null;
        _standingPhases.Remove(actorSeat);

        if (_avatars.Remove(actorSeat, out CampusAvatar? avatar))
            avatar?.QueueFree();
    }

    internal CampusPopulationCheckpoint CaptureCheckpoint()
    {
        var animations = new Dictionary<int, CampusAvatarCheckpoint>(_avatars.Count);
        var standingPhases = new Dictionary<int, float>(_standingPhases);

        foreach ((int seat, CampusAvatar? avatar) in _avatars)
        {
            if (avatar is null)
                continue;

            if (((_pendingReplacements | _failedReplacements) & (1u << seat)) != 0)
                standingPhases[seat] = avatar.StandingPhaseDegrees;
            else
                animations.Add(seat, avatar.CaptureCheckpoint());
        }

        return new CampusPopulationCheckpoint(_animationTimeRemainder, animations, standingPhases, _manualIdleActors.ToArray());
    }

    internal void RestoreCheckpoint(CampusPopulationCheckpoint checkpoint)
    {
        _animationTimeRemainder = checkpoint.AnimationRemainder;
        _standingPhases.Clear();

        foreach ((int seat, float phase) in checkpoint.StandingPhases)
        {
            if (_avatars.GetValueOrDefault(seat) is { } existing)
                existing.StandingPhaseDegrees = phase;
            else
                _standingPhases.Add(seat, phase);
        }

        _manualIdleActors.Clear();
        _manualIdleActors.UnionWith(checkpoint.ManualIdleSeats);

        if (DeferVisibleAvatarAssembly && HasAssetWorker)
        {
            // Restore each clock after attaching its rig, before the first simulation tick.
            _pendingAnimations = checkpoint.Animations;

            return;
        }

        foreach ((int seat, CampusAvatarCheckpoint animation) in checkpoint.Animations)
        {
            if (!_world.Locations.ContainsKey(seat))
                continue;

            if (!_avatars.TryGetValue(seat, out CampusAvatar? avatar))
            {
                avatar = BuildAvatar(seat);
                RegisterAvatar(seat, avatar);
                SyncAvatar(seat);
            }

            avatar?.RestoreCheckpoint(animation);
        }
    }

    internal bool PreparingCheckpointAvatars(CampusAssetWorker worker)
    {
        if (_pendingAnimations is null)
            return false;

        // Resume the exact set of saved clocks before simulation starts, including hidden actors.
        foreach (int seat in _pendingAnimations.Keys)
        {
            if (seat == _details.PlayerSeat || !_world.Locations.ContainsKey(seat) || !NeedsAvatar(seat) || _avatarRequests.ContainsKey(seat))
                continue;

            if (RequestAvatar(worker, seat, new AvatarRequest(_details.Roster[seat], SchoolDay.Appearance(seat))))
                return true;
        }

        _pendingAnimations = null;

        return false;
    }

    internal void Configure(ClassData details, CampusWorld world, Func<CampusAnimationPresentation>? readAnimationPresentation = null)
    {
        _details = details;
        _highPoly = GameSettings.Instance.HighPolyCampus;
        _world = world;
        _readAnimationPresentation = readAnimationPresentation;
        ProcessPriority = RosterAnimationPriority;
        world.ActorMoved += RefreshMovedAvatar;
        world.MotionChanged += RefreshMotion;
        world.PeriodAppearanceChanged += RefreshPeriodAppearance;
        world.AutoPlayerRemoved += RefreshRemovedAutoPlayer;
        SchoolDay.AppearanceChanged += RefreshAppearance;
    }

    internal bool PreparingModels(CampusAvatar? player)
    {
        _pendingAnimations = null;

        if (_warmingModels)
        {
            _warmingModels = false;
            ShowRoom(_visibleRoom, _visibleActors!);

            return false;
        }

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (AnimationAvatar(seat, player) is { PreparingCampusModel: true })
                return true;
        }

        // Submit the first draw while the campus is still hidden and its simulation paused.
        player?.PrepareCampusHair();

        foreach (CampusAvatar? avatar in _animationSeats)
        {
            if (avatar?.ConversationModel is null)
                continue;

            if (!avatar.ActorVisible)
            {
                avatar.ActorVisible = true;
                _warmingModels = true;
            }

            avatar.PrepareCampusHair();

            if (_backgroundSuppressed)
                avatar.SetRoomVisible(false);
        }

        if (_warmingModels)
            ((SubViewport)_visibleActors!.GetViewport()).RenderTargetUpdateMode = SubViewport.UpdateMode.Once;

        return _warmingModels;
    }

    internal CharacterModel.PreparedEncounterModels? ConversationModel(int seat)
    {
        CampusAvatar? avatar = AnimationAvatar(seat, _autoPlayerAvatar);

        return avatar is not null && avatar.Appearance == SchoolDay.Appearance(seat) ? avatar.ConversationModel : null;
    }

    internal CampusWind? WindForRoom(int room) => room == _visibleRoom ? _wind : null;

    private void RefreshWind()
    {
        _wind = _highPoly && CampusRoomRules.IsOutdoor(_visibleRoom) ? new CampusWind() : null;
        SetPhysicsProcess(_wind is not null);
    }

    public override void _PhysicsProcess(double delta)
    {
        _wind?.State.Advance(delta);
    }

    public override void _Process(double delta)
    {
        CampusAnimationPresentation presentation = _readAnimationPresentation?.Invoke() ?? default;

        if (_visibleActors is null)
            return;

        bool paused = _visibleActors.ProcessMode == ProcessModeEnum.Disabled;
        bool advance = !paused || presentation.AdvancesWhileRoomPaused;
        GameSettings settings = GameSettings.Instance;
        bool highPoly = settings.HighPolyCampus;
        CharacterLightingBinding? lighting = highPoly ? Room.CampusLighting : null;
        bool changed = _highPoly != highPoly;

        if (changed)
        {
            NearbyAvatarsReady = false;
            DiscardArrivals(_checkedArrivals);
            _highPoly = highPoly;
            RefreshWind();

            if (!highPoly)
            {
                ParkPlayer(null);
                _resources = null;
                CampusAnimationBank.Clear();
            }
        }

        if (highPoly && _modelWorkers.Length == 0)
        {
            _ = CharacterModel.Shaders.Toon;
            _modelWorkers = new CampusAssetWorker?[Math.Clamp(Environment.ProcessorCount / LogicalProcessorsPerWorker, 1, MaxModelWorkers)];
        }

        int available = -1;
        var installed = false;
        var loading = false;

        for (var index = 0; index < _modelWorkers.Length; index++)
        {
            CampusAssetWorker? worker = _modelWorkers[index];

            // Scene attachment and GPU binding still run on the render thread.
            if ((!installed || DeferVisibleAvatarAssembly) && worker is { Busy: true })
                installed = worker.InstallPrepared();

            if (worker?.Busy == true)
                loading = true;
            else if (available < 0)
                available = index;

            if (worker is null)
                break;
        }

        if (!advance && !highPoly && _modelWorkers is [] or [null, ..])
            return;

        const int planeCount = (int)Projection.Planes.Bottom + 1;
        Span<Plane> frustum = stackalloc Plane[planeCount];

        if (highPoly && !paused && !_warmingModels && _visibleActors.GetViewport().GetCamera3D() is { } camera)
        {
            Projection projection = camera.GetCameraProjection();
            Transform3D view = camera.GetCameraTransform();

            for (var i = 0; i < frustum.Length; i++)
                frustum[i] = view * projection.GetProjectionPlane((Projection.Planes)i);
        }
        else
        {
            frustum = [];
        }

        CampusWind? wind = settings.CampusPhysics ? _wind : null;
        Span<NativeCharacter.WindTarget> windTargets = wind is null ? [] : stackalloc NativeCharacter.WindTarget[_detailed.Length];
        bool requestModel = available >= 0;
        int standbySeat = -1;
        var originalCount = 0;
        var detailedCount = 0;
        var clockCount = 0;

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (AnimationAvatar(seat, presentation.PlayerAvatar) is not { } avatar)
                continue;

            if (requestModel && !avatar.LoadingModel && (highPoly ? avatar.NeedsCampusModel : avatar.NeedsOriginal))
            {
                if (avatar.ActorVisible)
                {
                    RequestModel(available, seat, avatar, lighting);
                    requestModel = false;
                }
                // Concurrent offscreen outfit changes can saturate the renderer with mesh uploads.
                else if (standbySeat < 0 && (DeferVisibleAvatarAssembly || !loading || !highPoly || _destinationRoom == SchoolDay.Room(seat)))
                {
                    standbySeat = seat;
                }
            }

            bool detailed = (highPoly || !avatar.UsesOriginal) && avatar.UpdateCampusModel(lighting, paused, seat == _details.PlayerSeat ? [] : frustum);

            if (!advance)
                continue;

            if (detailed)
            {
                if (wind is not null)
                    windTargets[detailedCount] = avatar.CampusWindTarget;

                _detailed[detailedCount++] = avatar;
            }

            // Keep original rigs in roster order for hair simulation. All other clocks can advance together.
            if (!avatar.SamplesOriginal)
            {
                clockCount++;
                _frames[^clockCount] = avatar.BodyMotion;
            }
            else
            {
                _frames[originalCount++] = avatar.BodyMotion;
            }
        }

        if (requestModel && highPoly && AlternatePlayer is { LoadingModel: false, NeedsCampusModel: true } incoming)
            RequestModel(available, _details.PlayerSeat, incoming, lighting);
        else if (requestModel && standbySeat >= 0)
            RequestModel(available, standbySeat, AnimationAvatar(standbySeat, presentation.PlayerAvatar)!, lighting);
        else if (requestModel && !highPoly && !loading && _modelWorkers[0] is not null)
            ReleaseModelWorkers();

        if (!advance)
            return;

        uint elapsedMilliseconds = CampusMotion.ElapsedMilliseconds(ref _animationTimeRemainder, delta);

        if (clockCount != 0)
            CampusMotion.AdvanceClocks(_frames.AsSpan(_frames.Length - clockCount), elapsedMilliseconds);

        if (originalCount != 0)
            CampusMotion.Submit(_frames.AsSpan(0, originalCount), elapsedMilliseconds);

        if (detailedCount != 0)
        {
            if (wind is not null)
                NativeCharacter.ApplyWind(wind.State, false, windTargets[..detailedCount]);

            CampusAvatar.AnimateCampusModels(_detailed.AsSpan(0, detailedCount), _frames, settings.CorrectCampusAnimations, delta);
            Array.Clear(_detailed, 0, detailedCount);
        }

        GC.KeepAlive(presentation.PlayerAvatar);
        GC.KeepAlive(this);
    }

    private CampusAvatar? AnimationAvatar(int seat, CampusAvatar? playerAvatar)
    {
        CampusAvatar? avatar = seat == _details.PlayerSeat ? playerAvatar : _animationSeats[seat];

        return avatar is { InTree: true } ? avatar : null;
    }

    private void RequestModel(int index, int seat, CampusAvatar avatar, CharacterLightingBinding? lighting)
    {
        Assets assets = Assets.Instance;
        CampusAssetWorker worker = _modelWorkers[index] ??= new CampusAssetWorker(assets);
        int generation = assets.ClassCacheGeneration;
        CampusAvatar.ModelRequest request = avatar.CaptureModel(_highPoly ? _resources ??= new CharacterModel.CampusResources() : null, lighting);

        if (_highPoly && avatar.PreparingWardrobe)
            avatar.LoadingModel = worker.TryPrepare(() => avatar.PrepareWardrobe(request), InstallWardrobe);
        else
            avatar.LoadingModel = _highPoly ? worker.TryPrepare(request.Load, Install) : worker.TryPrepare(request.ReadOriginal, Restore);

        void InstallWardrobe(CharacterModel.PreparedClothing? prepared)
        {
            if (Accept(prepared))
                avatar.InstallWardrobe(request, prepared);
        }

        bool Accept(IDisposable? prepared)
        {
            avatar.LoadingModel = false;

            if (_highPoly != request.Resources is not null || generation != assets.ClassCacheGeneration || (AlternatePlayer != avatar && AnimationAvatar(seat, _readAnimationPresentation?.Invoke().PlayerAvatar) != avatar) || !IsInstanceValid(avatar) || avatar.IsQueuedForDeletion() || request.Appearance.Style != avatar.Appearance.ResolveStyle(request.Member))
            {
                prepared?.Dispose();

                return false;
            }

            return true;
        }

        void Install(CampusAvatar.LoadedModel? prepared)
        {
            if (!Accept(prepared))
                return;

            // A hidden original actor can still be parked here when high detail is enabled in settings.
            if (avatar.GetParent() == this)
            {
                avatar.Reparent(_visibleActors!, false);

                if (_backgroundSuppressed)
                    avatar.SetRoomVisible(false);
            }

            avatar.InstallCampusModel(prepared);
        }

        void Restore(CampusAvatar.Prepared? prepared)
        {
            if (!Accept(prepared))
                return;

            CharacterAppearanceState current = avatar.RequestedAppearance;

            if (current.Clothing != request.Appearance.Clothing || current.Skirt != request.Appearance.Skirt)
            {
                prepared?.Dispose();

                return;
            }

            avatar.RestoreOriginal(prepared);
        }
    }

    private void ReleaseModelWorkers()
    {
        foreach (CampusAssetWorker? worker in _modelWorkers)
            worker?.Dispose();

        Array.Clear(_modelWorkers);
    }

    public override void _ExitTree()
    {
        ReleaseModelWorkers();
        _resources = null;

        if (_world is not null)
        {
            _world.ActorMoved -= RefreshMovedAvatar;
            _world.MotionChanged -= RefreshMotion;
            _world.PeriodAppearanceChanged -= RefreshPeriodAppearance;
            _world.AutoPlayerRemoved -= RefreshRemovedAutoPlayer;
            SchoolDay.AppearanceChanged -= RefreshAppearance;
        }

        foreach (CampusAvatar? avatar in _avatars.Values)
        {
            if (avatar is null || avatar.GetParent() is not null)
                continue;

            avatar.Free();
        }

        CampusAnimationBank.Clear();
        AlternatePlayer = null;
        _avatars.Clear();
        DiscardArrivals(_checkedArrivals);
        _failedReplacements = 0;
        _pendingReplacements = 0;
        Array.Clear(_animationSeats);
        _avatarRequests.Clear();
        _standingPhases.Clear();
    }

    internal ClassmatePick PickVisibleClassmate(CampusPointerRay? ray, float nearest, Span<TouchPose> poses)
    {
        int? picked = null;
        var count = 0;

        foreach ((int seat, CampusAvatar? avatar) in _avatars)
        {
            if (avatar is not { ActorVisible: true } || avatar.GetParent() != _visibleActors || !avatar.IsVisibleInTree())
                continue;

            Vector3 feet = avatar.GlobalPosition;
            Vector3 head = avatar.HeadPosition;

            if (!poses.IsEmpty)
                poses[count++] = new TouchPose(seat, feet, head);

            if (ray is not { } pointer)
                continue;

            float distance = pointer.PickDistance(feet, head);

            if (distance >= nearest)
                continue;

            nearest = distance;
            picked = seat;
        }

        return new ClassmatePick(picked, count);
    }

    internal int CollectTouchTargets(Vector2 tap, ReadOnlySpan<TouchPose> poses, Span<TouchTarget> targets)
    {
        const float radius = 48;
        const float ambiguity = 26;
        var count = 0;
        float nearest = radius;
        CampusRoomView.ProjectionPass projection = Room.BeginProjection(Room.Size);

        foreach (ref readonly TouchPose pose in poses)
        {
            Vector2? head = projection.Project(pose.Head);
            Vector2? feet = projection.Project(pose.Feet);

            if (head is null && feet is null)
                continue;

            Vector2 closest = head.HasValue && feet.HasValue ? Geometry2D.GetClosestPointToSegment(tap, head.Value, feet.Value) : head ?? feet!.Value;
            float distance = tap.DistanceTo(closest);

            if (distance > radius)
                continue;

            nearest = Mathf.Min(nearest, distance);
            targets[count++] = new TouchTarget(pose.Seat, closest.X, distance);
        }

        var matches = 0;

        for (var index = 0; index < count; index++)
        {
            TouchTarget target = targets[index];

            if (target.Distance > nearest + ambiguity)
                continue;

            int insert = matches++;

            while (insert > 0 && targets[insert - 1].X > target.X)
            {
                targets[insert] = targets[insert - 1];
                insert--;
            }

            targets[insert] = target;
        }

        return matches;
    }

    internal bool IsVisibleClassmate(int actorSeat) => VisibleClassmate(actorSeat) is not null;

    internal Vector3? SubtitleHeadPosition(int actorSeat) => VisibleClassmate(actorSeat)?.SubtitleHeadPosition;

    private CampusAvatar? VisibleClassmate(int actorSeat)
    {
        CampusAvatar? avatar = _avatars.GetValueOrDefault(actorSeat);

        return avatar is { ActorVisible: true } && avatar.GetParent() == _visibleActors && avatar.IsVisibleInTree() ? avatar : null;
    }

    internal void MarkClassmate(int? markedSeat, CampusRing ring = CampusRing.None)
    {
        if (_markedSeat is { } previousMarkedSeat && previousMarkedSeat != markedSeat)
            _avatars.GetValueOrDefault(previousMarkedSeat)?.SetRing(CampusRing.None);

        if (markedSeat is { } currentMarkedSeat)
            _avatars.GetValueOrDefault(currentMarkedSeat)?.SetRing(ring);

        _markedSeat = markedSeat;
    }

    private void RefreshPeriodAppearance()
    {
        foreach (int actorSeat in _world.Locations.Keys)
            RefreshAppearance(actorSeat);
    }

    internal bool WaitingForModels(int destination)
    {
        if (!_highPoly)
            return false;

        foreach ((int seat, CampusActorLocation location) in _world.Locations)
        {
            if (location.Room == destination && _animationSeats[seat] is { InTree: true, PreparingCampusModel: true })
                return true;
        }

        return false;
    }

    internal void SetDestination(int? room)
    {
        _destinationRoom = room;

        if (!_highPoly || room is null)
            return;

        foreach ((int seat, CampusActorLocation location) in _world.Locations)
        {
            if (location.Room == room && _avatars.GetValueOrDefault(seat) is { } avatar && avatar.Appearance != SchoolDay.Appearance(seat))
                RefreshAppearance(seat);
        }
    }

    private void RefreshAppearance(int actorSeat)
    {
        NearbyAvatarsReady = false;
        bool retry = ((_failedReplacements | _pendingReplacements) & (1u << actorSeat)) != 0;
        _failedReplacements &= ~(1u << actorSeat);
        _pendingReplacements &= ~(1u << actorSeat);

        if (_avatars.TryGetValue(actorSeat, out CampusAvatar? prior) && prior is null)
            _avatars.Remove(actorSeat);

        if (prior is not null)
        {
            CharacterAppearanceState appearance = SchoolDay.Appearance(actorSeat);

            // Offscreen locker and shower visits can cycle through several temporary outfits.
            if ((!_highPoly || retry || prior.PreparingWardrobe || appearance.Clothing == ClothingPreviewState.Dressed || SchoolDay.Room(actorSeat) == _visibleRoom || SchoolDay.Room(actorSeat) == _destinationRoom) && !prior.TryApplyAppearance(appearance))
            {
                // Keep the visible rig moving until its replacement can be attached in the same frame.
                if (!_highPoly && HasAssetWorker && prior.ActorVisible && InVisibleRoom(actorSeat, SchoolDay.Room(actorSeat)))
                    _pendingReplacements |= 1u << actorSeat;
                else
                    ReleaseForReplacement(actorSeat, prior);
            }
        }

        SyncAvatar(actorSeat);
        DiscardArrivals(1u << actorSeat);
    }

    private void ReleaseForReplacement(int seat, CampusAvatar prior)
    {
        _standingPhases[seat] = prior.StandingPhaseDegrees;
        prior.QueueFree();
        _avatars.Remove(seat);
        _animationSeats[seat] = null;
    }

    private bool NeedsAvatar(int seat) => (_pendingReplacements & (1u << seat)) != 0 || !_avatars.ContainsKey(seat);

    internal void ShowRoom(int roomId, Node3D actorRoot)
    {
        MarkClassmate(null);

        if (_visibleRoom != roomId)
        {
            DiscardArrivals(_checkedArrivals);
            _visibleRoom = roomId;
            RefreshWind();
        }

        _visibleActors = actorRoot;

        foreach (int seat in _world.Locations.Keys)
            RefreshAppearance(seat);
    }

    internal bool PrepareArrivingAvatar(CampusAssetWorker worker, uint arrivals)
    {
        DiscardArrivals(~arrivals);

        for (uint pending = arrivals & ~_checkedArrivals; pending != 0; pending &= pending - 1)
        {
            int seat = BitOperations.TrailingZeroCount(pending);
            _checkedArrivals |= 1u << seat;
            CharacterAppearanceState appearance = SchoolDay.AppearanceOnEntry(seat, _visibleRoom);

            if (_animationSeats[seat]?.CanReuseAppearance(appearance) == true)
                continue;

            var request = new AvatarRequest(_details.Roster[seat], appearance);

            // An unchanged outfit can use the normal roster warmup without retaining a second copy.
            if (!_avatars.ContainsKey(seat) && appearance == SchoolDay.Appearance(seat))
                return RequestAvatar(worker, seat, request);

            return RequestArrival(worker, seat, request);
        }

        return false;
    }

    private bool RequestArrival(CampusAssetWorker worker, int seat, AvatarRequest request)
    {
        if (!worker.TryPrepare(request.Prepare, Receive))
            return false;

        request.Worker = worker;
        _arrivalRequests[seat] = request;

        return true;

        void Receive(DetachedAvatar? prepared)
        {
            request.Worker = null;

            if (ReferenceEquals(_arrivalRequests[seat], request))
                request.PreparedArrival = prepared;
            else
                prepared?.Dispose();
        }
    }

    private void DiscardArrivals(uint seats)
    {
        seats &= _checkedArrivals;

        if (seats == 0)
            return;

        // An abandoned approach makes the actor's current outfit eligible again.
        NearbyAvatarsReady = false;
        _checkedArrivals &= ~seats;

        while (seats != 0)
        {
            int seat = BitOperations.TrailingZeroCount(seats);
            _arrivalRequests[seat]?.PreparedArrival?.Dispose();
            _arrivalRequests[seat] = null;
            seats &= seats - 1;
        }
    }

    private DetachedAvatar? TakeArrival(int seat)
    {
        if (_arrivalRequests[seat] is not { } request || !request.Matches(_details.Roster[seat], SchoolDay.Appearance(seat)))
            return null;

        request.Worker?.InstallPrepared();
        _arrivalRequests[seat] = null;

        return request.PreparedArrival;
    }

    internal bool PrepareNextAvatar(CampusAssetWorker worker, int? roomId = null, IReadOnlyList<int>? exits = null, bool adjacentOnly = false)
    {
        int playerSeat = _details.PlayerSeat;

        if (AvatarsReady)
            return false;

        int? nextSeat = null;
        int bestPriority = adjacentOnly && exits is not null ? exits.Count : int.MaxValue;

        foreach ((int seat, CampusActorLocation location) in _world.Locations)
        {
            if (seat == playerSeat || (roomId is { } room && room != location.Room) || !NeedsAvatar(seat))
                continue;

            var priority = 0;

            if (exits is not null)
            {
                // The arriving outfit is ready. The old offscreen outfit would be discarded at the crossing.
                if (location.Room != _visibleRoom && _arrivalRequests[seat]?.PreparedArrival is not null)
                    continue;

                // Keep exit order, then roster order, without walking the entire roster once per door.
                while (priority < exits.Count && priority < bestPriority && exits[priority] != location.Room)
                    priority++;

                if (priority >= bestPriority)
                    continue;
            }

            if (_avatarRequests.TryGetValue(seat, out AvatarRequest? prior) && prior.Finished && prior.Matches(_details.Roster[seat], SchoolDay.Appearance(seat)))
                continue;

            if (worker.Busy)
                return true;

            nextSeat = seat;
            bestPriority = priority;

            if (priority == 0)
                break;
        }

        if (nextSeat is { } selected)
            return RequestAvatar(worker, selected, new AvatarRequest(_details.Roster[selected], SchoolDay.Appearance(selected)));

        if (adjacentOnly)
            NearbyAvatarsReady = true;

        return false;
    }

    private bool RequestAvatar(CampusAssetWorker worker, int seat, AvatarRequest request)
    {
        _avatarRequests[seat] = request;

        if (worker.TryPrepare(request.Prepare, prepared => CachePreparedAvatar(seat, request, prepared)))
        {
            request.Worker = worker;

            return true;
        }

        CachePreparedAvatar(seat, request, null);

        return false;
    }

    private void CachePreparedAvatar(int seat, AvatarRequest request, DetachedAvatar? prepared)
    {
        request.Worker = null;

        bool current = ReferenceEquals(_avatarRequests.GetValueOrDefault(seat), request);

        if (!current || seat == _details.PlayerSeat || !NeedsAvatar(seat) || !_world.Locations.ContainsKey(seat) || !_details.Roster.TryGetValue(seat, out RosterMember? member) || !request.Matches(member, SchoolDay.Appearance(seat)))
        {
            if (current)
                _avatarRequests.Remove(seat);

            prepared?.Dispose();

            return;
        }

        CampusAvatarCheckpoint? animation = _pendingAnimations?.GetValueOrDefault(seat);
        bool replacing = (_pendingReplacements & (1u << seat)) != 0;

        if (!replacing && prepared is null && animation is null)
        {
            SyncAvatar(seat);

            return;
        }

        // The detached rig initializes its animation and hair at the actual spawn pose.
        CampusAvatar? avatar = BuildAvatar(seat, prepared);

        if (avatar is null)
        {
            if (replacing)
            {
                _failedReplacements |= 1u << seat;
                _pendingReplacements &= ~(1u << seat);
                _avatarRequests.Remove(seat);
            }

            return;
        }

        if (replacing)
        {
            avatar.StandingPhaseDegrees = _avatars[seat]!.StandingPhaseDegrees;
            RemoveAvatar(seat);
        }
        else
        {
            _avatarRequests.Remove(seat);
        }

        RegisterAvatar(seat, avatar);
        SyncAvatar(seat);

        if (animation is not null)
            avatar.RestoreCheckpoint(animation);
    }

    private void RefreshMovedAvatar(int actorSeat, CampusActorLocation location, bool changedRoom)
    {
        if (changedRoom)
            RefreshAppearance(actorSeat);
        else if (_animationSeats[actorSeat] is { } avatar && (location.Room == _visibleRoom || avatar.ActorVisible || (_highPoly && avatar.PreparingCampusModel)))
            avatar.Transform = location.Pose;
    }

    private void RefreshMotion(int actorSeat, bool selectGesture)
    {
        if (actorSeat == _details.PlayerSeat && _autoPlayerAvatar is { } playerAvatar)
            ApplyPlayerMotion(playerAvatar, selectGesture);

        if (_animationSeats[actorSeat] is { InTree: true } avatar)
            avatar.ApplyMotion(_world.Motion(actorSeat), selectGesture);
    }

    internal double GestureDuration(int actorSeat, CampusGesture gesture)
    {
        CampusAvatar? avatar = actorSeat == _details.PlayerSeat ? _autoPlayerAvatar : _avatars.GetValueOrDefault(actorSeat);

        return avatar?.GestureDuration(gesture) ?? CampusAvatar.ReadGestureDuration(_details.Roster[actorSeat], gesture);
    }

    private void RegisterAvatar(int seat, CampusAvatar? avatar)
    {
        _avatars.Add(seat, avatar);
        _animationSeats[seat] = avatar;
    }

    private void SyncAvatar(int actorSeat)
    {
        if (actorSeat == _details.PlayerSeat)
            return;

        CampusActorLocation location = _world.Locations[actorSeat];
        Node3D? actorRoot = _visibleActors;

        if (actorRoot is null || !InVisibleRoom(actorSeat, location.Room))
        {
            if (_avatars.GetValueOrDefault(actorSeat) is not { } hidden)
                return;

            hidden.Transform = location.Pose;
            hidden.SetRoomFootwear(location.Room);
            hidden.SetCarryingBag(SchoolDay.CarryingBag(actorSeat));
            hidden.SetRoomVisible(false);
            AttachAvatar(hidden, _highPoly && actorRoot is not null ? actorRoot : this, actorSeat);

            return;
        }

        if (!_avatars.TryGetValue(actorSeat, out CampusAvatar? avatar))
        {
            if (DeferVisibleAvatarAssembly)
                return;

            // A crossing can precede the render frame that installs the completed roster request.
            if (!_highPoly && _avatarRequests.GetValueOrDefault(actorSeat)?.Worker?.InstallPrepared() == true && _avatars.ContainsKey(actorSeat))
                return;

            // A low-detail arrival without a usable rig must be selectable immediately.
            if (_highPoly && HasAssetWorker && (_avatarRequests.GetValueOrDefault(actorSeat) is not { Finished: true } failed || !failed.Matches(_details.Roster[actorSeat], SchoolDay.Appearance(actorSeat))))
                return;

            _avatarRequests.Remove(actorSeat);
            avatar = BuildAvatar(actorSeat, TakeArrival(actorSeat));
            RegisterAvatar(actorSeat, avatar);
        }

        if (avatar is null)
            return;

        avatar.Transform = location.Pose;
        avatar.SetRoomFootwear(location.Room);
        avatar.SetCarryingBag(SchoolDay.CarryingBag(actorSeat));
        AttachAvatar(avatar, actorRoot, actorSeat);
        avatar.SetRoomVisible(!_backgroundSuppressed);
    }

    private void AttachAvatar(CampusAvatar avatar, Node parent, int actorSeat)
    {
        if (avatar.GetParent() is null)
        {
            avatar.ApplyMotion(_world.Motion(actorSeat));
            parent.AddChild(avatar);
        }
        else if (avatar.GetParent() != parent)
        {
            avatar.Reparent(parent, false);
        }
    }

    private CampusAvatar? BuildAvatar(int actorSeat, DetachedAvatar? prepared = null)
    {
        try
        {
            CampusAvatar avatar = prepared?.Actor ?? CampusAvatar.Build(_details.Roster[actorSeat], SchoolDay.Appearance(actorSeat), controlled: false);
            avatar.UsesRosterClock = true;

            if (_standingPhases.Remove(actorSeat, out float previousPhase))
                avatar.StandingPhaseDegrees = previousPhase;

            avatar.Name = $"Classmate{actorSeat}";

            return avatar;
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            var avatarLoadFailureMessage = $"Could not load the campus model for seat {actorSeat + 1}. {error.Message}";
            Assets.Log?.Warn(avatarLoadFailureMessage);

            return null;
        }
    }

    internal void SetManualInteractionActors(IReadOnlySet<int> reserved)
    {
        if (reserved.Count == 0 && _manualIdleActors.Count == 0)
            return;

        foreach ((int seat, CampusAvatar? avatar) in _avatars)
        {
            bool held = reserved.Contains(seat);

            if (avatar is null || (!held && !_manualIdleActors.Contains(seat)) || !avatar.ActorVisible || avatar.GetParent() != _visibleActors)
                continue;

            //55BA10 still advances animations while a manual interaction holds
            //the controllers. Stop gait without stopping gestures or idle motion.
            if (held)
                avatar.SetWalking(false);
            else
                avatar.ApplyMotion(_world.Motion(seat));
        }

        _manualIdleActors.Clear();
        _manualIdleActors.UnionWith(reserved);
    }

    internal readonly record struct ClassmatePick(int? Seat, int PoseCount);
    internal readonly record struct TouchPose(int Seat, Vector3 Feet, Vector3 Head);
    internal readonly record struct TouchTarget(int Seat, float X, float Distance);

    private sealed record DetachedAvatar(CampusAvatar Actor) : IDisposable
    {
        public void Dispose()
        {
            Actor.Free();
        }
    }

    private sealed record AvatarRequest(RosterMember Member, CharacterAppearanceState Appearance)
    {
        private readonly int _generation = Assets.Instance.ClassCacheGeneration;
        private readonly CampusAvatar.Preparation _mode = CampusAvatar.CurrentPreparation;

        internal CampusAssetWorker? Worker { get; set; }
        internal DetachedAvatar? PreparedArrival { get; set; }
        internal bool Finished => Worker is null;

        internal DetachedAvatar Prepare()
        {
            CampusAvatar.Prepared parts = CampusAvatar.Prepare(Member, Appearance, Appearance.Style, _mode);

            return new DetachedAvatar(CampusAvatar.Build(parts, controlled: false));
        }

        internal bool Matches(RosterMember member, CharacterAppearanceState appearance) => ReferenceEquals(Member, member) && Appearance == appearance && _mode == CampusAvatar.CurrentPreparation && _generation == Assets.Instance.ClassCacheGeneration;
    }
}