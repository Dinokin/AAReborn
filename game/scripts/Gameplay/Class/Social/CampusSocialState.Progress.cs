namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal ClassProgress CaptureProgress(ClassData classDetails, int planningSeat = -1, CampusSocialStatus? initialStatus = null)
    {
        var members = new Dictionary<Guid, MemberProgress>(classDetails.Roster.Count);
        var rosterSeats = classDetails.Roster.ToDictionary(entry => entry.Key, entry => entry.Value.CharacterId);

        foreach ((int seat, Guid identity) in rosterSeats)
        {
            var relationships = new Dictionary<Guid, RelationProgress>(rosterSeats.Count - 1);

            foreach ((int target, Guid targetIdentity) in rosterSeats)
            {
                if (target != seat)
                    relationships.Add(targetIdentity, _relationships[(seat, target)].Snapshot());
            }

            members.Add(identity, _actors[seat].Snapshot(relationships, rosterSeats, seat == planningSeat ? initialStatus : null));
        }

        return new ClassProgress(InitialDay, NewcomerSeats.ToArray(), members, rosterSeats);
    }

    internal sealed partial class Actor
    {
        internal MemberProgress Snapshot(Dictionary<Guid, RelationProgress> relationships, Dictionary<int, Guid> rosterSeats, CampusSocialStatus? initialStatus)
        {
            var opinions = new Dictionary<Guid, OpinionProgress>(rosterSeats.Count - 1);
            var lovers = new Dictionary<Guid, LoverProgress>();

            foreach ((int target, Guid identity) in rosterSeats)
            {
                if (target == Seat)
                    continue;

                opinions.Add(identity, OpinionEntry(target)?.Copy() ?? OpinionProgress.Initial());
                LoverProgress lover = ReadLoverProgress(target);

                if (lover.Flag != 0 || lover.DayWord != 0)
                    lovers.Add(identity, lover);
            }

            return new MemberProgress(Mood.Snapshot(), (initialStatus ?? Status).Snapshot())
            {
                Relationships = relationships,
                Opinions = opinions,
                Lovers = lovers
            };
        }

        private LoverProgress ReadLoverProgress(int target) => _lovers.GetValueOrDefault(target);

        private static Dictionary<int, OpinionProgress> RestoreOpinions(Dictionary<Guid, OpinionProgress> saved, Dictionary<Guid, int> seatsByCharacter)
        {
            var restored = new Dictionary<int, OpinionProgress>();

            foreach ((Guid identity, OpinionProgress opinion) in saved)
            {
                if (seatsByCharacter.TryGetValue(identity, out int seat))
                    restored.Add(seat, opinion);
            }

            return restored;
        }
    }
}