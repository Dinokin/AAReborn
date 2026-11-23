namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal ClassProgress CaptureProgress(ClassData classDetails)
    {
        var members = new Dictionary<Guid, MemberProgress>();
        var rosterSeats = classDetails.Roster.ToDictionary(entry => entry.Key, entry => entry.Value.CharacterId);
        foreach (var (seat, identity) in rosterSeats)
        {
            var relationships = new Dictionary<Guid, RelationProgress>();
            foreach (var (target, targetIdentity) in rosterSeats)
            {
                if (target != seat)
                    relationships.Add(targetIdentity, _relationships[(seat, target)].Snapshot());
            }

            members.Add(identity, _actors[seat].Snapshot(relationships, rosterSeats));
        }

        return new(InitialDay, NewcomerSeats.ToArray(), members, rosterSeats);
    }

    internal sealed partial class Actor
    {
        internal MemberProgress Snapshot(Dictionary<Guid, RelationProgress> relationships, Dictionary<int, Guid> rosterSeats)
        {
            var opinions = new Dictionary<Guid, OpinionProgress>();
            var lovers = new Dictionary<Guid, LoverProgress>();
            foreach (var (target, identity) in rosterSeats)
            {
                if (target == Seat)
                    continue;

                var opinion = OpinionEntry(target);
                opinions.Add(identity, opinion is null ? OpinionProgress.Initial() : opinion with { Fields = (byte[])opinion.Fields.Clone() });
                var lover = ReadLoverProgress(target);
                if (lover.Flag != 0 || lover.DayWord != 0)
                    lovers.Add(identity, lover);
            }

            return new(Mood.Snapshot(), Status.Snapshot())
            {
                Relationships = relationships,
                Opinions = opinions,
                Lovers = lovers
            };
        }

        private LoverProgress ReadLoverProgress(int target)
        {
            return _lovers.GetValueOrDefault(target);
        }

        private static Dictionary<int, OpinionProgress> RestoreOpinions(Dictionary<Guid, OpinionProgress> saved, Dictionary<Guid, int> seatsByCharacter)
        {
            var restored = new Dictionary<int, OpinionProgress>();
            foreach (var (identity, opinion) in saved)
                if (seatsByCharacter.TryGetValue(identity, out int seat))
                    restored.Add(seat, opinion);

            return restored;
        }
    }
}
