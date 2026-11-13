using System.Numerics;

internal sealed class CampusEncounterSession
{
    private static readonly int[] SimulationGroups = [0, 0, 0, 1, 1, 2, 2, 2, 2];
    private readonly int _compatibility;
    private bool _protectionCounted;
    private int _styleCount;
    private int _matchedPreferences;
    private bool _finalized;
    private int? _pendingClimax;

    internal CampusEncounterSession(
        CampusEncounterRequest request,
        CampusSocialState.Actor initiator,
        CampusSocialState.Actor recipient,
        int cycleRisk,
        int routeFlags,
        bool protection)
    {
        Request = request;
        Initiator = new(initiator);
        Recipient = new(recipient);
        _compatibility = initiator.CompatibilityWith(recipient.Seat);
        PairMode = initiator.Gender != recipient.Gender ? 0 : initiator.Gender == 1 ? 1 : 2;
        InitialEnergy = Math.Clamp((initiator.Values[0] + initiator.Values[1]) / 2, 0, 999);
        Condom = protection;
        CycleRisk = cycleRisk;
        RouteFlags = routeFlags;
    }

    internal CampusEncounterRequest Request
    {
        get;
    }
    internal Participant Initiator
    {
        get;
    }
    internal Participant Recipient
    {
        get;
    }
    internal int CompatibilityBand
    {
        get
        {
            return _compatibility switch
            {
                <= 99 => 0,
                <= 199 => 1,
                <= 399 => 2,
                <= 699 => 3,
                _ => 4
            };
        }
    }

    internal int InitialEnergy
    {
        get;
    }
    internal int PairMode
    {
        get;
    }
    internal bool Condom
    {
        get; set;
    }
    internal int CycleRisk
    {
        get;
    }
    internal int RouteFlags
    {
        get;
    }
    internal int ContactFlags
    {
        get; private set;
    }
    internal int ProtectionUses
    {
        get; private set;
    }
    internal bool Simulated
    {
        get; private set;
    }
    internal bool HasStyle
    {
        get
        {
            return _styleCount > 0;
        }
    }

    // 0x4792A0, including the 0x4793E0 override for repeated matching preferences.
    internal int CompatibilityDelta
    {
        get
        {
            return _matchedPreferences >= 2 ? 399 :
        _matchedPreferences == 1 || BitOperations.PopCount((uint)Initiator.MatchedPreferences) >= 3 ||
        BitOperations.PopCount((uint)Recipient.MatchedPreferences) >= 3 ? 199 :
        (Initiator.MatchedPreferences != 0, Recipient.MatchedPreferences != 0) switch
        {
            (true, true) => 99,
            (true, false) or (false, true) => 50,
            _ => _styleCount > 0 ? 25 : 0,
        };
        }
    }

    internal bool TryFinalize()
    {
        if (_finalized)
        {
            return false;
        }

        _finalized = true;

        return true;
    }

    internal void RecordStyle(
        EncounterStyle style,
        bool initiatorIsPrimary,
        int climaxMode = 0,
        bool complete = true)
    {
        var first = initiatorIsPrimary ? Initiator : Recipient;
        var second = first == Initiator ? Recipient : Initiator;
        ApplyStyle(
            style,
            first,
            second,
            climaxMode,
            complete);
    }

    internal void CompleteClimax(EncounterStyle style, bool initiatorIsPrimary, int climaxMode = 0)
    {
        if (_finalized || _pendingClimax != style.Index)
        {
            return;
        }

        _pendingClimax = null;
        var first = initiatorIsPrimary ? Initiator : Recipient;
        var second = first == Initiator ? Recipient : Initiator;
        RecordClimax(
            style,
            first,
            second,
            PartFlags(style.Fields[3]),
            PartFlags(style.Fields[4]),
            climaxMode != 0 ? climaxMode : ClimaxMode(style));
    }

