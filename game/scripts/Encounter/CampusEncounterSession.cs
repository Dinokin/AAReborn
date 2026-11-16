using System.Numerics;

internal enum EncounterClimaxMode
{
    None = 0,
    Internal = 1,
    Outside = 2,
}

internal sealed class CampusEncounterSession
{
    private enum EncounterPart
    {
        Vaginal = 1,
        Anal = 2,
        Oral = 8,
        Penile = 128,
    }

    private const int CompatibilityBandZeroMaximum = 99;
    private const int CompatibilityBandOneMaximum = 199;
    private const int CompatibilityBandTwoMaximum = 399;
    private const int CompatibilityBandThreeMaximum = 699;
    private const int SharedPreferenceRequiredCount = 2;
    private const int DistinctPreferenceBonusCount = 3;
    private const int RepeatedPreferenceCompatibilityBonus = 399;
    private const int MultiplePreferenceCompatibilityBonus = 199;
    private const int BothPreferenceCompatibilityBonus = 99;
    private const int OnePreferenceCompatibilityBonus = 50;
    private const int AnyStyleCompatibilityBonus = 25;
    private const int SecondStyleIndex = 2;
    private const int PrimaryPartsColumn = 3;
    private const int SecondaryPartsColumn = 4;
    private const int ClimaxRoleColumn = 2;
    private const int ClimaxModeColumn = 22;
    private const int RefusalExcludedRouteFlags = 0x1e;
    private const int VaginalRefusalCounterOffset = 0x848;
    private const int AnalRefusalCounterOffset = 0x8ac;
    private const int KissingPreferenceMask = 1 << (int)CreatorPreference.Kissing;
    private const int SwallowingPreferenceMask = 1 << (int)CreatorPreference.Swallowing;
    private const int CreampiesPreferenceMask = 1 << (int)CreatorPreference.Creampies;
    private const int BukkakePreferenceMask = 1 << (int)CreatorPreference.Bukkake;
    private const int UnprotectedPreferenceMask = (1 << (int)CreatorPreference.NoCondom) | CreampiesPreferenceMask;
    private const int MinimumSimulationCost = 30;
    internal const int ReversedOriginalOrderFlag = 0x80000;
    private const int MaximumCompatibility = 999;
    private const int MaximumInitialEnergy = 999;
    private const float MaximumPreferenceWeight = 4f;
    private const float SimulationRankBonusRate = 0.05f;
    private const float MaximumSimulationDraw = 32767f;
    private const int PreferenceCount = 10;
    private const int FirstPreferenceField = 12;
    private static readonly int[] SimulationGroups = [0, 0, 0, 1, 1, 2, 2, 2, 2];
    private readonly int _compatibility;
    private readonly int _reversedCompatibility;
    private bool _protectionCounted;
    private int _styleCount;
    private int _matchedPreferences;
    private bool _finalized;
    private int? _pendingClimax;
    private int _simulationEnergy;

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
        InitiatorIsFirst = InitiatorComesFirst(initiator, recipient);
        var first = InitiatorIsFirst ? initiator : recipient;
        var second = InitiatorIsFirst ? recipient : initiator;
        _compatibility = first.CompatibilityWith(second.Seat);
        _reversedCompatibility = second.CompatibilityWith(first.Seat);
        PairMode = initiator.Gender != recipient.Gender ? (int)EncounterPairMode.Mixed : initiator.Gender == 1 ? (int)EncounterPairMode.Female : (int)EncounterPairMode.Male;
        int averageEnergy = (first.Values[0] + first.Values[1]) / 2;
        InitialEnergy = Math.Clamp(averageEnergy, 0, MaximumInitialEnergy);
        _simulationEnergy = InitialEnergy;
        Condom = protection;
        CycleRisk = cycleRisk;
        RouteFlags = routeFlags;
        Lovers = first.HasLover(second.Seat);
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
    internal bool Lovers
    {
        get;
    }
    internal bool InitiatorIsFirst
    {
        get;
    }

