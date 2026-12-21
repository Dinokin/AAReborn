using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using Godot;

namespace AAReborn.Ui.Campus;

internal readonly record struct CampusAnimationPresentation(CampusAvatar? PlayerAvatar, bool AdvancesWhileRoomPaused);

public partial class CampusPopulation : Node3D
{
    internal const int RosterAnimationPriority = 1;
    private readonly CampusAvatar?[] _animationSeats = new CampusAvatar?[GameSession.SeatCount];
    private readonly Dictionary<int, AvatarRequest> _avatarRequests = [];
    private readonly Dictionary<int, CampusAvatar?> _avatars = [];
    private readonly CampusMotion.FrameRequest[] _frames = new CampusMotion.FrameRequest[GameSession.SeatCount];

    private readonly HashSet<int> _manualIdleActors = [];
    private readonly Dictionary<int, float> _standingPhases = [];
    private double _animationTimeRemainder;
    private ClassData _details = null!;
    private int? _markedSeat;
    private Func<CampusAnimationPresentation>? _readAnimationPresentation;
    private Node3D? _visibleActors;
    private int _visibleRoom = -1;

    private CampusWorld _world = null!;

    private CampusSchoolDay SchoolDay => _world.SchoolDay;
    internal CampusSchoolDay? ConfiguredSchoolDay => _world?.SchoolDay;

    internal bool DeferVisibleAvatarAssembly { get; set; }

    internal void RemoveClassmate(int actorSeat)
    {
        _avatarRequests.Remove(actorSeat);
        RemoveAvatar(actorSeat);

        if (_markedSeat == actorSeat)
            _markedSeat = null;
    }

    internal void RemoveAvatar(int actorSeat)
    {
        _animationSeats[actorSeat] = null;
        _standingPhases.Remove(actorSeat);

        if (_avatars.Remove(actorSeat, out CampusAvatar? avatar))
            avatar?.QueueFree();
    }

    internal CampusPopulationCheckpoint CaptureCheckpoint()
    {
        var animations = new Dictionary<int, CampusAvatarCheckpoint>(_avatars.Count);

        foreach ((int seat, CampusAvatar? avatar) in _avatars)
        {
            if (avatar is not null)
                animations.Add(seat, avatar.CaptureCheckpoint());
        }

        return new CampusPopulationCheckpoint(_animationTimeRemainder, animations, new Dictionary<int, float>(_standingPhases), _manualIdleActors.ToArray());
    }

    internal void RestoreCheckpoint(CampusPopulationCheckpoint checkpoint)
    {
        _animationTimeRemainder = checkpoint.AnimationRemainder;
        _standingPhases.Clear();

        foreach ((int seat, float phase) in checkpoint.StandingPhases)
            _standingPhases.Add(seat, phase);

        _manualIdleActors.Clear();
        _manualIdleActors.UnionWith(checkpoint.ManualIdleSeats);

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

    internal void Configure(ClassData details, CampusWorld world, Func<CampusAnimationPresentation>? readAnimationPresentation = null)
    {
        _details = details;
        _world = world;
        _readAnimationPresentation = readAnimationPresentation;
        ProcessPriority = RosterAnimationPriority;
        world.ActorMoved += RefreshMovedAvatar;
        world.MotionChanged += RefreshMotion;
        world.PeriodAppearanceChanged += RefreshPeriodAppearance;
        world.AutoPlayerRemoved += RefreshRemovedAutoPlayer;
        SchoolDay.AppearanceChanged += RefreshAppearance;
    }

    public override void _Process(double delta)
    {
        CampusAnimationPresentation presentation = _readAnimationPresentation?.Invoke() ?? default;

        if (_visibleActors is null || (_visibleActors.ProcessMode == ProcessModeEnum.Disabled && !presentation.AdvancesWhileRoomPaused))
            return;

        uint elapsedMilliseconds = CampusMotion.ElapsedMilliseconds(ref _animationTimeRemainder, delta);
        var count = 0;

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (AnimationAvatar(seat, presentation.PlayerAvatar) is not { } avatar)
                continue;

            _frames[count++] = avatar.PrepareBodyMotion();
        }

        CampusMotion.Submit(_frames.AsSpan(0, count), elapsedMilliseconds);
        GC.KeepAlive(presentation.PlayerAvatar);
        GC.KeepAlive(this);
    }