    private void ApplyStyle(
        EncounterStyle style,
        Participant first,
        Participant second,
        int climaxMode,
        bool complete)
    {
        if (_finalized || !style.IsAvailableForPair(PairMode))
        {
            return;
        }

        int category = style.Category;
        int contact = category is 3 or 7 ? 1 : category is 4 or 8 ? 2 : 0;
        ContactFlags |= contact;
        _styleCount++;
        int firstPart = PartFlags(style.Fields[3]);
        int secondPart = PartFlags(style.Fields[4]);
        first.FirstExperience |= !first.Experienced && (first.Gender == 0 ? contact != 0 : (firstPart & contact & 1) != 0);
        second.FirstExperience |= !second.Experienced && (second.Gender == 0 ? contact != 0 : (secondPart & contact & 1) != 0);
        first.FirstAnalExperience |= !first.AnalExperience && (firstPart & contact & 2) != 0;
        second.FirstAnalExperience |= !second.AnalExperience && (secondPart & contact & 2) != 0;

        // 0x4791F0 augments the original position preference bits with climax destination and protection.
        int mask = PreferenceMask(style);
        bool climax = category is >= 5 and <= 8;
        _pendingClimax = climax && !complete ? style.Index : null;
        int mode = climax ? climaxMode != 0 ? climaxMode : ClimaxMode(style) : 0;
        if (mode == 1)
        {
            mask |= firstPart == 8 || secondPart == 8 ? 0x400 : 0x800;
        }

        if (mode == 2)
        {
            mask |= 0x1000;
        }

        if (Condom || PairMode == 1)
        {
            mask &= ~0xa00;
        }

        int firstMatch = first.Preferences & mask;
        int secondMatch = second.Preferences & mask;
        first.MatchedPreferences |= firstMatch;
        second.MatchedPreferences |= secondMatch;
        if ((firstMatch & secondMatch) != 0)
        {
            _matchedPreferences++;
        }

        if ((mask & 1) != 0)
        {
            first.Kissed = second.Kissed = true;
        }

        bool protectedContact = Condom && category is 3 or 7;
        if (protectedContact && !_protectionCounted)
        {
            ProtectionUses++;
        }

        _protectionCounted = protectedContact;
        if (climax && complete)
        {
            RecordClimax(
                style,
                first,
                second,
                firstPart,
                secondPart,
                mode);
        }

        if (mode != 0)
        {
            _protectionCounted = false;
        }
    }

    private void RecordClimax(
        EncounterStyle style,
        Participant first,
        Participant second,
        int firstPart,
        int secondPart,
        int mode)
    {
        // 0x487940 applies separate marks for each eligible role and for a shared climax.
        string role = style.Fields[2];
        bool firstClimax = (role.Contains('責') || role.Contains('両')) && (mode != 2 || first.Gender == 0);
        bool secondClimax = (role.Contains('受') || role.Contains('両')) && (mode != 2 || second.Gender == 0);
        if (firstClimax && secondClimax)
        {
            first.SharedClimaxes++;
            second.SharedClimaxes++;
        }
        else if (firstClimax)
        {
            first.Climaxes++;
        }
        else if (secondClimax)
        {
            second.Climaxes++;
        }

        if (_styleCount == 2)
        {
            first.ClimaxOnSecondStyle = firstClimax;
            second.ClimaxOnSecondStyle = secondClimax;
        }

        if (PairMode == 1)
        {
            return;
        }

        if (mode == 2)
        {
            first.Outside++;
            second.Outside++;
        }
        else if (mode == 1)
        {
            if (PairMode == 0 && HasParts(1, 128))
            {
                if (Condom)
                {
                    first.Protected++;
                    second.Protected++;
                }
                else
                {
                    first.Internal++;
                    second.Internal++;
                }
            }
            else if (HasParts(2, 128))
            {
                first.Anal++;
                second.Anal++;
            }
            else if (HasParts(8, 128))
            {
                first.Oral++;
                second.Oral++;
            }
        }

        bool HasParts(int a, int b)
        {
            return first.Gender == 0 && (firstPart & b) != 0 && (secondPart & a) != 0 ||
            second.Gender == 0 && (secondPart & b) != 0 && (firstPart & a) != 0;
        }
    }

    internal void Simulate(IReadOnlyList<EncounterStyle> styles, Func<int> draw)
    {
        Simulated = true;
        // 0x4412C0 makes a non-climax choice first, then 0x440BD0 spends a minimum of 30 per selection.
        for (int energy = InitialEnergy; energy > 0;)
        {
            var selected = ChooseStyle(styles, draw, first: energy == InitialEnergy);
            if (selected is null)
            {
                break;
            }

            energy -= Math.Max(selected.StaminaCost, 30);
            int climaxMode = selected.Category >= 5 ? ClimaxMode(selected) : 0;
            if (selected.Fields[22] == "3" && selected.Category >= 5)
            {
                climaxMode = 1 + (draw() & 1);
            }

            ApplyStyle(
                selected,
                Initiator,
                Recipient,
                climaxMode,
                complete: true);
        }
    }

