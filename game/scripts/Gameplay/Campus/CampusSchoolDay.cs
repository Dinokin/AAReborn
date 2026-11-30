using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Campus;

// Transient world state, separate from the persistent card and wardrobe records.
internal sealed class CampusSchoolDay(ClassData details)
{
    private const int FinalCycleDay = 42;
    private const int MalePrivateShower = 45;
    private const int FemalePrivateShower = 46;

    private sealed class Student
    {
        internal int Outfit;
        internal bool Ready;
        internal bool Bag;
        internal bool VisitedClassroom;
        internal bool OutingAbsent;
        internal int Room = -1;
        internal ClothingPreviewState Clothing = ClothingPreviewState.Dressed;
        internal int? Skirt;
        internal DeferredStyle? PendingStyle;
    }

    private sealed record DeferredStyle(AauMemberAppearance? Style);

    private readonly Dictionary<int, Student> _students = details.Roster.Keys.ToDictionary(
        seat => seat,
        _ => new Student());
    internal event Action<int>? AppearanceChanged;
    internal event Action<int>? ModuleAppearanceChanged;

    internal CampusPeriod Period
    {
        get;
        private set;
    } = CampusPeriod.BeforeClass;

    internal CampusSchoolDayCheckpoint CaptureCheckpoint()
    {
        var students = new Dictionary<int, CampusStudentCheckpoint>(_students.Count);
        foreach (var (seat, student) in _students)
        {
            students.Add(seat, new((WardrobeSlot)student.Outfit, student.Clothing, student.Room)
            {
                Skirt = student.Skirt,
                Ready = student.Ready,
                Bag = student.Bag,
                VisitedClassroom = student.VisitedClassroom,
                OutingAbsent = student.OutingAbsent
            });
        }

        return new(Period, students);
    }

    internal void RestoreCheckpoint(CampusSchoolDayCheckpoint checkpoint)
    {
        Period = checkpoint.Period;
        foreach (var (seat, saved) in checkpoint.Students)
        {
            if (!_students.TryGetValue(seat, out var student))
                continue;

            student.Outfit = (int)saved.Outfit;
            student.Clothing = saved.Clothing;
            student.Room = saved.Room;
            student.Skirt = saved.Skirt;
            student.Ready = saved.Ready;
            student.Bag = saved.Bag;
            student.VisitedClassroom = saved.VisitedClassroom;
            student.OutingAbsent = saved.OutingAbsent;
        }
    }

    internal int Outfit(int actorSeat)
    {
        return _students.GetValueOrDefault(actorSeat)?.Outfit ?? (int)WardrobeSlot.Uniform;
    }

    internal CampusSchoolDay CaptureForPlanning(ClassData roster)
    {
        var copy = new CampusSchoolDay(roster) { Period = Period };
        foreach (var (seat, student) in _students)
        {
            var captured = copy._students[seat];
            captured.Outfit = student.Outfit;
            captured.Ready = student.Ready;
            captured.VisitedClassroom = student.VisitedClassroom;
            captured.Clothing = student.Clothing;
            captured.Room = student.Room;
        }

        return copy;
    }

    internal bool HasStudent(int actorSeat)
    {
        return _students.ContainsKey(actorSeat);
    }

    internal CharacterAppearanceState Appearance(int actorSeat)
    {
        var student = _students[actorSeat];
        if (student.PendingStyle is { } pending)
            return new((WardrobeSlot)student.Outfit, student.Clothing, pending.Style, student.Skirt) { UseStoredStyle = true };

        return new((WardrobeSlot)student.Outfit, student.Clothing, details.Roster[actorSeat].ActiveAauAppearance, student.Skirt);
    }

    internal CharacterAppearanceState AppearanceOnEntry(int actorSeat, int roomId)
    {
        var appearance = Appearance(actorSeat);

        return _students[actorSeat].Room == roomId ? appearance : appearance with { Clothing = RoomClothing(actorSeat, roomId), Skirt = null };
    }

    internal int Room(int actorSeat)
    {
        return _students[actorSeat].Room;
    }

    internal bool Ready(int actorSeat)
    {
        return _students.GetValueOrDefault(actorSeat)?.Ready ?? true;
    }

    internal ClothingPreviewState ClothingState(int actorSeat)
    {
        return _students[actorSeat].Clothing;
    }

    internal void SetClothingState(int actorSeat, ClothingPreviewState clothing, bool fromModule = false)
    {
        var student = _students[actorSeat];
        student.Clothing = clothing;
        student.Skirt = null;
        AppearanceChanged?.Invoke(actorSeat);
        if (fromModule)
            ModuleAppearanceChanged?.Invoke(actorSeat);
    }

