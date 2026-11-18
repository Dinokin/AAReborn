using System.Buffers.Binary;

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
        private const int OpinionRecordSize = 89;
        internal const int OpinionPayloadSize = OpinionRecordSize - sizeof(int);
        private const int InitialOpinionFlag = 1;
        private const int FirstInitialOpinionFlagOffset = 12;
        private const int SecondInitialOpinionFlagOffset = 13;
        private const int InitialOpinionLevel = 2;

        internal MemberProgress Snapshot(Dictionary<Guid, RelationProgress> relationships, Dictionary<int, Guid> rosterSeats)
        {
            var opinions = new Dictionary<Guid, int[]>();
            var lovers = new Dictionary<Guid, LoverProgress>();
            foreach (var (target, identity) in rosterSeats)
            {
                if (target == Seat)
                    continue;

                byte[] opinion = OpinionEntry(target) ?? CreateInitialOpinion(target);
                opinions.Add(identity, Array.ConvertAll(opinion[sizeof(int)..], flag => (int)flag));
                var lover = ReadLoverProgress(target);
                if (lover.IsLover || lover.DayWord != 0)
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
            if (_romanceLovers.TryGetValue(target, out var lover))
                return new(lover.Lover, lover.LoverDayWord);

            if (_lovers is null || _clearedContacts.Contains(target))
                return new(false, 0);

            int offset = target * ConflictLoverRecordSize;
            int day = BinaryPrimitives.ReadInt32LittleEndian(_lovers.AsSpan(offset + ConflictLoverDayOffset));

            return new(_lovers[offset] != 0, day);
        }

        private static byte[] RestoreLovers(Dictionary<Guid, LoverProgress> saved, Dictionary<Guid, int> seatsByCharacter)
        {
            byte[] restored = new byte[GameSession.SeatCount * ConflictLoverRecordSize];
            foreach (var (identity, lover) in saved)
            {
                if (!seatsByCharacter.TryGetValue(identity, out int seat))
                    continue;

                int offset = seat * ConflictLoverRecordSize;
                restored[offset] = lover.IsLover ? (byte)1 : (byte)0;
                BinaryPrimitives.WriteInt32LittleEndian(restored.AsSpan(offset + ConflictLoverDayOffset), lover.DayWord);
            }

            return restored;
        }

        private static Dictionary<int, byte[]> RestoreOpinions(Dictionary<Guid, int[]> saved, Dictionary<Guid, int> seatsByCharacter)
        {
            var restored = new Dictionary<int, byte[]>();
            foreach (var (identity, opinion) in saved)
            {
                if (!seatsByCharacter.TryGetValue(identity, out int seat))
                    continue;

                byte[] record = new byte[OpinionRecordSize];
                BinaryPrimitives.WriteInt32LittleEndian(record, seat);
                Array.ConvertAll(opinion, flag => (byte)flag).CopyTo(record, sizeof(int));
                restored.Add(seat, record);
            }

            return restored;
        }

        private static byte[] CreateInitialOpinion(int target)
        {
            var opinion = new byte[OpinionRecordSize];
            BinaryPrimitives.WriteInt32LittleEndian(opinion, target);
            opinion[FirstInitialOpinionFlagOffset] = InitialOpinionFlag;
            opinion[SecondInitialOpinionFlagOffset] = InitialOpinionFlag;
            opinion[OpinionRecordSize - sizeof(int)] = InitialOpinionLevel;

            return opinion;
        }
    }
}