    private EncounterStyle? ChooseStyle(IReadOnlyList<EncounterStyle> styles, Func<int> draw, bool first)
    {
        int preferences = Initiator.Preferences | Recipient.Preferences;
        float preferenceWeight = Math.Clamp(_compatibility, 0, 999) * (4f / 999);
        var groups = styles
            .Where(
                style => style.IsAvailableForPair(PairMode) && style.CompatibilityRequired <= CompatibilityBand &&
                (uint)style.Category < SimulationGroups.Length && (!first || style.Category < 5))
            .GroupBy(
                style => SimulationGroups[style.Category])
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(
                    style => style.StaminaCost).ToArray());
        var tickets = new[]
        {
            0,
            0,
            0,
            1,
            1,
            2
        }.Where(groups.ContainsKey).ToArray();
        if (tickets.Length == 0)
        {
            return null;
        }

        var candidates = groups[tickets[draw() % tickets.Length]];
        float rankBonus = Math.Max(1, candidates.Length * 0.05f);
        float rankStep = rankBonus / candidates.Length;
        var weights = new float[candidates.Length];
        float total = 0;
        for (int index = 0; index < candidates.Length; index++)
        {
            float preferred = (PreferenceMask(candidates[index]) & preferences) != 0 ? preferenceWeight : 0;
            float weight = preferred + Math.Max(1, rankBonus - rankStep * index);
            total += weight;
            weights[index] = total;
        }
        float target = draw() / 32767f * total;
        int choice = Array.FindIndex(
            weights,
            weight => target < weight);

        return choice < 0 ? candidates[0] : candidates[choice];
    }

    private static int PreferenceMask(EncounterStyle style)
    {
        int mask = 0;
        for (int bit = 0; bit < 10; bit++)
        {
            if (style.Fields[12 + bit] != "0")
            {
                mask |= 1 << bit;
            }
        }

        return mask;
    }

    internal (int Initiator, int Recipient, bool Shared) CurrentPreferenceMatches(EncounterStyle style)
    {
        int mask = PreferenceMask(style);
        int mode = style.Category >= 5 ? ClimaxMode(style) : 0;
        if (mode == 1)
        {
            mask |= PartFlags(style.Fields[3]) == 8 || PartFlags(style.Fields[4]) == 8 ? 0x400 : 0x800;
        }

        if (mode == 2)
        {
            mask |= 0x1000;
        }

        if (Condom || PairMode == 1)
        {
            mask &= ~0xa00;
        }

        uint first = (uint)(Initiator.Preferences & mask);
        uint second = (uint)(Recipient.Preferences & mask);

        // 479060 retains current matches separately from the accumulated result
        // history. UI feedback must not record the selected style a second time.
        return (BitOperations.PopCount(first), BitOperations.PopCount(second), (first & second) != 0);
    }

    private static int ClimaxMode(EncounterStyle style)
    {
        return style.Fields[22] switch
        {
            "2" => 2,
            "3" => 1,
            _ => 0
        };
    }

    private static int PartFlags(string field)
    {
        const string parts = "膣尻舐咥撫相喘チ";
        int flags = 0;
        for (int index = 0; index < parts.Length; index++)
        {
            if (field.Contains(parts[index]))
            {
                flags |= 1 << index;
            }
        }

        return flags;
    }

    internal sealed class Participant(CampusSocialState.Actor actor)
    {
        internal int Gender
        {
            get;
        } = actor.Gender;
        internal int Preferences
        {
            get;
        } = actor.EncounterPreferences;
        internal bool Experienced
        {
            get;
        } = actor.HasEncounterExperience;
        internal bool AnalExperience
        {
            get;
        } = actor.HasAnalExperience;
        internal int MatchedPreferences
        {
            get; set;
        }
        internal bool FirstExperience
        {
            get; set;
        }
        internal bool FirstAnalExperience
        {
            get; set;
        }
        internal bool Kissed
        {
            get; set;
        }
        internal int Climaxes
        {
            get; set;
        }
        internal int SharedClimaxes
        {
            get; set;
        }
        internal bool ClimaxOnSecondStyle
        {
            get; set;
        }
        internal int Internal
        {
            get; set;
        }
        internal int Protected
        {
            get; set;
        }
        internal int Outside
        {
            get; set;
        }
        internal int Oral
        {
            get; set;
        }
        internal int Anal
        {
            get; set;
        }
    }
}