    internal void SetSkirtState(int actorSeat, int skirt)
    {
        _students[actorSeat].Skirt = skirt;
        AppearanceChanged?.Invoke(actorSeat);
        ModuleAppearanceChanged?.Invoke(actorSeat);
    }

    internal void RefreshAppearance(int actorSeat)
    {
        if (!_students.TryGetValue(actorSeat, out var student))
            return;

        student.Skirt = null;
        student.PendingStyle = null;
        AppearanceChanged?.Invoke(actorSeat);
        ModuleAppearanceChanged?.Invoke(actorSeat);
    }

    internal void DeferStyle(int actorSeat, AauMemberAppearance? previous)
    {
        if (_students.TryGetValue(actorSeat, out var student))
            student.PendingStyle ??= new(previous);
    }

    internal void RestoreRoomClothing(int actorSeat)
    {
        var student = _students[actorSeat];
        student.Clothing = RoomClothing(actorSeat, student.Room);
        student.Skirt = null;
        AppearanceChanged?.Invoke(actorSeat);
    }

    internal bool CarryingBag(int actorSeat)
    {
        return _students.GetValueOrDefault(actorSeat)?.Bag == true;
    }

    internal bool HasVisitedClassroom(int actorSeat)
    {
        return _students.GetValueOrDefault(actorSeat)?.VisitedClassroom == true;
    }

    internal void RecordClassroomVisit(int actorSeat)
    {
        _students[actorSeat].VisitedClassroom = true;
    }

    internal void MarkOutingAbsence(int actorSeat)
    {
        _students[actorSeat].OutingAbsent = true;
    }

    internal bool IsAbsentFromOuting(int actorSeat)
    {
        return _students[actorSeat].OutingAbsent;
    }

    internal IReadOnlySet<int> TakeOutingAbsences()
    {
        var absentSeats = new HashSet<int>();
        foreach (var (seat, student) in _students)
        {
            if (!student.OutingAbsent)
                continue;

            absentSeats.Add(seat);
            student.OutingAbsent = false;
        }

        return absentSeats;
    }

    internal void Remove(int actorSeat)
    {
        _students.Remove(actorSeat);
    }

    internal void InitializeActorState(int actorSeat, int outfit, int roomId)
    {
        if (!_students.TryGetValue(actorSeat, out var student))
        {
            student = new Student();
            _students.Add(actorSeat, student);
        }

        student.Outfit = outfit;
        student.Room = -1;
        student.Clothing = ClothingPreviewState.Dressed;
        student.Skirt = null;
        student.Bag = details.Weekday != DayOfWeek.Sunday && actorSeat != GameSession.TeacherSeat &&
            outfit == (int)WardrobeSlot.Uniform;
        student.Ready = ExpectedOutfit(actorSeat) is not { } expected || expected == outfit;
        UpdateRoom(actorSeat, roomId);
    }

    internal void BeginPeriod(CampusPeriod period)
    {
        if (Period == period)
        {
            return;
        }

        Period = period;
        bool sundayEvening = period == CampusPeriod.Evening && details.Weekday == DayOfWeek.Sunday;
        bool examEvening = period == CampusPeriod.Evening && CampusSchedule.IsExamDay(details.Weekday, details.CycleDay);
        foreach (var (seat, student) in _students)
        {
            bool manualPlayer = seat == details.PlayerSeat && !GameSession.EffectiveAutoPlayer;
            // The manual player's wardrobe remains owned by the player controller.
            if (!manualPlayer && period is CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.Exam)
            {
                student.Outfit = (int)WardrobeSlot.Uniform;
            }
            else if (!manualPlayer && seat != GameSession.TeacherSeat && period == CampusPeriod.AfternoonLessons)
            {
                student.Outfit = LunchOutfit();
            }
            else if (!manualPlayer && seat != GameSession.TeacherSeat && period == CampusPeriod.ClubActivity &&
                details.Roster[seat].Club >= 0 && details.Roster[seat].Club < details.Clubs.Count)
            {
                student.Outfit = (int)WardrobeSlot.Club;
            }
            // 55DAA0 restores outfit slot zero before the Sunday attendance reroll.
            if (sundayEvening || examEvening)
                student.Outfit = (int)WardrobeSlot.Uniform;

            if (period != CampusPeriod.Evening || sundayEvening)
                student.Bag = false;
            else if (examEvening)
                student.Bag = seat != GameSession.TeacherSeat;

            student.Ready = ExpectedOutfit(seat) is not { } expected || student.Outfit == expected;
        }
    }

