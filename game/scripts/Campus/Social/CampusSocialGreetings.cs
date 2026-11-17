internal sealed partial class CampusSocialState
{
    private const int GreetingRecentAge = 1;
    private const int GreetingIgnoreMaximumAge = 2;
    private const int GreetingLoveAxis = 0;
    private const int GreetingLikeAxis = 1;
    private const int GreetingAxisThree = 3;
    private const int GreetingStrongLevel = 0;
    private const int GreetingPositiveLevel = 1;
    private const int GreetingArousedMood = 6;
    private const int GreetingGrievanceOpinion = 6;
    private const int GreetingWitnessOpinion = 7;
    private const int GreetingSingleOtherActor = 1;
    private const int GreetingActiveIdlePose = 1;
    private const int GreetingFirstContactValue = 1;
    private const int GreetingIgnoreValue = 1;
    private const int GreetingMarkerValue = 0;
    private const int GreetingRawAmbience = 0;
    private const int GreetingDefaultAmbience = 6;
    private const int NativeGreetingRoom45 = 45;
    private const int NativeGreetingRoom46 = 46;
    private const int NativeGreetingRoom47 = 47;
    private const int NativeGreetingRoom48 = 48;

    private enum GreetingHistory
    {
        ContactToday = 1,
        MorningContact = 2,
        EncounterWitness = 7,
        MissedDate = 22,
        ClassTogether = 32,
        Intrusion = 58,
        Ignore = 65,
        EncounterPartners = 74,
        LoverEncounterComment = 75,
        AloneEncounterComment = 76,
        ClassTogetherComment = 77,
        SpeakerWitnessComment = 78,
        ListenerWitnessComment = 79,
        IgnoredContact = 80,
    }

    internal int CurrentMoodTokenCount(int seat, int axis)
    {
        return _actors[seat].Mood.CurrentCount(axis);
    }

    internal CampusGreetingSelection SelectGreeting(
        int speakerSeat,
        int listenerSeat,
        ClassData details,
        CampusPeriod period,
        CampusGreetingContext context,
        Func<int>? draw = null)
    {
        var speaker = _actors[speakerSeat];
        var listener = _actors[listenerSeat];
        int love = RelationshipLevel(speakerSeat, listenerSeat, GreetingLoveAxis);
        int like = RelationshipLevel(speakerSeat, listenerSeat, GreetingLikeAxis);
        int axisThree = RelationshipLevel(speakerSeat, listenerSeat, GreetingAxisThree);
        bool positiveAffection = love <= GreetingPositiveLevel || like <= GreetingPositiveLevel;
        bool lover = speaker.HasLover(listenerSeat);
        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? GreetingArousedMood : speaker.Mood.Mode;
        int pairCount = speaker.Status.PairEncounterCount(listenerSeat);
        bool date = speaker.Status.DatePartners.Contains(listenerSeat);

        if (speaker.Opinion(listenerSeat, GreetingGrievanceOpinion))
        {
            return new(CampusGreetingRow.Grievance);
        }

        bool ignored = speaker.Events((int)GreetingHistory.Ignore).Any(
            entry => entry.Class <= GreetingIgnoreMaximumAge && entry.Value == GreetingIgnoreValue && entry.Matches(-1, speakerSeat, listenerSeat));
        if (ignored)
        {
            listener.RecordEvent((int)GreetingHistory.IgnoredContact, GreetingMarkerValue, speakerSeat);

            return new(CampusGreetingRow.Ignore);
        }

        if (speaker.Status.Action(listenerSeat, (int)CampusAction.AskToWear, sent: false).Acceptances != 0)
        {
            return new(CampusGreetingRow.Clothing);
        }

        if (date && details.Weekday == DayOfWeek.Sunday && period == CampusPeriod.BeforeClass)
        {
            var row = context.Room == (int)CampusRoom.Station ? CampusGreetingRow.SundayStationDate : CampusGreetingRow.SundayOtherRoomDate;

            return new(row);
        }

        if (speaker.Status.CompletedIncomingMeetingRoom(listenerSeat) == context.Room)
        {
            speaker.Status.ConsumeReceivedMeetings(listenerSeat);

            return new(CampusGreetingRow.Meeting);
        }

        if (context.WasFollowing)
        {
            return new(CampusGreetingRow.Meeting);
        }

        var candidates = new List<CampusGreetingRow>();
        if ((context.ObservationPose || context.IdlePose == GreetingActiveIdlePose) && positiveAffection)
        {
            candidates.Add(CampusGreetingRow.Pose);
        }

        var missedDate = speaker.Events((int)GreetingHistory.MissedDate).LastOrDefault(
            entry => entry.Matches(listenerSeat, speakerSeat));
        if (missedDate is { RuntimeValue: 0 })
        {
            candidates.Add(CampusGreetingRow.MissedDate);
        }

        bool firstContact = speaker.Events((int)GreetingHistory.ContactToday).Any(
            entry => entry.Matches(listenerSeat) && entry.Value == GreetingFirstContactValue);
        if (period == CampusPeriod.BeforeClass && positiveAffection && firstContact)
        {
            candidates.Add(CampusGreetingRow.FirstMorningContact);
        }

        AppendLoverEncounterGreeting(
            speaker,
            listener,
            lover,
            candidates);

        int ambience = AmbienceCategorySource?.Invoke() ?? GreetingDefaultAmbience;
        if (context.OtherRoomSeats.Count == GreetingSingleOtherActor && pairCount != 0 && mood == GreetingArousedMood && ambience == GreetingRawAmbience && !RecentGreetingHistory(speakerSeat, GreetingHistory.AloneEncounterComment, listenerSeat))
        {
            candidates.Add(CampusGreetingRow.AloneAfterEncounter);
        }

        AppendClassTogetherGreetings(speakerSeat, listenerSeat, candidates);

        bool perceivedEncounter = context.PerceivedSeats.Any(
            seat => AiActivity(seat).F79);
        if (perceivedEncounter)
        {
            candidates.Add(CampusGreetingRow.PerceivedEncounter);
        }

        if (GreetingPrivateRoom(context.Room, listener.Gender))
        {
            var intrusions = speaker.Events((int)GreetingHistory.Intrusion).Where(
                entry => entry.Class == 0 && entry.Matches(listenerSeat));
            bool clothed = intrusions.Any(
                entry => entry.Value == 1);
            bool unclothed = intrusions.Any(
                entry => entry.Value == 0);
            if (clothed)
            {
                candidates.Add(CampusGreetingRow.ClothedIntrusion);
            }
            if (unclothed)
            {
                candidates.Add(CampusGreetingRow.UnclothedIntrusion);
            }
        }

        if (like <= GreetingPositiveLevel && !lover && pairCount == 0)
        {
            if (RecentGreetingHistory(listenerSeat, GreetingHistory.EncounterWitness, speakerSeat) && !RecentGreetingHistory(speakerSeat, GreetingHistory.ListenerWitnessComment, listenerSeat))
            {
                candidates.Add(CampusGreetingRow.ListenerWitness);
            }
            if (RecentGreetingHistory(speakerSeat, GreetingHistory.EncounterWitness, listenerSeat) && !RecentGreetingHistory(speakerSeat, GreetingHistory.SpeakerWitnessComment, listenerSeat))
            {
                candidates.Add(CampusGreetingRow.SpeakerWitness);
            }
        }

        draw ??= Draw;
        if (candidates.Count != 0)
        {
            Shuffle(
                candidates,
                draw);
            var row = candidates[0];
            CommitGreeting(
                speaker,
                listenerSeat,
                row,
                missedDate);

            return new(row);
        }

        if (context.Startled)
        {
            candidates.Add(CampusGreetingRow.Startled);
        }
        if (speaker.Status.HasUnprocessedOutgoingEncounterAgreement(listenerSeat))
        {
            candidates.Add(CampusGreetingRow.EncounterAgreement);
        }
        if (date)
        {
            candidates.Add(CampusGreetingRow.DatePromise);
        }
        if (love == GreetingStrongLevel)
        {
            if (lover)
            {
                candidates.Add(CampusGreetingRow.LoverLoveFirst);
                candidates.Add(CampusGreetingRow.LoverLoveSecond);
                candidates.Add(CampusGreetingRow.LoverLoveThird);
                candidates.Add(CampusGreetingRow.LoverLoveFourth);
            }
            candidates.Add(CampusGreetingRow.StrongLove);
        }
        if (like == GreetingStrongLevel)
        {
            candidates.Add(CampusGreetingRow.StrongLike);
        }
        if (axisThree == GreetingStrongLevel)
        {
            candidates.Add(CampusGreetingRow.StrongAxisThree);
        }
        if (axisThree > GreetingPositiveLevel && mood is >= 0 and <= GreetingArousedMood)
        {
            var row = (CampusGreetingRow)((int)CampusGreetingRow.MoodZero + mood);
            candidates.Add(row);
        }

        if (candidates.Count == 0)
        {
            return new(CampusGreetingRow.Neutral);
        }

        Shuffle(
            candidates,
            draw);

        return new(candidates[0], context.Startled);
    }

    private bool RecentGreetingHistory(int owner, GreetingHistory history, int seat)
    {
        int type = (int)history;

        return HasHistorySeat(
            owner,
            type,
            GreetingRecentAge,
            seat);
    }

    private void AppendLoverEncounterGreeting(
        Actor speaker,
        Actor listener,
        bool lover,
        List<CampusGreetingRow> candidates)
    {
        if (!lover || RecentGreetingHistory(speaker.Seat, GreetingHistory.EncounterWitness, listener.Seat) || speaker.Opinion(listener.Seat, GreetingWitnessOpinion) || RecentGreetingHistory(speaker.Seat, GreetingHistory.LoverEncounterComment, listener.Seat))
        {
            return;
        }

        var latest = listener.Events((int)GreetingHistory.EncounterPartners).LastOrDefault();
        if (latest is null)
        {
            return;
        }

        foreach (byte seat in latest.Seats)
        {
            if (seat != speaker.Seat && _actors.TryGetValue(seat, out var third) && !(third.HasLover(speaker.Seat) && third.HasLover(listener.Seat)))
            {
                candidates.Add(CampusGreetingRow.LoverEncounter);

                return;
            }
        }
    }

    private void AppendClassTogetherGreetings(int speakerSeat, int listenerSeat, List<CampusGreetingRow> candidates)
    {
        var speaker = _actors[speakerSeat];
        var listener = _actors[listenerSeat];
        int love = RelationshipLevel(speakerSeat, listenerSeat, GreetingLoveAxis);
        if (speaker.HasLover(listenerSeat) || love == GreetingStrongLevel || RecentGreetingHistory(speakerSeat, GreetingHistory.ClassTogetherComment, listenerSeat))
        {
            return;
        }

        var recent = listener.Events((int)GreetingHistory.ClassTogether).LastOrDefault(
            entry => entry.Class <= GreetingRecentAge);
        if (recent is null)
        {
            return;
        }

        foreach (byte seat in recent.Seats)
        {
            if (seat != speakerSeat && _actors.TryGetValue(seat, out var companion) && companion.Gender != listener.Gender)
            {
                candidates.Add(CampusGreetingRow.ClassTogether);
            }
        }
    }

    private static bool GreetingPrivateRoom(int room, int listenerGender)
    {
        return listenerGender == 1
            ? room is (int)CampusRoom.MaleLockerRoom or (int)CampusRoom.MaleShower or (int)CampusRoom.MaleRestroom or NativeGreetingRoom45 or NativeGreetingRoom47
            : room is (int)CampusRoom.FemaleLockerRoom or (int)CampusRoom.FemaleShower or (int)CampusRoom.FemaleRestroom or NativeGreetingRoom46 or NativeGreetingRoom48;
    }

    private static void CommitGreeting(
        Actor speaker,
        int listenerSeat,
        CampusGreetingRow row,
        CampusSocialEvent? missedDate)
    {
        GreetingHistory? marker = row switch
        {
            CampusGreetingRow.FirstMorningContact => GreetingHistory.MorningContact,
            CampusGreetingRow.LoverEncounter => GreetingHistory.LoverEncounterComment,
            CampusGreetingRow.AloneAfterEncounter => GreetingHistory.AloneEncounterComment,
            CampusGreetingRow.ClassTogether => GreetingHistory.ClassTogetherComment,
            CampusGreetingRow.ListenerWitness => GreetingHistory.ListenerWitnessComment,
            CampusGreetingRow.SpeakerWitness => GreetingHistory.SpeakerWitnessComment,
            CampusGreetingRow.Grievance or CampusGreetingRow.Ignore or CampusGreetingRow.Clothing or CampusGreetingRow.SundayStationDate or CampusGreetingRow.Meeting or CampusGreetingRow.Pose or CampusGreetingRow.MissedDate or CampusGreetingRow.PerceivedEncounter or CampusGreetingRow.ClothedIntrusion or CampusGreetingRow.UnclothedIntrusion or CampusGreetingRow.Startled or CampusGreetingRow.EncounterAgreement or CampusGreetingRow.DatePromise or CampusGreetingRow.LoverLoveFirst or CampusGreetingRow.LoverLoveSecond or CampusGreetingRow.LoverLoveThird or CampusGreetingRow.LoverLoveFourth or CampusGreetingRow.StrongLove or CampusGreetingRow.StrongLike or CampusGreetingRow.StrongAxisThree or CampusGreetingRow.MoodZero or CampusGreetingRow.MoodOne or CampusGreetingRow.MoodTwo or CampusGreetingRow.MoodThree or CampusGreetingRow.MoodFour or CampusGreetingRow.MoodFive or CampusGreetingRow.MoodSix or CampusGreetingRow.Neutral or CampusGreetingRow.SundayOtherRoomDate => null,
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };
        if (row == CampusGreetingRow.MissedDate)
        {
            speaker.Status.ConsumeMissedDateGreeting(missedDate!);
        }
        if (marker is { } history)
        {
            speaker.RecordEvent((int)history, GreetingMarkerValue, listenerSeat);
        }
    }
}
