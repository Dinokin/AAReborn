// Transient world state, separate from the persistent card and wardrobe records.
internal sealed class CampusSchoolDay(ClassData details)
{
    private const int ExamIntervalDays = 14;
    private const int FinalCycleDay = 42;
    private const int UnderwearOffset = 0x49;
    private const int MalePrivateShower = 45;
    private const int FemalePrivateShower = 46;

    private sealed class Student
    {
        internal int Outfit;
        internal bool Ready;
        internal bool Bag;
        internal int Room = -1;
        internal ClothingPreviewState Clothing = ClothingPreviewState.Dressed;
    }

    private readonly Dictionary<int, Student> _students = details.Roster.Keys.ToDictionary(
        seat => seat,
        _ => new Student());
    internal CampusPeriod Period
    {
        get;
        private set;
    } = CampusPeriod.BeforeClass;

    internal int Outfit(int seat)
    {
        return _students.GetValueOrDefault(seat)?.Outfit ?? (int)WardrobeSlot.Uniform;
    }

    internal bool Ready(int seat)
    {
        return _students.GetValueOrDefault(seat)?.Ready ?? true;
    }

    internal ClothingPreviewState ClothingState(int seat)
    {
        return _students[seat].Clothing;
    }

    internal void SetClothingState(int seat, ClothingPreviewState clothing)
    {
        _students[seat].Clothing = clothing;
    }

    internal void RestoreRoomClothing(int seat)
    {
        var student = _students[seat];
        student.Clothing = RoomClothing(seat, student.Room);
    }

    internal bool CarryingBag(int seat)
    {
        return _students.GetValueOrDefault(seat)?.Bag == true;
    }

    internal void Remove(int seat)
    {
        _students.Remove(seat);
    }

    internal void Start(int seat, int outfit, int room)
    {
        var student = _students[seat];
        student.Outfit = outfit;
        student.Room = -1;
        student.Clothing = ClothingPreviewState.Dressed;
        student.Bag = details.Weekday != DayOfWeek.Sunday && seat != ClassSaves.TeacherSeat &&
            outfit == (int)WardrobeSlot.Uniform;
        student.Ready = ExpectedOutfit(seat) is not { } expected || expected == outfit;
        EnterRoom(seat, room);
    }

    internal void BeginPeriod(CampusPeriod period)
    {
        if (Period == period)
        {
            return;
        }

        Period = period;
        foreach (var (seat, student) in _students)
        {
            bool manualPlayer = seat == details.PlayerSeat && !CampusSocialRules.AdditionalFlag("pc_auto_mode");
            // The manual player's wardrobe remains owned by the player controller.
            if (!manualPlayer && period is CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.Exam)
            {
                student.Outfit = (int)WardrobeSlot.Uniform;
            }
            else if (!manualPlayer && seat != ClassSaves.TeacherSeat && period == CampusPeriod.AfternoonLessons)
            {
                student.Outfit = LunchOutfit();
            }
            else if (!manualPlayer && seat != ClassSaves.TeacherSeat && period == CampusPeriod.ClubActivity &&
                details.Roster[seat].Club >= 0 && details.Roster[seat].Club < details.Clubs.Count)
            {
                student.Outfit = (int)WardrobeSlot.Club;
            }
            // 55DAA0/55E4C0: exam-evening returnees already have their uniform and bag.
            bool examEvening = period == CampusPeriod.Evening && details.Weekday == DayOfWeek.Saturday &&
                details.CycleDay % ExamIntervalDays == 0;
            if (examEvening)
            {
                student.Outfit = (int)WardrobeSlot.Uniform;
            }
            if (period != CampusPeriod.Evening || details.Weekday == DayOfWeek.Sunday)
            {
                student.Bag = false;
            }
            else if (examEvening)
            {
                student.Bag = seat != ClassSaves.TeacherSeat;
            }
            student.Ready = ExpectedOutfit(seat) is not { } expected || student.Outfit == expected;
        }
    }

    internal void EnterRoom(int seat, int room)
    {
        var student = _students[seat];
        if (student.Room != room)
        {
            student.Room = room;
            student.Clothing = RoomClothing(seat, room);
        }

        // 55C0B0/55C5C0 permanently put the morning bag away on classroom entry.
        if (Period == CampusPeriod.BeforeClass && room == (int)CampusRoom.Classroom && details.Weekday != DayOfWeek.Sunday)
        {
            _students[seat].Bag = false;
        }
    }

    internal bool Prepare(int seat, int room)
    {
        int lockerRoom = (int)CampusRoom.MaleLockerRoom + details.Roster[seat].Gender;
        if (room != lockerRoom || ExpectedOutfit(seat) is not { } outfit)
        {
            return false;
        }

        var student = _students[seat];
        student.Outfit = outfit;
        student.Clothing = RoomClothing(seat, room);
        student.Ready = true;
        // 56E980 action105, shared with the manual wardrobe handler 4D95E0.
        student.Bag = outfit == (int)WardrobeSlot.Uniform && Period == CampusPeriod.Evening &&
            details.Weekday != DayOfWeek.Sunday && seat != ClassSaves.TeacherSeat;

        return true;
    }

    internal bool ChangeOutfit(int seat, int outfit)
    {
        if (outfit < 0 || outfit >= WardrobeFile.SlotCount || !_students.TryGetValue(seat, out var student))
        {
            return false;
        }

        //4D95E0 selects a wardrobe record without changing the readiness latch.
        student.Outfit = outfit;
        student.Clothing = ClothingPreviewState.Dressed;
        if (outfit != (int)WardrobeSlot.Uniform)
        {
            student.Bag = false;
        }
        else if (Period == CampusPeriod.Evening && details.Weekday != DayOfWeek.Sunday && seat != ClassSaves.TeacherSeat)
        {
            student.Bag = true;
        }

        return true;
    }

    internal int? ExpectedOutfit(int seat)
    {
        if (seat == ClassSaves.TeacherSeat || details.Weekday == DayOfWeek.Sunday ||
            details.Weekday == DayOfWeek.Saturday && details.CycleDay % ExamIntervalDays == 0 &&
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

    private ClothingPreviewState RoomClothing(int seat, int room)
    {
        var member = details.Roster[seat];
        switch ((CampusRoom)room)
        {
            case CampusRoom.FemaleLockerRoom when member.Gender == 1:
                var wardrobe = WardrobeFile.Read(member);
                int offset = _students[seat].Outfit * WardrobeFile.RecordSize + UnderwearOffset;

                return wardrobe[offset] != 0 ? ClothingPreviewState.Underwear : ClothingPreviewState.Naked;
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