    internal void UpdateRoom(int actorSeat, int roomId)
    {
        var student = _students[actorSeat];
        if (student.Room != roomId)
        {
            student.Room = roomId;
            student.Clothing = RoomClothing(actorSeat, roomId);
            student.Skirt = null;
        }

        // 55C0B0/55C5C0 permanently put the morning bag away on classroom entry.
        if (Period == CampusPeriod.BeforeClass && roomId == (int)CampusRoom.Classroom && details.Weekday != DayOfWeek.Sunday)
        {
            _students[actorSeat].Bag = false;
        }
    }

    internal bool IsOwnLockerRoom(int actorSeat, int roomId)
    {
        return roomId == (int)CampusRoom.MaleLockerRoom + details.Roster[actorSeat].Gender;
    }

    internal bool Prepare(int actorSeat, int roomId)
    {
        if (!IsOwnLockerRoom(actorSeat, roomId) || ExpectedOutfit(actorSeat) is not { } outfit)
        {
            return false;
        }

        var student = _students[actorSeat];
        student.Outfit = outfit;
        student.Clothing = RoomClothing(actorSeat, roomId);
        student.Skirt = null;
        student.Ready = true;
        // 56E980 action105, shared with the manual wardrobe handler 4D95E0.
        student.Bag = outfit == (int)WardrobeSlot.Uniform && Period == CampusPeriod.Evening &&
            details.Weekday != DayOfWeek.Sunday && actorSeat != GameSession.TeacherSeat;

        AppearanceChanged?.Invoke(actorSeat);

        return true;
    }

    internal bool ChangeOutfit(int actorSeat, int outfit)
    {
        if (outfit < 0 || outfit >= CharacterAppearanceState.OutfitSlotCount || !_students.TryGetValue(actorSeat, out var student))
        {
            return false;
        }

        //4D95E0 selects a wardrobe record without changing the readiness latch.
        student.Outfit = outfit;
        student.Clothing = ClothingPreviewState.Dressed;
        student.Skirt = null;
        if (outfit != (int)WardrobeSlot.Uniform)
        {
            student.Bag = false;
        }
        else if (Period == CampusPeriod.Evening && details.Weekday != DayOfWeek.Sunday && actorSeat != GameSession.TeacherSeat)
        {
            student.Bag = true;
        }

        return true;
    }

    internal int? ExpectedOutfit(int actorSeat)
    {
        if (actorSeat == GameSession.TeacherSeat || details.Weekday == DayOfWeek.Sunday ||
            CampusSchedule.IsExamDay(details.Weekday, details.CycleDay) &&
            (Period == CampusPeriod.Evening || Period == CampusPeriod.BeforeClass && details.CycleDay == FinalCycleDay))
        {
            return null;
        }

        return Period switch
        {
            CampusPeriod.BeforeClass or CampusPeriod.Evening => (int)WardrobeSlot.Uniform,
            CampusPeriod.Lunch => LunchOutfit(),
            CampusPeriod.BeforeClubs => (int)WardrobeSlot.Club,
            CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.AfternoonLessons or
                CampusPeriod.ClubActivity or CampusPeriod.Home or CampusPeriod.Exam => null,
            _ => null,
        };
    }

    private ClothingPreviewState RoomClothing(int actorSeat, int roomId)
    {
        var member = details.Roster[actorSeat];
        switch ((CampusRoom)roomId)
        {
            case CampusRoom.FemaleLockerRoom when member.Gender == 1:
                var appearance = new CharacterAppearanceState((WardrobeSlot)_students[actorSeat].Outfit, ClothingPreviewState.Dressed);

                return appearance.ReadOutfit(member).UnderwearFlag != 0 ? ClothingPreviewState.Underwear : ClothingPreviewState.Naked;
            case CampusRoom.MaleShower when member.Gender == 0:
            case CampusRoom.FemaleShower when member.Gender == 1:
            case (CampusRoom)MalePrivateShower when member.Gender == 0:
            case (CampusRoom)FemalePrivateShower when member.Gender == 1:
                return ClothingPreviewState.Naked;
            default:
                return ClothingPreviewState.Dressed;
        }
    }

    private int LunchOutfit()
    {
        return details.Weekday switch
        {
            DayOfWeek.Tuesday or DayOfWeek.Thursday => (int)WardrobeSlot.Swimsuit,
            DayOfWeek.Saturday => (int)WardrobeSlot.Club,
            DayOfWeek.Sunday or DayOfWeek.Monday or DayOfWeek.Wednesday or DayOfWeek.Friday => (int)WardrobeSlot.Sports,
            _ => (int)WardrobeSlot.Sports,
        };
    }
}