    // 4408A0 keeps the PC first; 440640 orders an NPC mixed pair male first.
    internal static bool InitiatorComesFirst(CampusSocialState.Actor initiator, CampusSocialState.Actor recipient)
    {
        if (CampusSocialRules.AdditionalFlag("pc_auto_mode"))
        {
            return initiator.Gender == 0 || recipient.Gender == 1;
        }

        return initiator.IsPlayer || !recipient.IsPlayer && (initiator.Gender == 0 || recipient.Gender == 1);
    }

    internal int CompatibilityBand
    {
        get
        {
            int compatibility = UsesReversedCompatibilityOrder ? _reversedCompatibility : _compatibility;

            return compatibility switch
            {
                <= CompatibilityBandZeroMaximum => 0,
                <= CompatibilityBandOneMaximum => 1,
                <= CompatibilityBandTwoMaximum => 2,
                <= CompatibilityBandThreeMaximum => 3,
                _ => 4
            };
        }
    }

    internal bool UsesReversedCompatibilityOrder
    {
        get
        {
            return !Simulated && (RouteFlags & ReversedOriginalOrderFlag) != 0;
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
            if (_matchedPreferences >= SharedPreferenceRequiredCount)
            {
                return RepeatedPreferenceCompatibilityBonus;
            }

            if (_matchedPreferences == 1)
            {
                return MultiplePreferenceCompatibilityBonus;
            }

            uint initiatorPreferences = (uint)Initiator.MatchedPreferences;
            int initiatorPreferenceCount = BitOperations.PopCount(initiatorPreferences);
            if (initiatorPreferenceCount >= DistinctPreferenceBonusCount)
            {
                return MultiplePreferenceCompatibilityBonus;
            }

            uint recipientPreferences = (uint)Recipient.MatchedPreferences;
            int recipientPreferenceCount = BitOperations.PopCount(recipientPreferences);
            if (recipientPreferenceCount >= DistinctPreferenceBonusCount)
            {
                return MultiplePreferenceCompatibilityBonus;
            }

            return (Initiator.MatchedPreferences != 0, Recipient.MatchedPreferences != 0) switch
            {
                (true, true) => BothPreferenceCompatibilityBonus,
                (true, false) or (false, true) => OnePreferenceCompatibilityBonus,
                _ => _styleCount > 0 ? AnyStyleCompatibilityBonus : 0,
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

    internal void RecordPublicReaction(bool stopped, bool first)
    {
        var participant = first == InitiatorIsFirst ? Initiator : Recipient;
        participant.StoppedInPublic = stopped;
        participant.ContinuedInPublic = !stopped;
    }

    internal bool TryRefuseStyle(EncounterStyle style, bool initiatorIsPrimary)
    {
        if (Simulated || _finalized || (RouteFlags & RefusalExcludedRouteFlags) != 0)
        {
            return false;
        }

        var self = Initiator.Actor.IsPlayer ? Recipient : Initiator;
        var partner = self == Initiator ? Recipient : Initiator;
        if (self.Gender == 0)
        {
            return false;
        }

        bool primary = (self == Initiator) == initiatorIsPrimary;
        int part = PartFlags(style.Fields[primary ? PrimaryPartsColumn : SecondaryPartsColumn]);
        if ((part & (int)EncounterPart.Vaginal) == 0)
        {
            return false;
        }

        int counterOffset;
        switch ((EncounterStyleCategory)style.Category)
        {
            case EncounterStyleCategory.Vaginal:
            case EncounterStyleCategory.VaginalClimax:
                if (self.Actor.Virtue < 3 || self.Experienced)
                {
                    return false;
                }
                counterOffset = VaginalRefusalCounterOffset;
                break;
            case EncounterStyleCategory.Anal:
            case EncounterStyleCategory.AnalClimax:
                if (self.Actor.Virtue < 2 || self.AnalExperience)
                {
                    return false;
                }
                counterOffset = AnalRefusalCounterOffset;
                break;
            case EncounterStyleCategory.Caress:
            case EncounterStyleCategory.Oral:
            case EncounterStyleCategory.Mutual:
            case EncounterStyleCategory.CaressClimax:
            case EncounterStyleCategory.OralClimax:
                return false;
            default:
                throw new InvalidOperationException();
        }

        int offset = counterOffset + partner.Actor.Seat * sizeof(int);
        if (self.Actor.Status.EncounterWord(offset) != 0)
        {
            return false;
        }

        self.Actor.Status.IncrementEncounterWord(offset, 1);
        self.FirstContactRefused = true;

        return true;
    }

    internal void EnterOrdinaryPosition()
    {
        Initiator.ClimaxCarry = Recipient.ClimaxCarry = false;
    }

    internal void EnterPreClimax(EncounterStyle style, bool initiatorIsPrimary, int roleMask)
    {
        var primary = initiatorIsPrimary ? Initiator : Recipient;
        var secondary = primary == Initiator ? Recipient : Initiator;
        Enter(primary, 1, '責');
        Enter(secondary, 2, '受');

        void Enter(Participant participant, int role, char marker)
        {
            participant.CompletionMarked = (roleMask & role) != 0 && (style.Fields[ClimaxRoleColumn].Contains(marker) || style.Fields[ClimaxRoleColumn].Contains('両')) && participant.ClimaxCarry;
            participant.UsedClimaxCarry |= participant.CompletionMarked;
        }
    }

    internal void LeaveCompletion(EncounterStyle style, bool initiatorIsPrimary, int roleMask, bool completed)
    {
        if (completed || Simulated)
        {
            return;
        }

        var primary = initiatorIsPrimary ? Initiator : Recipient;
        var secondary = primary == Initiator ? Recipient : Initiator;
        Leave(primary, 1, '責');
        Leave(secondary, 2, '受');

        void Leave(Participant participant, int role, char marker)
        {
            if ((roleMask & role) != 0 && (style.Fields[ClimaxRoleColumn].Contains(marker) || style.Fields[ClimaxRoleColumn].Contains('両')) && !participant.CompletionMarked)
            {
                participant.ClimaxCarry = true;
            }
        }
    }

    internal void RecordStyle(
        EncounterStyle style,
        bool initiatorIsPrimary,
        int climaxMode = (int)EncounterClimaxMode.None,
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

    internal void CompleteClimax(EncounterStyle style, bool initiatorIsPrimary, int climaxMode = (int)EncounterClimaxMode.None)
    {
        if (_finalized || _pendingClimax != style.Index)
        {
            return;
        }

        _pendingClimax = null;
        var first = initiatorIsPrimary ? Initiator : Recipient;
        var second = first == Initiator ? Recipient : Initiator;
        int firstPart = PartFlags(style.Fields[PrimaryPartsColumn]);
        int secondPart = PartFlags(style.Fields[SecondaryPartsColumn]);
        int mode = climaxMode != 0 ? climaxMode : ClimaxMode(style);
        RecordClimax(
            style,
            first,
            second,
            firstPart,
            secondPart,
            mode);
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
        int contact = category is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax ? (int)EncounterPart.Vaginal : category is (int)EncounterStyleCategory.Anal or (int)EncounterStyleCategory.AnalClimax ? (int)EncounterPart.Anal : 0;
        ContactFlags |= contact;
        _styleCount++;
        int firstPart = PartFlags(style.Fields[PrimaryPartsColumn]);
        int secondPart = PartFlags(style.Fields[SecondaryPartsColumn]);
        if ((firstPart & (int)EncounterPart.Oral) != 0)
        {
            first.PrimaryOralStyles++;
        }
        first.FirstExperience |= !first.Experienced && (first.Gender == 0 ? contact != 0 : (firstPart & contact & (int)EncounterPart.Vaginal) != 0);
        second.FirstExperience |= !second.Experienced && (second.Gender == 0 ? contact != 0 : (secondPart & contact & (int)EncounterPart.Vaginal) != 0);
        first.FirstAnalExperience |= !first.AnalExperience && (firstPart & contact & (int)EncounterPart.Anal) != 0;
        second.FirstAnalExperience |= !second.AnalExperience && (secondPart & contact & (int)EncounterPart.Anal) != 0;

        // 0x4791F0 augments the original position preference bits with climax destination and protection.
        int mask = PreferenceMask(style);
        bool climax = category is >= (int)EncounterStyleCategory.CaressClimax and <= (int)EncounterStyleCategory.AnalClimax;
        _pendingClimax = climax && !complete ? style.Index : null;
        int mode = climax ? climaxMode != 0 ? climaxMode : ClimaxMode(style) : 0;
        if (mode == (int)EncounterClimaxMode.Internal)
        {
            mask |= firstPart == (int)EncounterPart.Oral || secondPart == (int)EncounterPart.Oral ? SwallowingPreferenceMask : CreampiesPreferenceMask;
        }

        if (mode == (int)EncounterClimaxMode.Outside)
        {
            mask |= BukkakePreferenceMask;
        }

        if (Condom || PairMode == (int)EncounterPairMode.Female)
        {
            mask &= ~UnprotectedPreferenceMask;
        }

        int firstMatch = first.Preferences & mask;
        int secondMatch = second.Preferences & mask;
        first.MatchedPreferences |= firstMatch;
        second.MatchedPreferences |= secondMatch;
        if ((firstMatch & secondMatch) != 0)
        {
            _matchedPreferences++;
        }

        if ((mask & KissingPreferenceMask) != 0)
        {
            first.Kissed = second.Kissed = true;
        }

        bool protectedContact = Condom && category is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax;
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
        string role = style.Fields[ClimaxRoleColumn];
        bool firstClimax = (role.Contains('責') || role.Contains('両')) && (mode != (int)EncounterClimaxMode.Outside || first.Gender == 0);
        bool secondClimax = (role.Contains('受') || role.Contains('両')) && (mode != (int)EncounterClimaxMode.Outside || second.Gender == 0);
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

        if (_styleCount == SecondStyleIndex)
        {
            first.ClimaxOnSecondStyle = firstClimax;
            second.ClimaxOnSecondStyle = secondClimax;
        }

        if (PairMode == (int)EncounterPairMode.Female)
        {
            return;
        }

        switch ((EncounterClimaxMode)mode)
        {
            case EncounterClimaxMode.None:
                return;
            case EncounterClimaxMode.Internal:
                RecordInternalClimax(
                    first,
                    second,
                    firstPart,
                    secondPart);
                break;
            case EncounterClimaxMode.Outside:
                first.Outside++;
                second.Outside++;
                break;
            default:
                return;
        }
    }

    private void RecordInternalClimax(
        Participant first,
        Participant second,
        int firstPart,
        int secondPart)
    {
        if (PairMode == (int)EncounterPairMode.Mixed && HasParts((int)EncounterPart.Vaginal, (int)EncounterPart.Penile))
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
        else if (HasParts((int)EncounterPart.Anal, (int)EncounterPart.Penile))
        {
            first.Anal++;
            second.Anal++;
        }
        else if (HasParts((int)EncounterPart.Oral, (int)EncounterPart.Penile))
        {
            first.Oral++;
            second.Oral++;
        }

        bool HasParts(int a, int b)
        {
            return first.Gender == 0 && (firstPart & b) != 0 && (secondPart & a) != 0 ||
            second.Gender == 0 && (secondPart & b) != 0 && (firstPart & a) != 0;
        }
    }

    internal void Simulate(IReadOnlyList<EncounterStyle> styles, Func<int> draw)
    {
        while (AdvanceSimulation(
            styles,
            draw) is not null)
        {
        }
    }

    internal EncounterStyle? AdvanceSimulation(IReadOnlyList<EncounterStyle> styles, Func<int> draw)
    {
        Simulated = true;
        if (_finalized || _simulationEnergy <= 0)
        {
            return null;
        }

        bool firstStyle = _styleCount == 0;
        var selected = ChooseStyle(
            styles,
            draw,
            first: firstStyle);
        if (selected is null)
        {
            return null;
        }

        _simulationEnergy -= Math.Max(selected.StaminaCost, MinimumSimulationCost);
        int climaxMode = selected.Category >= (int)EncounterStyleCategory.CaressClimax ? ClimaxMode(selected) : 0;
        if (selected.Fields[ClimaxModeColumn] == "3" && selected.Category >= (int)EncounterStyleCategory.CaressClimax)
        {
            climaxMode = (int)EncounterClimaxMode.Internal + (draw() & 1);
        }

        var first = InitiatorIsFirst ? Initiator : Recipient;
        var second = InitiatorIsFirst ? Recipient : Initiator;
        ApplyStyle(
            selected,
            first,
            second,
            climaxMode,
            complete: true);

        return selected;
    }

    private EncounterStyle? ChooseStyle(IReadOnlyList<EncounterStyle> styles, Func<int> draw, bool first)
    {
        int preferences = Initiator.Preferences | Recipient.Preferences;
        float preferenceWeight = Math.Clamp(_compatibility, 0, MaximumCompatibility) * (MaximumPreferenceWeight / MaximumCompatibility);
        var groups = styles
            .Where(
                style => style.IsAvailableForPair(PairMode) && style.CompatibilityRequired <= CompatibilityBand &&
                (uint)style.Category < SimulationGroups.Length && (!first || style.Category < (int)EncounterStyleCategory.CaressClimax))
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
        }.Where(
            groups.ContainsKey).ToArray();
        if (tickets.Length == 0)
        {
            return null;
        }

        var candidates = groups[tickets[draw() % tickets.Length]];
        float candidateBonus = candidates.Length * SimulationRankBonusRate;
        float rankBonus = Math.Max(1, candidateBonus);
        float rankStep = rankBonus / candidates.Length;
        var weights = new float[candidates.Length];
        float total = 0;
        for (int index = 0; index < candidates.Length; index++)
        {
            float preferred = (PreferenceMask(candidates[index]) & preferences) != 0 ? preferenceWeight : 0;
            float rankWeight = rankBonus - rankStep * index;
            float weight = preferred + Math.Max(1, rankWeight);
            total += weight;
            weights[index] = total;
        }
        float target = draw() / MaximumSimulationDraw * total;
        int choice = Array.FindIndex(
            weights,
            weight => target < weight);

        return choice < 0 ? candidates[0] : candidates[choice];
    }

    private static int PreferenceMask(EncounterStyle style)
    {
        int mask = 0;
        for (int bit = 0; bit < PreferenceCount; bit++)
        {
            if (style.Fields[FirstPreferenceField + bit] != "0")
            {
                mask |= 1 << bit;
            }
        }

        return mask;
    }

    internal readonly record struct PreferenceMatches(int Initiator, int Recipient, bool Shared);

    internal PreferenceMatches CurrentPreferenceMatches(EncounterStyle style)
    {
        int mask = PreferenceMask(style);
        int mode = style.Category >= (int)EncounterStyleCategory.CaressClimax ? ClimaxMode(style) : 0;
        if (mode == (int)EncounterClimaxMode.Internal)
        {
            mask |= PartFlags(style.Fields[PrimaryPartsColumn]) == (int)EncounterPart.Oral || PartFlags(style.Fields[SecondaryPartsColumn]) == (int)EncounterPart.Oral ? SwallowingPreferenceMask : CreampiesPreferenceMask;
        }

        if (mode == (int)EncounterClimaxMode.Outside)
        {
            mask |= BukkakePreferenceMask;
        }

        if (Condom || PairMode == (int)EncounterPairMode.Female)
        {
            mask &= ~UnprotectedPreferenceMask;
        }

        uint first = (uint)(Initiator.Preferences & mask);
        uint second = (uint)(Recipient.Preferences & mask);

        // 479060 retains current matches separately from the accumulated result
        // history. UI feedback must not record the selected style a second time.
        int initiatorMatches = BitOperations.PopCount(first);
        int recipientMatches = BitOperations.PopCount(second);
        bool shared = (first & second) != 0;

        return new(initiatorMatches, recipientMatches, shared);
    }

    private static int ClimaxMode(EncounterStyle style)
    {
        return style.Fields[ClimaxModeColumn] switch
        {
            "2" => (int)EncounterClimaxMode.Outside,
            "3" => (int)EncounterClimaxMode.Internal,
            _ => (int)EncounterClimaxMode.None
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
        internal CampusSocialState.Actor Actor { get; } = actor;
        internal bool FirstContactRefused
        {
            get; set;
        }
        internal int PrimaryOralStyles
        {
            get; set;
        }
        internal bool UsedClimaxCarry
        {
            get; set;
        }
        internal bool LiquidCovered
        {
            get; set;
        }
        internal bool ClimaxCarry
        {
            get; set;
        }
        internal bool CompletionMarked
        {
            get; set;
        }

        internal int? Result
        {
            get; set;
        }

        internal bool StoppedInPublic
        {
            get; set;
        }
        internal bool ContinuedInPublic
        {
            get; set;
        }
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
