using AAReborn.Gameplay.Encounters;

namespace AAReborn.Audio.Encounter;

internal sealed class EncounterPreferenceVoices
{
    private const int PreferenceVoicePriority = 4;
    private const int MaximumRestrictedVocabularyBand = 2;
    private readonly Dictionary<string, PreferenceVoiceEntry> _byKey;

    private readonly PreferenceVoiceEntry[] _leaders;

    internal EncounterPreferenceVoices(PreferenceVoiceEntry[] entries)
    {
        _leaders = entries.Where(static entry => entry.Key.StartsWith('A')).ToArray();
        _byKey = new Dictionary<string, PreferenceVoiceEntry>(entries.Length, StringComparer.OrdinalIgnoreCase);

        // 0x498AD0 assigns each row to its key in order, so links resolve to the last matching row.
        foreach (PreferenceVoiceEntry entry in entries)
            _byKey[entry.Key] = entry;
    }

    internal static bool CanRefresh(CampusEncounterSession session, bool initiator, float speed, EncounterVoiceEntry? current)
    {
        CampusEncounterSession.PreferenceMatches matches = session.CurrentPreferenceMatches;

        // 0x49574E includes the default speed in the preference voice range.
        return (initiator ? matches.Initiator : matches.Recipient) > 0 && speed <= EncounterVoiceTable.MaximumMediumSpeed && current?.Kind != (int)EncounterVoiceKind.Preference;
    }

    internal VoicePair? SelectForPlayback(CampusEncounterSession session, EncounterVoiceTable.PlaybackState playback, bool initiator, EncounterVoiceEntry? playing)
    {
        if (playback.Style is not { } style || session.ReceivingRouteFlags(initiator, playback.PlayerSeat) != 0 || playing is { Priority: >= PreferenceVoicePriority })
            return null;

        bool primary = initiator == playback.InitiatorIsPrimary;
        CampusEncounterSession.Participant self = initiator ? session.Initiator : session.Recipient;
        CampusEncounterSession.Participant partner = initiator ? session.Recipient : session.Initiator;
        int selfPartMask = EncounterVoiceTable.PartMask(style, primary, self.Gender);
        int partnerPartMask = EncounterVoiceTable.PartMask(style, !primary, partner.Gender);
        bool isFirstVaginalContact = (EncounterVoiceTable.InitialContact(style, selfPartMask, self) & EncounterVoiceTable.VaginalVoicePart) != 0;
        var context = new Context(selfPartMask, partnerPartMask, session.CompatibilityBand, self.ExpressionActive, isFirstVaginalContact, session.PairMode == (int)EncounterPairMode.Female);

        return Select(context, static () => Random.Shared.Next());
    }

    // 498E20 selects an eligible A entry, then one of its eligible linked B entries.
    // The owner queues the two records only if both are present (49AE40).
    internal VoicePair? Select(Context context, Func<int> draw)
    {
        const int stackLimit = 256;
        Span<int> leaders = _leaders.Length <= stackLimit ? stackalloc int[_leaders.Length] : new int[_leaders.Length];
        var count = 0;

        for (var index = 0; index < _leaders.Length; index++)
        {
            if (Matches(_leaders[index], context))
                leaders[count++] = index;
        }

        if (count == 0)
            return null;

        PreferenceVoiceEntry firstEntry = _leaders[leaders[(int)((uint)draw() % (uint)count)]];
        string[] links = firstEntry.Links;
        Span<int> linked = links.Length <= stackLimit ? stackalloc int[links.Length] : new int[links.Length];
        count = 0;

        for (var index = 0; index < links.Length; index++)
        {
            if (_byKey.TryGetValue(links[index], out PreferenceVoiceEntry? entry) && Matches(entry, context))
                linked[count++] = index;
        }

        if (count == 0)
            return null;

        PreferenceVoiceEntry secondEntry = _byKey[links[linked[(int)((uint)draw() % (uint)count)]]];

        return new VoicePair(CreateVoice(firstEntry), CreateVoice(secondEntry));
    }

    private static EncounterVoiceEntry CreateVoice(PreferenceVoiceEntry entry) =>
        // 497E80 creates a non-looping type-12 record with native priority B (4).
        new(entry.VoiceId, entry.Stem, (int)EncounterVoiceKind.Preference, false, -1, PreferenceVoicePriority, false, -1, -1, -1, -1, -1, -1, false);

    private static bool Matches(PreferenceVoiceEntry entry, Context context)
    {
        return !(entry.RestrictedVocabulary == (int)OptionalFlag.Enabled && context.Compatibility > MaximumRestrictedVocabularyBand) &&
            Match(entry.Expression, context.Expression) &&
            (entry.SelfParts == -1 || (entry.SelfParts & context.SelfParts) != 0) &&
            (entry.PartnerParts == -1 || (entry.PartnerParts & context.PartnerParts) != 0) &&
            Match(entry.FirstExperience, context.FirstExperience) &&
            (FemalePairRequirement)entry.FemalePair switch
            {
                FemalePairRequirement.Any => true,
                FemalePairRequirement.FemaleOnly => context.FemalePair,
                FemalePairRequirement.OppositeOnly => !context.FemalePair,
                _ => false
            };
    }

    private static bool Match(int expected, bool actualValue) => expected == (int)OptionalFlag.Unspecified || expected != (int)OptionalFlag.Disabled == actualValue;

    private enum OptionalFlag
    {
        Unspecified = -1,
        Disabled = 0,
        Enabled = 1
    }

    private enum FemalePairRequirement
    {
        FemaleOnly = -1,
        OppositeOnly = 0,
        Any = 1
    }

    internal sealed record Context(int SelfParts, int PartnerParts, int Compatibility, bool Expression, bool FirstExperience, bool FemalePair);

    internal readonly record struct VoicePair(EncounterVoiceEntry First, EncounterVoiceEntry Second);
}