    private CampusAvatar? AnimationAvatar(int seat, CampusAvatar? playerAvatar)
    {
        CampusAvatar? avatar = seat == _details.PlayerSeat ? playerAvatar : _animationSeats[seat];

        return avatar is { InTree: true } ? avatar : null;
    }

    public override void _ExitTree()
    {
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

        _avatars.Clear();
        Array.Clear(_animationSeats);
        _avatarRequests.Clear();
        _standingPhases.Clear();
    }

    internal int? PickVisibleClassmate(Vector3 origin, Vector3 direction, float nearest)
    {
        int? picked = null;

        foreach ((int seat, CampusAvatar? avatar) in _avatars)
        {
            if (avatar is null || avatar.GetParent() != _visibleActors || !avatar.IsVisibleInTree())
                continue;

            float distance = avatar.PickDistance(origin, direction);

            if (distance >= nearest)
                continue;

            nearest = distance;
            picked = seat;
        }

        return picked;
    }

    internal bool IsVisibleClassmate(int actorSeat) => VisibleClassmate(actorSeat) is not null;

    internal Vector3? SubtitleHeadPosition(int actorSeat) => VisibleClassmate(actorSeat)?.SubtitleHeadPosition;

    private CampusAvatar? VisibleClassmate(int actorSeat)
    {
        CampusAvatar? avatar = _avatars.GetValueOrDefault(actorSeat);

        return avatar is not null && avatar.GetParent() == _visibleActors && avatar.IsVisibleInTree() ? avatar : null;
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

    private void RefreshAppearance(int actorSeat)
    {
        if (_avatars.TryGetValue(actorSeat, out CampusAvatar? prior) && prior is null)
            _avatars.Remove(actorSeat);

        if (_avatars.GetValueOrDefault(actorSeat) is { } avatar && avatar.Appearance != SchoolDay.Appearance(actorSeat))
        {
            _standingPhases[actorSeat] = avatar.StandingPhaseDegrees;
            avatar.QueueFree();
            _avatars.Remove(actorSeat);
            _animationSeats[actorSeat] = null;
        }

        SyncAvatar(actorSeat);
    }

    internal void ShowRoom(int roomId, Node3D actorRoot)
    {
        MarkClassmate(null);
        _visibleRoom = roomId;
        _visibleActors = actorRoot;

        foreach (int seat in _world.Locations.Keys)
            RefreshAppearance(seat);
    }

    internal bool PrepareNextAvatar(CampusAssetWorker worker, int? roomId = null)
    {
        int playerSeat = _details.PlayerSeat;

        if (_avatars.Count == _details.Roster.Count - 1 && !_avatars.ContainsKey(playerSeat))
            return false;

        foreach ((int seat, CampusActorLocation location) in _world.Locations)
        {
            if (seat == playerSeat || _avatars.ContainsKey(seat) || (roomId is { } room && room != location.Room))
                continue;

            RosterMember member = _details.Roster[seat];
            CharacterAppearanceState appearance = SchoolDay.Appearance(seat);

            if (_avatarRequests.TryGetValue(seat, out AvatarRequest? prior) && ReferenceEquals(prior.Member, member) && prior.Appearance == appearance)
            {
                if (!prior.Finished && worker.Busy)
                    return true;

                continue;
            }

            if (worker.Busy)
                return true;

            return RequestAvatar(worker, seat, new AvatarRequest(member, appearance));
        }

        return false;
    }

    private bool RequestAvatar(CampusAssetWorker worker, int seat, AvatarRequest request)
    {
        if (!worker.TryPrepare(() => CampusAvatar.Prepare(request.Member, request.Appearance, request.Appearance.Style), prepared => CachePreparedAvatar(seat, request, prepared)))
            return false;

        _avatarRequests[seat] = request;

        return true;
    }

    private void CachePreparedAvatar(int seat, AvatarRequest request, CampusAvatar.Prepared? prepared)
    {
        request.Finished = true;

        if (prepared is null)
            return;

        if (seat == _details.PlayerSeat || _avatars.ContainsKey(seat) || !_world.Locations.ContainsKey(seat) || !ReferenceEquals(_avatarRequests.GetValueOrDefault(seat), request) || !ReferenceEquals(_details.Roster.GetValueOrDefault(seat), request.Member) || SchoolDay.Appearance(seat) != request.Appearance)
        {
            prepared.Dispose();

            return;
        }

        // The detached rig initializes its animation and hair at the actual spawn pose.
        if (BuildAvatar(seat, prepared) is { } avatar)
        {
            _avatarRequests.Remove(seat);
            RegisterAvatar(seat, avatar);
            SyncAvatar(seat);
        }
    }

    private void RefreshMovedAvatar(int actorSeat, CampusActorLocation location, bool changedRoom)
    {
        if (changedRoom)
            RefreshAppearance(actorSeat);
        else if (_avatars.GetValueOrDefault(actorSeat) is { } avatar)
            avatar.Transform = location.Pose;
    }

    private void RefreshMotion(int actorSeat, bool selectGesture)
    {
        if (actorSeat == _details.PlayerSeat && _autoPlayerAvatar is { } playerAvatar)
            ApplyPlayerMotion(playerAvatar, selectGesture);

        if (_avatars.GetValueOrDefault(actorSeat) is { } avatar && avatar.GetParent() is not null)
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

        if (actorRoot is null || location.Room != _visibleRoom || (_visibleRoom == (int)CampusRoom.Karaoke && !_world.IsKaraokeActorVisible(actorSeat)))
        {
            if (_avatars.GetValueOrDefault(actorSeat) is not { } hidden)
                return;

            hidden.Transform = location.Pose;
            hidden.SetRoomFootwear(location.Room);
            hidden.SetCarryingBag(SchoolDay.CarryingBag(actorSeat));
            hidden.Hide();
            AttachAvatar(hidden, this, actorSeat);

            return;
        }

        if (!_avatars.TryGetValue(actorSeat, out CampusAvatar? avatar))
        {
            if (DeferVisibleAvatarAssembly)
                return;

            _avatarRequests.Remove(actorSeat);
            avatar = BuildAvatar(actorSeat);
            RegisterAvatar(actorSeat, avatar);
        }

        if (avatar is null)
            return;

        avatar.Transform = location.Pose;
        avatar.SetRoomFootwear(location.Room);
        avatar.SetCarryingBag(SchoolDay.CarryingBag(actorSeat));
        avatar.Show();

        AttachAvatar(avatar, actorRoot, actorSeat);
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

    private CampusAvatar? BuildAvatar(int actorSeat, CampusAvatar.Prepared? prepared = null)
    {
        try
        {
            CampusAvatar avatar = prepared is null ? CampusAvatar.Build(_details.Roster[actorSeat], SchoolDay.Appearance(actorSeat), controlled: false) : CampusAvatar.Build(prepared, controlled: false);
            avatar.UsesRosterClock = true;

            if (_standingPhases.Remove(actorSeat, out float previousPhase))
                avatar.StandingPhaseDegrees = previousPhase;

            avatar.Name = $"Classmate{actorSeat}";
            avatar.SetMeta("seat", actorSeat);

            return avatar;
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            var avatarLoadFailureMessage = $"Could not load the campus model for seat {actorSeat + 1}. {error.Message}";
            GD.PushWarning(avatarLoadFailureMessage);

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

            if (avatar is null || (!held && !_manualIdleActors.Contains(seat)) || avatar.GetParent() != _visibleActors)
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

    private sealed record AvatarRequest(RosterMember Member, CharacterAppearanceState Appearance)
    {
        internal bool Finished { get; set; }
    }
}