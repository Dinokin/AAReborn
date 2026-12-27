using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Encounters;
using Godot;
using BitOperations = System.Numerics.BitOperations;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const float ConcealedEncounterNearDistance = 2;
    private const float PublicEncounterNearDistance = 50;
    private const float ConcealedEncounterViewDistance = 18;
    private const float PublicEncounterViewDistance = 180;
    private const float ConcealedEncounterViewAngle = Mathf.Pi / 8;
    private const float PublicEncounterViewAngle = Mathf.Pi / 2;
    private readonly Dictionary<int, int[]> _aggregatePerceivedSeats = [];
    private readonly ObservationActor[] _observationActors = new ObservationActor[GameSession.SeatCount];
    private readonly ObservationParticipants _observationParticipants = new();
    private readonly CampusAiActivity[] _observedActivities = new CampusAiActivity[GameSession.SeatCount];
    private readonly Dictionary<int, PublicReactionView> _publicReactionViews = [];
    private ObservationFrame? _observationFrame;
    private uint _observingSeats;

    internal int RoomOccupants(int roomId)
    {
        return _world.Locations.Keys.Append(_class.PlayerSeat).Distinct().Count(seat => TryTargetLocation(seat, out CampusActorLocation location) && location.Room == roomId);
    }

    // 511240 combines the near and view-cone lists; private rooms (40..60)
    // are excluded by both original collectors, 4EB410 and 4EB5D0.
    internal static bool CanObserveEncounter(Transform3D observer, Transform3D targetPose, bool concealed = false) => EncounterVisibility(observer, targetPose, concealed) != Visibility.Outside;

    private static Visibility EncounterVisibility(Transform3D observer, Transform3D targetPose, bool concealed = false)
    {
        Vector3 direction = targetPose.Origin - observer.Origin;
        float distance = direction.Length();

        if (distance <= (concealed ? ConcealedEncounterNearDistance : PublicEncounterNearDistance))
            return Visibility.Near;

        if (distance > (concealed ? ConcealedEncounterViewDistance : PublicEncounterViewDistance))
            return Visibility.Outside;

        return observer.Basis.Z.AngleTo(direction) <= (concealed ? ConcealedEncounterViewAngle : PublicEncounterViewAngle) ? Visibility.Seen : Visibility.Outside;
    }

    private PublicPerception ReadPublicPerception(int observer)
    {
        var near = new List<int>();
        var seen = new List<int>();
        int[] occupants = OtherRoomSeats(observer, CollectVisible).ToArray();
        near.AddRange(seen);

        return new PublicPerception(occupants, near.ToArray());

        void CollectVisible(int seat, Visibility visibility)
        {
            CollectVisibleSeat(visibility, seat, near, seen);
        }
    }

    private IEnumerable<int> OtherRoomSeats(int observer, Action<int, Visibility>? observe = null)
    {
        if (!TryTargetLocation(observer, out CampusActorLocation actor))
            yield break;

        foreach (int otherSeat in _class.Roster.Keys)
        {
            if (otherSeat == observer || !TryTargetLocation(otherSeat, out CampusActorLocation other) || other.Room != actor.Room)
                continue;

            if (observe is not null && actor.Room is >= 0 and < CampusRoomId.PublicRoomCount)
                observe(otherSeat, EncounterVisibility(actor.Pose, other.Pose));

            yield return otherSeat;
        }
    }

    private static void CollectVisibleSeat(Visibility visibility, int seat, List<int> near, List<int> seen)
    {
        switch (visibility)
        {
            case Visibility.Outside:
                break;
            case Visibility.Near:
                near.Add(seat);

                break;
            case Visibility.Seen:
                seen.Add(seat);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(visibility));
        }
    }

    //55BA10 refreshes physical near/seen and reaction views before the shuffled
    //56E430 task pass, whose task3 handler dispatches572A40 contact.
    private void ObservePublicReactions()
    {
        var count = 0;
        uint capturedSeats = 0;
        _observationParticipants.GatheringSeats = 0;
        Array.Clear(_observationParticipants.Encounters);

        foreach (NpcEncounterState encounter in _npcEncounters.Values)
        {
            CampusEncounterRequest request = encounter.Session.Request;
            _observationParticipants.Encounters[request.InitiatorSeat] ??= encounter;
            _observationParticipants.Encounters[request.RecipientSeat] ??= encounter;
        }

        foreach (Gathering gathering in _gatherings)
        {
            if (gathering.EncounterGroup is not null)
                continue;

            _observationParticipants.GatheringSeats |= 1u << gathering.Initiator;

            foreach (int seat in gathering.Invitees)
                _observationParticipants.GatheringSeats |= 1u << seat;
        }

        foreach ((int seat, RosterMember member) in _class.Roster)
        {
            CampusAiActivity activity = ProjectActivity(seat, _observationParticipants);
            var witnessActivity = new WitnessActivity(activity.PartnerSeat.HasValue && (activity.IsEncounterActive || activity.AiState == (int)CampusAiState.Executing), activity.GestureId == (int)CampusGesture.SoloEncounter);
            _observationActors[count++] = new ObservationActor(seat, TryTargetLocation(seat, out CampusActorLocation location) ? location : null, member.Gender, witnessActivity);
            _observedActivities[seat] = activity;
            capturedSeats |= 1u << seat;
        }

        Span<ObservationActor> actors = _observationActors.AsSpan(0, count);

        _observationFrame ??= new ObservationFrame();
        _observationFrame.Update(actors);

        _publicReactionViews.Clear();
        _conversationReactionViews.Clear();
        _affectionReactionViews.Clear();
        _fightReactionViews.Clear();

        // No controller or module runs during observation. The shuffled action pass and immediate UI reads use live state.
        _observingSeats = capturedSeats;

        try
        {
            for (var index = 0; index < count; index++)
            {
                ref readonly ObservationActor actor = ref actors[index];

                if (actor.Location is { } location)
                    ApplyPublicObservation(actor.Seat, location.Room, _observationFrame.Read(index, location));
                else
                    _social.RefreshActivityOpinions(actor.Seat);
            }
        }
        finally
        {
            _observingSeats = 0;
        }
    }

    private void ApplyPublicObservation(int observer, int room, ObservationView view)
    {
        int[] perceived = view.PerceivedSeats;
        _aggregatePerceivedSeats[observer] = perceived;
        _social.ObservePrivateRoomIntrusions(observer, perceived, room);

        _publicReactions.Observe(observer, perceived);
        _social.RefreshActivityOpinions(observer);

        if (view.PairedSeats.Length != 0)
            ObserveEncounterWitnesses(observer, view.PairedSeats);

        if (view.SoloSeats.Length != 0)
            _social.ObserveSoloEncounterWitnesses(observer, view.SoloSeats);

        if (view.PairedSeats.Length != 0 || _publicSlaps.Count != 0 || _publicConversationReactions.Count != 0 || _manualInterventions.Count != 0)
            ObserveConversationReactions(observer, perceived, view.PairedSeats);

        if (view.PairedSeats.Length != 0)
        {
            ObserveFightReactions(observer, view.PairedSeats);
            ObserveAffectionReactions(observer, view.PairedSeats);
            ObserveMassageWitnesses(observer, view.PairedSeats);
        }

        _publicReactionViews[observer] = view.Reaction;
    }

    private static bool RememberPair(Span<uint> partners, int first, int second)
    {
        if ((partners[first] & (1u << second)) != 0)
            return false;

        partners[first] |= 1u << second;
        partners[second] |= 1u << first;

        return true;
    }

    private sealed class ObservationParticipants
    {
        internal readonly NpcEncounterState?[] Encounters = new NpcEncounterState?[GameSession.SeatCount];
        internal uint GatheringSeats;
    }

    private sealed record PublicReactionView(int Others, int[] Intruders, int[] Occupants);

    private sealed record PublicPerception(int[] OtherRoomSeats, int[] PerceivedSeats);

    private readonly record struct WitnessActivity(bool HasPartnerInAction, bool HasSoloGesture);

    private readonly record struct ObservationActor(int Seat, CampusActorLocation? Location, int Gender, WitnessActivity Activity);

    private sealed record ObservationView(PublicReactionView Reaction, int[] PerceivedSeats, int[] PairedSeats, int[] SoloSeats);

    private sealed class ObservationFrame
    {
        private readonly ObservationActor[] _actors = new ObservationActor[GameSession.SeatCount];
        private readonly Dictionary<int, uint> _rooms = [];
        private readonly ObservationView?[] _views = new ObservationView?[GameSession.SeatCount];
        private int _count;

        internal void Update(ReadOnlySpan<ObservationActor> actors)
        {
            if (actors.SequenceEqual(_actors.AsSpan(0, _count)))
                return;

            uint changed = 0;

            for (var index = 0; index < _count; index++)
            {
                if (index < actors.Length && actors[index].Equals(_actors[index]))
                    continue;

                if (_actors[index].Location is { } previous)
                    changed |= _rooms[previous.Room];
            }

            _rooms.Clear();

            for (var index = 0; index < actors.Length; index++)
            {
                if (actors[index].Location is { } location)
                    _rooms[location.Room] = _rooms.GetValueOrDefault(location.Room) | (1u << index);
            }

            for (var index = 0; index < actors.Length; index++)
            {
                if ((index >= _count || !actors[index].Equals(_actors[index])) && actors[index].Location is { } current)
                    changed |= _rooms[current.Room];
            }

            while (changed != 0)
            {
                _views[BitOperations.TrailingZeroCount(changed)] = null;
                changed &= changed - 1;
            }

            actors.CopyTo(_actors);
            _count = actors.Length;
        }

        internal ObservationView Read(int index, CampusActorLocation location)
        {
            if (_views[index] is { } prepared)
                return prepared;

            uint others = _rooms[location.Room] & ~(1u << index);
            uint near = 0;
            uint seen = 0;

            if (location.Room is >= 0 and < CampusRoomId.PublicRoomCount)
                for (uint remaining = others; remaining != 0; remaining &= remaining - 1)
                {
                    int other = BitOperations.TrailingZeroCount(remaining);

                    switch (EncounterVisibility(location.Pose, _actors[other].Location!.Value.Pose))
                    {
                        case Visibility.Near:
                            near |= 1u << other;

                            break;
                        case Visibility.Seen:
                            seen |= 1u << other;

                            break;
                        case Visibility.Outside:
                            break;
                        default:
                            throw new InvalidOperationException();
                    }
                }

            uint pairs = 0;
            uint solo = 0;
            uint intruders = 0;
            uint properOccupants = 0;
            bool misplaced = CampusRoomRules.WrongGenderRoom(location.Room, _actors[index].Gender);

            for (uint remaining = near | seen; remaining != 0; remaining &= remaining - 1)
            {
                int position = BitOperations.TrailingZeroCount(remaining);
                ref readonly ObservationActor other = ref _actors[position];
                uint bit = 1u << position;

                if (other.Activity.HasPartnerInAction)
                    pairs |= bit;

                if (other.Activity.HasSoloGesture)
                    solo |= bit;

                bool otherMisplaced = CampusRoomRules.WrongGenderRoom(location.Room, other.Gender);

                if (!misplaced && otherMisplaced)
                    intruders |= bit;
                else if (misplaced && !otherMisplaced)
                    properOccupants |= bit;
            }

            var reaction = new PublicReactionView(BitOperations.PopCount(others), Seats(intruders), Seats(properOccupants));

            return _views[index] = new ObservationView(reaction, Seats(near | seen), Seats(pairs), Seats(solo));

            int[] Seats(uint members)
            {
                if (members == 0)
                    return [];

                var seats = new int[BitOperations.PopCount(members)];
                var cursor = 0;

                for (uint remaining = members & near; remaining != 0; remaining &= remaining - 1)
                    seats[cursor++] = _actors[BitOperations.TrailingZeroCount(remaining)].Seat;

                for (uint remaining = members & seen; remaining != 0; remaining &= remaining - 1)
                    seats[cursor++] = _actors[BitOperations.TrailingZeroCount(remaining)].Seat;

                return seats;
            }
        }
    }

    private enum Visibility
    {
        Outside,
        Near,
        Seen
    }
}