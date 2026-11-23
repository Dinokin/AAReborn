using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Ui.Campus;

public partial class CampusPopulation : Node3D
{
    private sealed record AvatarRequest(RosterMember Member, CharacterAppearanceState Appearance);

    private CampusWorld _world = null!;
    private AauModuleRuntime? _appearanceModules;
    private readonly Dictionary<int, CampusAvatar?> _avatars = [];
    private readonly Dictionary<int, AvatarRequest> _avatarRequests = [];
    private ClassData _details = null!;
    private int _visibleRoom = -1;
    private Node3D? _visibleActors;
    private int? _markedSeat;

    private CampusSchoolDay SchoolDay => _world.SchoolDay;
    internal CampusSchoolDay? ConfiguredSchoolDay => _world?.SchoolDay;
    internal bool DeferVisibleAvatarAssembly
    {
        get; set;
    }
    internal event Action? PlayerStyleChanged;

    internal void RemoveClassmate(int actorSeat)
    {
        _avatarRequests.Remove(actorSeat);
        RemoveAvatar(actorSeat);
        if (_markedSeat == actorSeat)
        {
            _markedSeat = null;
        }
    }

    internal void RemoveAvatar(int actorSeat)
    {
        if (_avatars.Remove(actorSeat, out var avatar))
            avatar?.QueueFree();
    }

    internal void Configure(ClassData details, CampusWorld world)
    {
        if (_appearanceModules is not null)
            _appearanceModules.LowDetailAppearanceChanged -= RefreshAauStyle;

        _appearanceModules = GameSession.Instance?.Modules;
        if (_appearanceModules is not null)
            _appearanceModules.LowDetailAppearanceChanged += RefreshAauStyle;

        _details = details;
        _world = world;
        world.ActorMoved += RefreshMovedAvatar;
        world.MotionChanged += RefreshMotion;
        world.PeriodAppearanceChanged += RefreshPeriodAppearance;
        world.AutoPlayerRemoved += RefreshRemovedAutoPlayer;
        SchoolDay.AppearanceChanged += RefreshAppearance;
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

        if (_appearanceModules is not null)
            _appearanceModules.LowDetailAppearanceChanged -= RefreshAauStyle;

        foreach (var avatar in _avatars.Values)
        {
            if (avatar is null || avatar.GetParent() is not null)
                continue;

            avatar.Free();
        }
        _avatars.Clear();
        _avatarRequests.Clear();
    }

    internal RosterMember LowDetailMember(int actorSeat, RosterMember member)
    {
        return _appearanceModules?.ApplyLowDetailStyle(actorSeat, member) ?? member;
    }

    private void RefreshAauStyle(int actorSeat)
    {
        _avatarRequests.Remove(actorSeat);
        if (actorSeat == _details.PlayerSeat)
        {
            PlayerStyleChanged?.Invoke();

            return;
        }

        if (_avatars.Remove(actorSeat, out var avatar))
            avatar?.QueueFree();

        if (_world.Locations.ContainsKey(actorSeat))
            SyncAvatar(actorSeat);
    }

    internal int? PickVisibleClassmate(Vector3 origin, Vector3 direction, float nearest)
    {
        int? picked = null;
        foreach (var (seat, avatar) in _avatars)
        {
            if (avatar is null || avatar.GetParent() != _visibleActors || !avatar.IsVisibleInTree())
            {
                continue;
            }

            float distance = avatar.PickDistance(origin, direction);
            if (distance >= nearest)
            {
                continue;
            }

            nearest = distance;
            picked = seat;
        }

        return picked;
    }

    internal bool IsVisibleClassmate(int actorSeat)
    {
        var avatar = _avatars.GetValueOrDefault(actorSeat);

        return avatar is not null && avatar.GetParent() == _visibleActors && avatar.IsVisibleInTree();
    }

    internal void MarkClassmate(int? markedSeat, CampusRing ring = CampusRing.None)
    {
        if (_markedSeat is { } previousMarkedSeat && previousMarkedSeat != markedSeat)
        {
            _avatars.GetValueOrDefault(previousMarkedSeat)?.SetRing(CampusRing.None);
        }

        if (markedSeat is { } currentMarkedSeat)
        {
            _avatars.GetValueOrDefault(currentMarkedSeat)?.SetRing(ring);
        }

        _markedSeat = markedSeat;
    }

    private void RefreshPeriodAppearance()
    {
        foreach (int actorSeat in _world.Locations.Keys)
            RefreshAppearance(actorSeat);
    }

    private void RefreshAppearance(int actorSeat)
    {
        if (_avatars.TryGetValue(actorSeat, out var prior) && prior is null)
        {
            _avatars.Remove(actorSeat);
        }

        if (_avatars.GetValueOrDefault(actorSeat) is { } avatar && avatar.Appearance != SchoolDay.Appearance(actorSeat))
        {
            avatar.QueueFree();
            _avatars.Remove(actorSeat);
        }
        SyncAvatar(actorSeat);
    }

    internal void ShowRoom(int roomId, Node3D actorRoot)
    {
        MarkClassmate(null);
        _visibleRoom = roomId;
        _visibleActors = actorRoot;
        foreach (var seat in _world.Locations.Keys)
        {
            RefreshAppearance(seat);
        }
    }

