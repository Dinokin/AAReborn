internal sealed partial class CampusSocialState
{
    private const int GreetingRecentAge = 1;
    private const int GreetingIgnoreMaximumAge = 2;
    private const int GreetingLoveAxis = 0;
    private const int GreetingLikeAxis = 1;
    private const int GreetingHateAxis = 3;
    private const int GreetingStrongLevel = 0;
    private const int GreetingPositiveLevel = 1;
    private const int GreetingArousedMood = 6;
    private const int GreetingGrievanceOpinion = 6;
    private const int GreetingWitnessOpinion = 7;
    private const int GreetingSingleOtherActor = 1;
    private const int GreetingFirstContactValue = 1;
    private const int GreetingIgnoreValue = 1;
    private const int GreetingMarkerValue = 0;
    private const int GreetingRawAmbience = 0;
    private const int GreetingDefaultAmbience = 6;
    private const int GreetingMaleShowerStallRoom = 45;
    private const int GreetingFemaleShowerStallRoom = 46;
    private const int GreetingMaleToiletStallRoom = 47;
    private const int GreetingFemaleToiletStallRoom = 48;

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

    internal int CurrentMoodTokenCount(int actorSeat, int moodAxis)
    {
        return _actors[actorSeat].Mood.CurrentCount(moodAxis);
    }

    internal CampusGreetingSelection SelectGreeting(
        int speakerSeat,
        int listenerSeat,
        ClassData details,
        CampusPeriod period,
        CampusGreetingContext greetingContext,
        Func<int>? draw = null)
    {
        var speaker = _actors[speakerSeat];
        var listener = _actors[listenerSeat];
        int love = RelationshipLevel(speakerSeat, listenerSeat, GreetingLoveAxis);
        int like = RelationshipLevel(speakerSeat, listenerSeat, GreetingLikeAxis);
        int hateLevel = RelationshipLevel(speakerSeat, listenerSeat, GreetingHateAxis);
        bool positiveAffection = love <= GreetingPositiveLevel || like <= GreetingPositiveLevel;
        bool lover = speaker.HasLover(listenerSeat);
        int speakerMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? GreetingArousedMood : speaker.Mood.Mode;
        int pairCount = speaker.Status.PairEncounterCount(listenerSeat);
        bool date = speaker.Status.DatePartners.Contains(listenerSeat);

        if (speaker.Opinion(listenerSeat, GreetingGrievanceOpinion))
        {
            return new(CampusGreetingRow.Grievance);
        }

        bool hasAcceptedIgnoreRequest = speaker.Events((int)GreetingHistory.Ignore).Any(
            ignoreRequestEvent => ignoreRequestEvent.Class <= GreetingIgnoreMaximumAge && ignoreRequestEvent.Payload == GreetingIgnoreValue && ignoreRequestEvent.Matches(-1, speakerSeat, listenerSeat));
        if (hasAcceptedIgnoreRequest)
        {
            listener.RecordEvent((int)GreetingHistory.IgnoredContact, GreetingMarkerValue, speakerSeat);

            return new(CampusGreetingRow.Ignore);
        }

        if (speaker.Status.ActionHistory(listenerSeat, (int)CampusAction.AskToWear, sent: false).Acceptances != 0)
        {
            return new(CampusGreetingRow.Clothing);
        }

        if (date && details.Weekday == DayOfWeek.Sunday && period == CampusPeriod.BeforeClass)
        {
            var sundayDateGreetingRow = greetingContext.Room == (int)CampusRoom.Station ? CampusGreetingRow.SundayStationDate : CampusGreetingRow.SundayOtherRoomDate;

            return new(sundayDateGreetingRow);
        }

        if (speaker.Status.CompletedIncomingMeetingRoom(listenerSeat) == greetingContext.Room)
        {
            speaker.Status.ConsumeReceivedMeetings(listenerSeat);

            return new(CampusGreetingRow.Meeting);
        }

        if (greetingContext.WasFollowing)
        {
            return new(CampusGreetingRow.Meeting);
        }

        var candidates = new List<CampusGreetingRow>();
        if ((greetingContext.ObservationPose || greetingContext.IdlePose == IdleGreetingPhase.Observation) && positiveAffection)
        {
            candidates.Add(CampusGreetingRow.Pose);
        }

        var lastMissedDateEvent = speaker.Events((int)GreetingHistory.MissedDate).LastOrDefault(
            missedDateEvent => missedDateEvent.Matches(listenerSeat, speakerSeat));
        if (lastMissedDateEvent is { RuntimeValue: 0 })
        {
            candidates.Add(CampusGreetingRow.MissedDate);
        }

        bool hasContactCountOne = speaker.Events((int)GreetingHistory.ContactToday).Any(
            contactEvent => contactEvent.Matches(listenerSeat) && contactEvent.Payload == GreetingFirstContactValue);
        if (period == CampusPeriod.BeforeClass && positiveAffection && hasContactCountOne)
        {
            candidates.Add(CampusGreetingRow.FirstMorningContact);
        }

        AppendLoverEncounterGreeting(
            speaker,
            listener,
            lover,
            candidates);

        int ambience = AmbienceCategorySource?.Invoke() ?? GreetingDefaultAmbience;
        if (greetingContext.OtherRoomSeats.Count == GreetingSingleOtherActor && pairCount != 0 && speakerMood == GreetingArousedMood && ambience == GreetingRawAmbience && !RecentGreetingHistory(speakerSeat, GreetingHistory.AloneEncounterComment, listenerSeat))
        {
            candidates.Add(CampusGreetingRow.AloneAfterEncounter);
        }

        AppendClassTogetherGreetings(speakerSeat, listenerSeat, candidates);

        bool perceivedEncounter = greetingContext.PerceivedSeats.Any(
            seat => AiActivity(seat).IsEncounterActive);
        if (perceivedEncounter)
        {
            candidates.Add(CampusGreetingRow.PerceivedEncounter);
        }

        if (GreetingPrivateRoom(greetingContext.Room, listener.Gender))
        {
            var currentIntrusionEvents = speaker.Events((int)GreetingHistory.Intrusion).Where(
                intrusionEvent => intrusionEvent.Class == 0 && intrusionEvent.Matches(listenerSeat));
            bool hasNonDressedObserverIntrusion = currentIntrusionEvents.Any(
                intrusionEvent => intrusionEvent.Payload == 1);
            bool hasDressedObserverIntrusion = currentIntrusionEvents.Any(
                intrusionEvent => intrusionEvent.Payload == 0);
            if (hasNonDressedObserverIntrusion)
            {
                candidates.Add(CampusGreetingRow.NonDressedObserverIntrusion);
            }
            if (hasDressedObserverIntrusion)
            {
                candidates.Add(CampusGreetingRow.DressedObserverIntrusion);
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
            var selectedContextGreetingRow = candidates[0];
            CommitGreeting(
                speaker,
                listenerSeat,
                selectedContextGreetingRow,
                lastMissedDateEvent);

            return new(selectedContextGreetingRow);
        }

        if (greetingContext.Startled)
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
        if (hateLevel == GreetingStrongLevel)
        {
            candidates.Add(CampusGreetingRow.StrongHate);
        }
        if (hateLevel > GreetingPositiveLevel && speakerMood is >= 0 and <= GreetingArousedMood)
        {
            var moodGreetingRow = (CampusGreetingRow)((int)CampusGreetingRow.EnergeticMood + speakerMood);
            candidates.Add(moodGreetingRow);
        }

        if (candidates.Count == 0)
        {
            return new(CampusGreetingRow.Neutral);
        }

        Shuffle(
            candidates,
            draw);

        return new(candidates[0], greetingContext.Startled);
    }

    private bool RecentGreetingHistory(int ownerSeat, GreetingHistory history, int participantSeat)
    {
        int historyType = (int)history;

        return HasHistorySeat(
            ownerSeat,
            historyType,
            GreetingRecentAge,
            participantSeat);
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

        var lastEncounterEvent = listener.Events((int)GreetingHistory.EncounterPartners).LastOrDefault();
        if (lastEncounterEvent is null)
        {
            return;
        }

        foreach (byte encounterPartnerSeat in lastEncounterEvent.Seats)
        {
            if (encounterPartnerSeat != speaker.Seat && _actors.TryGetValue(encounterPartnerSeat, out var encounterPartnerActor) && !(encounterPartnerActor.HasLover(speaker.Seat) && encounterPartnerActor.HasLover(listener.Seat)))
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

        var lastRecentClassEvent = listener.Events((int)GreetingHistory.ClassTogether).LastOrDefault(
            classTogetherEvent => classTogetherEvent.Class <= GreetingRecentAge);
        if (lastRecentClassEvent is null)
        {
            return;
        }

        foreach (byte classmateSeat in lastRecentClassEvent.Seats)
        {
            if (classmateSeat != speakerSeat && _actors.TryGetValue(classmateSeat, out var companion) && companion.Gender != listener.Gender)
            {
                candidates.Add(CampusGreetingRow.ClassTogether);
            }
        }
    }

    private static bool GreetingPrivateRoom(int roomId, int listenerGender)
    {
        return listenerGender == 1
            ? roomId is (int)CampusRoom.MaleLockerRoom or (int)CampusRoom.MaleShower or (int)CampusRoom.MaleRestroom or GreetingMaleShowerStallRoom or GreetingMaleToiletStallRoom
            : roomId is (int)CampusRoom.FemaleLockerRoom or (int)CampusRoom.FemaleShower or (int)CampusRoom.FemaleRestroom or GreetingFemaleShowerStallRoom or GreetingFemaleToiletStallRoom;
    }

    private static void CommitGreeting(
        Actor speaker,
        int listenerSeat,
        CampusGreetingRow greetingRow,
        CampusSocialEvent? missedDate)
    {
        GreetingHistory? marker = greetingRow switch
        {
            CampusGreetingRow.FirstMorningContact => GreetingHistory.MorningContact,
            CampusGreetingRow.LoverEncounter => GreetingHistory.LoverEncounterComment,
            CampusGreetingRow.AloneAfterEncounter => GreetingHistory.AloneEncounterComment,
            CampusGreetingRow.ClassTogether => GreetingHistory.ClassTogetherComment,
            CampusGreetingRow.ListenerWitness => GreetingHistory.ListenerWitnessComment,
            CampusGreetingRow.SpeakerWitness => GreetingHistory.SpeakerWitnessComment,
            CampusGreetingRow.Grievance or CampusGreetingRow.Ignore or CampusGreetingRow.Clothing or CampusGreetingRow.SundayStationDate or CampusGreetingRow.Meeting or CampusGreetingRow.Pose or CampusGreetingRow.MissedDate or CampusGreetingRow.PerceivedEncounter or CampusGreetingRow.NonDressedObserverIntrusion or CampusGreetingRow.DressedObserverIntrusion or CampusGreetingRow.Startled or CampusGreetingRow.EncounterAgreement or CampusGreetingRow.DatePromise or CampusGreetingRow.LoverLoveFirst or CampusGreetingRow.LoverLoveSecond or CampusGreetingRow.LoverLoveThird or CampusGreetingRow.LoverLoveFourth or CampusGreetingRow.StrongLove or CampusGreetingRow.StrongLike or CampusGreetingRow.StrongHate or CampusGreetingRow.EnergeticMood or CampusGreetingRow.EmbarrassedMood or CampusGreetingRow.JealousMood or CampusGreetingRow.AngryMood or CampusGreetingRow.SadMood or CampusGreetingRow.RelaxedMood or CampusGreetingRow.ArousedMood or CampusGreetingRow.Neutral or CampusGreetingRow.SundayOtherRoomDate => null,
            _ => throw new ArgumentOutOfRangeException(nameof(greetingRow)),
        };
        if (greetingRow == CampusGreetingRow.MissedDate)
        {
            speaker.Status.ConsumeMissedDateGreeting(missedDate!);
        }
        if (marker is { } history)
        {
            speaker.RecordEvent((int)history, GreetingMarkerValue, listenerSeat);
        }
    }
}