    internal bool PrepareNextAvatar(CampusAssetWorker worker, int? roomId = null)
    {
        foreach (var (seat, location) in _world.Locations)
        {
            if (seat == _details.PlayerSeat || _avatars.ContainsKey(seat) || (roomId is { } room && room != location.Room))
                continue;

            var member = _details.Roster[seat];
            var appearance = SchoolDay.Appearance(seat);
            if (_avatarRequests.TryGetValue(seat, out var prior) && ReferenceEquals(prior.Member, member) && prior.Appearance == appearance)
                continue;

            var request = new AvatarRequest(member, appearance);
            var styled = LowDetailMember(seat, member);
            if (!worker.TryPrepare(() => CampusAvatar.Prepare(styled, appearance), prepared => CachePreparedAvatar(seat, request, prepared)))
                return false;

            _avatarRequests[seat] = request;

            return true;
        }

        return false;
    }

    private void CachePreparedAvatar(int seat, AvatarRequest request, CampusAvatar.Prepared? prepared)
    {
        if (prepared is null)
            return;

        if (seat == _details.PlayerSeat || _avatars.ContainsKey(seat) || !_world.Locations.ContainsKey(seat) ||
            !ReferenceEquals(_avatarRequests.GetValueOrDefault(seat), request) || !ReferenceEquals(_details.Roster.GetValueOrDefault(seat), request.Member) ||
            SchoolDay.Appearance(seat) != request.Appearance)
        {
            prepared.Dispose();

            return;
        }

        // The detached rig initializes its animation and hair at the actual spawn pose.
        if (BuildAvatar(seat, prepared) is { } avatar)
        {
            _avatarRequests.Remove(seat);
            _avatars.Add(seat, avatar);
            SyncAvatar(seat);
        }
    }

    private void RefreshMovedAvatar(int actorSeat, CampusActorLocation location, bool changedRoom)
    {
        if (changedRoom)
        {
            RefreshAppearance(actorSeat);
        }
        else if (location.Room == _visibleRoom && _avatars.GetValueOrDefault(actorSeat) is { } avatar)
        {
            avatar.Transform = location.Pose;
        }
    }

    private void RefreshMotion(int actorSeat)
    {
        if (actorSeat == _details.PlayerSeat && _autoPlayerAvatar is { } playerAvatar)
        {
            playerAvatar.ApplyMotion(_world.Motion(actorSeat));
        }

        if (_avatars.GetValueOrDefault(actorSeat) is { } avatar && avatar.GetParent() is not null)
        {
            avatar.ApplyMotion(_world.Motion(actorSeat));
        }
    }

    internal double GestureDuration(int actorSeat, CampusGesture gesture)
    {
        var avatar = actorSeat == _details.PlayerSeat ? _autoPlayerAvatar : _avatars.GetValueOrDefault(actorSeat);

        return avatar?.GestureDuration(gesture) ?? CampusAvatar.ReadGestureDuration(_details.Roster[actorSeat], gesture);
    }

    private void SyncAvatar(int actorSeat)
    {
        if (actorSeat == _details.PlayerSeat)
        {
            return;
        }

        var location = _world.Locations[actorSeat];
        var actorRoot = _visibleActors;
        if (actorRoot is null || location.Room != _visibleRoom)
        {
            if (_avatars.GetValueOrDefault(actorSeat) is not { } hidden || hidden.GetParent() is null)
                return;

            hidden.SetRoomFootwear(location.Room);
            hidden.Hide();
            if (hidden.GetParent() != this)
            {
                hidden.Reparent(this, keepGlobalTransform: false);
                hidden.ProcessMode = ProcessModeEnum.Disabled;
            }

            return;
        }
        if (!_avatars.TryGetValue(actorSeat, out var avatar))
        {
            if (DeferVisibleAvatarAssembly)
                return;

            _avatarRequests.Remove(actorSeat);
            avatar = BuildAvatar(actorSeat);
            _avatars.Add(actorSeat, avatar);
        }
        if (avatar is null)
        {
            return;
        }

        avatar.Transform = location.Pose;
        avatar.SetRoomFootwear(location.Room);
        avatar.SetCarryingBag(SchoolDay.CarryingBag(actorSeat));
        avatar.ProcessMode = ProcessModeEnum.Inherit;
        avatar.Show();
        if (avatar.GetParent() is null)
        {
            actorRoot.AddChild(avatar);
        }
        else if (avatar.GetParent() != actorRoot)
        {
            avatar.Reparent(actorRoot, keepGlobalTransform: false);
        }

        avatar.ApplyMotion(_world.Motion(actorSeat));
    }

    private CampusAvatar? BuildAvatar(int actorSeat, CampusAvatar.Prepared? prepared = null)
    {
        try
        {
            var avatar = prepared is null
                ? CampusAvatar.Build(LowDetailMember(actorSeat, _details.Roster[actorSeat]), SchoolDay.Appearance(actorSeat), controlled: false)
                : CampusAvatar.Build(prepared, controlled: false);
            avatar.Name = $"Classmate{actorSeat}";
            avatar.SetMeta("seat", actorSeat);

            return avatar;
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            string avatarLoadFailureMessage = $"Could not load the campus model for seat {actorSeat + 1}. {error.Message}";
            GD.PushWarning(avatarLoadFailureMessage);

            return null;
        }
    }

    private readonly HashSet<int> _manualIdleActors = [];

    internal void SetManualInteractionActors(IReadOnlySet<int> reserved)
    {
        foreach (var (seat, avatar) in _avatars)
        {
            if (avatar is null || avatar.GetParent() != _visibleActors)
            {
                continue;
            }
            //55BA10 still advances animations while a manual interaction holds
            //the controllers. Stop gait without stopping gestures or idle motion.
            if (reserved.Contains(seat))
            {
                avatar.SetWalking(false);
            }
            else if (_manualIdleActors.Contains(seat))
            {
                avatar.ApplyMotion(_world.Motion(seat));
            }
        }
        _manualIdleActors.Clear();
        _manualIdleActors.UnionWith(reserved);
    }
}
