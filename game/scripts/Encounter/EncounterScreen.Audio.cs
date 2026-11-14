using Godot;

public partial class EncounterScreen
{
    private enum EncounterContact
    {
        None = 0,
        Vaginal = 1,
        Anal = 2,
    }

    private const int VoiceRoleColumn = 2;
    private const int PrimaryVoicePartsColumn = 3;
    private const int PartnerVoicePartsColumn = 4;
    private const int VoiceKissColumn = 12;
    private const int VoicePreClimaxPhase = 0;
    private const int VoiceClimaxPhase = 1;
    private const int VoiceRecoveryStartPhase = 3;
    private const int MinimumPreferenceVoicePriority = 4;
    private const int HighVoiceCompatibilityBand = 3;
    private const int RiskyVoiceCyclePhase = 2;
    private const float VoiceVolumePercentageDivisor = 100f;
    private const float MutedVoiceVolumeDb = -100;

    private sealed class EncounterSpeaker(RosterMember member, bool initiator, AudioStreamPlayer player)
    {
        internal readonly RosterMember Member = member;
        internal readonly bool Initiator = initiator;
        internal readonly AudioStreamPlayer Player = player;
        internal readonly HashSet<string> Played = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Queue<EncounterVoiceTable.Entry> Queued = [];
        internal EncounterVoiceTable.Entry? Current;
    }

    private readonly List<EncounterSpeaker> _encounterSpeakers = [];
    private EncounterVoiceTable? _encounterVoices;
    private EncounterPreferenceVoices? _preferenceVoices;

    private void InitializeEncounterAudio(RosterMember initiator, RosterMember recipient)
    {
        var bytes = Assets.Instance.ReadMember("jg2p09_00_00", "H_Voice.lst");
        if (bytes is null)
        {
            return;
        }

        _encounterVoices = new(bytes);
        if (Assets.Instance.ReadMember("jg2p09_00_00", "H_TasteHitVoice.lst") is { } linked)
        {
            _preferenceVoices = new(linked);
        }

        Add(initiator, true);
        Add(recipient, false);
        if (IsNodeReady())
        {
            Start();
        }
        else
        {
            Ready += Start;
        }

        void Start()
        {
            foreach (var speaker in _encounterSpeakers)
            {
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Breathing, force: true);
            }
        }

        void Add(RosterMember member, bool first)
        {
            // 483160 dispatches these voice requests only for the female actor rig.
            if (member.Gender != 1 || CampusLowTalk.VoiceCode(member.Personality) is null)
            {
                return;
            }

            var player = new AudioStreamPlayer
            {
                Name = first ? "InitiatorVoice" : "RecipientVoice"
            };
            AddChild(player);
            var speaker = new EncounterSpeaker(member, first, player);
            _encounterSpeakers.Add(speaker);
        }
    }

    private void TickEncounterAudio(double delta)
    {
        foreach (var speaker in _encounterSpeakers)
        {
            ApplyEncounterVoiceVolume(speaker);
            if (_ending)
            {
                speaker.Player.Stop();
                continue;
            }
            if (_finishing)
            {
                continue;
            }

            if (!speaker.Player.Playing && speaker.Queued.TryDequeue(out var queued))
            {
                PlayEncounterEntry(speaker, queued);
                continue;
            }
            // 4953E0 requests ordinary speech once playback reaches 1x; an existing
            // speed-specific line is replaced when its speed class changes.
            bool ordinary = _style is { Category: < (int)EncounterStyleCategory.CaressClimax } && _speed >= EncounterVoiceTable.MinimumMediumSpeed;
            bool changedSpeed = speaker.Current is { Speed: >= 0 } current &&
                current.Speed != EncounterVoiceTable.SpeedClass(_speed);
            if (ordinary && (!speaker.Player.Playing || speaker.Current is { Loop: true } || changedSpeed))
            {
                bool preferred = _style is { } style && Session.CurrentPreferenceMatches(style) is var matches &&
                    (speaker.Initiator ? matches.Initiator : matches.Recipient) > 0;
                bool linked = preferred && _speed > EncounterVoiceTable.MinimumMediumSpeed && _speed <= EncounterVoiceTable.MaximumMediumSpeed && speaker.Current?.Kind != (int)EncounterVoiceKind.Preference &&
                    PlayEncounterPreference(speaker);
                if (!linked)
                {
                    PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Action, force: changedSpeed);
                }
            }
            if (!speaker.Player.Playing)
            {
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Breathing);
            }
        }
    }

    private void EncounterAudioPositionChanged(EncounterStyle? previous, EncounterStyle current)
    {
        if (current.Category >= (int)EncounterStyleCategory.CaressClimax)
        {
            EncounterAudioPhaseChanged(VoicePreClimaxPhase);

            return;
        }
        int oldContact = previous?.Category switch
        {
            (int)EncounterStyleCategory.Vaginal => (int)EncounterContact.Vaginal,
            (int)EncounterStyleCategory.Anal => (int)EncounterContact.Anal,
            _ => (int)EncounterContact.None
        };
        int newContact = current.Category switch
        {
            (int)EncounterStyleCategory.Vaginal => (int)EncounterContact.Vaginal,
            (int)EncounterStyleCategory.Anal => (int)EncounterContact.Anal,
            _ => (int)EncounterContact.None
        };
        if (newContact != (int)EncounterContact.None && oldContact != newContact)
        {
            foreach (var speaker in _encounterSpeakers)
            {
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Insertion, force: true);
            }
        }
    }

    private void EncounterAudioPhaseChanged(int phase)
    {
        if (_style is not { } style)
        {
            return;
        }

        string roles = style.Fields[VoiceRoleColumn];
        bool both = roles.Contains('両');
        bool hasResultRole = both || roles.Contains('責') || roles.Contains('受');
        foreach (var speaker in _encounterSpeakers)
        {
            bool primary = speaker.Initiator == _motion.InitiatorIsPrimary;
            bool self = both || (primary ? roles.Contains('責') : roles.Contains('受'));
            int kind = phase switch
            {
                VoicePreClimaxPhase => !hasResultRole ? (int)EncounterVoiceKind.Breathing : both ? (int)EncounterVoiceKind.BothBefore : self ? (int)EncounterVoiceKind.SelfBefore : (int)EncounterVoiceKind.PartnerBefore,
                VoiceClimaxPhase => !hasResultRole ? (int)EncounterVoiceKind.Breathing : both ? (int)EncounterVoiceKind.BothClimax : self ? (int)EncounterVoiceKind.SelfClimax : (int)EncounterVoiceKind.PartnerClimax,
                // 496CA0 tests the role index itself against this mask (rather
                // than 1<<index). Preserve that native recovery dispatch.
                >= VoiceRecoveryStartPhase => (int)EncounterVoiceKind.PartnerAfter - (((primary ? 0 : 1) & (both || roles.Contains('責') ? 1 : roles.Contains('受') ? 2 : 0)) != 0 ? 1 : 0),
                _ => -1,
            };
            if (kind >= 0)
            {
                PlayEncounterVoice(speaker, kind, force: true);
            }
        }
    }

    private void StopEncounterAudio()
    {
        foreach (var speaker in _encounterSpeakers)
        {
            speaker.Queued.Clear();
            speaker.Player.Stop();
        }
    }

    private bool PlayEncounterVoice(EncounterSpeaker speaker, int kind, bool force = false)
    {
        if (_encounterVoices is null || CampusLowTalk.VoiceCode(speaker.Member.Personality) is not { } voice)
        {
            return false;
        }

        var state = EncounterVoiceContext(speaker);
        var entry = _encounterVoices.Select(
            kind,
            state,
            speaker.Played,
            speaker.Current?.Stem,
            () => Random.Shared.Next());
        if (entry is null || !force && speaker.Player.Playing && speaker.Current is { } current &&
            (entry.Priority < current.Priority || entry.Priority == current.Priority && !entry.EqualPriorityInterrupt))
        {
            return false;
        }

        return PlayEncounterEntry(speaker, entry);
    }

    private bool PlayEncounterEntry(EncounterSpeaker speaker, EncounterVoiceTable.Entry entry)
    {
        if (CampusLowTalk.VoiceCode(speaker.Member.Personality) is not { } voice)
        {
            return false;
        }

        string suffix = "_" + entry.Stem;
        if (Assets.Instance.Voice(voice, suffix) is not { } stream)
        {
            return false;
        }

        speaker.Current = entry;
        speaker.Played.Add(entry.Stem);
        speaker.Player.Stream = stream;
        var player = speaker.Player;
        float pitch = 1;
        if (speaker.Member.NativeCard is { } card)
        {
            int previewLength = RosterCard.PreviewLength(card);
            var nativeCard = card.AsSpan(previewLength);
            pitch = CharacterVoice.PitchScale(nativeCard);
        }
        player.PitchScale = pitch;
        ApplyEncounterVoiceVolume(speaker);
        speaker.Player.Play();

        return true;
    }

    private bool PlayEncounterPreference(EncounterSpeaker speaker)
    {
        if (_preferenceVoices is null || _encounterVoices is null || _style is not { } style ||
            speaker.Player.Playing && speaker.Current is { Priority: >= MinimumPreferenceVoicePriority })
        {
            return false;
        }

        bool primary = speaker.Initiator == _motion.InitiatorIsPrimary;
        var self = speaker.Initiator ? Session.Initiator : Session.Recipient;
        string computedText5 = style.Fields[primary ? PrimaryVoicePartsColumn : PartnerVoicePartsColumn];
        int computedSelfParts = EncounterVoiceTable.Parts(computedText5);
        string computedText6 = style.Fields[primary ? PartnerVoicePartsColumn : PrimaryVoicePartsColumn];
        int computedPartnerParts = EncounterVoiceTable.Parts(computedText6);
        int computedCompatibility = Session.CompatibilityBand;
        bool computedFirstExperience = self.FirstExperience;
        bool computedFemalePair = Session.PairMode == (int)EncounterPairMode.Female;
        var context = new EncounterPreferenceVoices.Context(
            computedSelfParts,
            computedPartnerParts,
            computedCompatibility,
            false,
            computedFirstExperience,
            computedFemalePair);
        if (_preferenceVoices.Select(
            context,
            () => Random.Shared.Next()) is not { } pair ||
            !PlayEncounterEntry(speaker, pair.First.Voice))
        {
            return false;
        }

        global::EncounterVoiceTable receiverEncounterVoices = _encounterVoices;
        global::EncounterVoiceTable.Context computedContext = EncounterVoiceContext(speaker);
        var interlude = receiverEncounterVoices.Select(
            (int)EncounterVoiceKind.Interlude,
            computedContext,
            speaker.Played,
            speaker.Current?.Stem,
            () => Random.Shared.Next());
        if (interlude is not null)
        {
            speaker.Queued.Enqueue(interlude);
        }

        speaker.Queued.Enqueue(pair.Second.Voice);

        return true;
    }

    private EncounterVoiceTable.Context EncounterVoiceContext(EncounterSpeaker speaker)
    {
        bool primary = speaker.Initiator == _motion.InitiatorIsPrimary;
        var self = speaker.Initiator ? Session.Initiator : Session.Recipient;
        var partner = speaker.Initiator ? Session.Recipient : Session.Initiator;
        var conditions = new Dictionary<string, bool>
        {
            ["H相性高"] = Session.CompatibilityBand >= HighVoiceCompatibilityBand,
            ["女同士"] = Session.PairMode == (int)EncounterPairMode.Female,
            ["危険日"] = Session.CycleRisk == RiskyVoiceCyclePhase,
            ["自分連続絶頂"] = self.Climaxes + self.SharedClimaxes > 0,
            ["相手連続絶頂"] = partner.Climaxes + partner.SharedClimaxes > 0,
        };
        if (_style is { } style)
        {
            bool contact = style.Category is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax;
            conditions["生挿入"] = contact && !Session.Condom;
            conditions["男主導"] = primary ? self.Gender == 0 : partner.Gender == 0;
            conditions["女主導"] = style.ForcedPrimaryGender == 1;
            conditions["同時絶頂"] = style.Fields[VoiceRoleColumn].Contains('両');
        }
        // Public-space, willingness and expression state have separate native
        // owners. Leave them unknown until those owners supply the values;
        // constrained rows are skipped instead of guessing their dialogue.
        bool? preference = _style is { } currentStyle && Session.CurrentPreferenceMatches(currentStyle) is var matches
            ? (speaker.Initiator ? matches.Initiator : matches.Recipient) > 0 : null;

        int computedPartMask = 0;
        if (_style is { } current)
        {
            string partText = current.Fields[primary ? PrimaryVoicePartsColumn : PartnerVoicePartsColumn];
            computedPartMask = EncounterVoiceTable.Parts(partText);
        }
        int computedSpeed = EncounterVoiceTable.SpeedClass(_speed);
        bool computedKiss = _style?.Fields[VoiceKissColumn] != "0" && _style is not null;

        return new(
            computedPartMask,
            computedSpeed,
            computedKiss,
            null,
            preference,
            false,
            null,
            conditions);
    }

    private static void ApplyEncounterVoiceVolume(EncounterSpeaker speaker)
    {
        var settings = GameSettings.Instance;
        string key = GameSettings.Personalities[speaker.Member.Personality].ToLowerInvariant();
        var player = speaker.Player;
        float volumeDb = MutedVoiceVolumeDb;
        string enabledKey = key + "_enabled";
        if (settings.GetValue("sound", enabledKey).AsBool())
        {
            string volumeKey = key + "_volume";
            float volume = settings.GetValue("sound", volumeKey).AsSingle() / VoiceVolumePercentageDivisor;
            volumeDb = settings.ChannelVolumeDb("voice", volume);
        }
        player.VolumeDb = volumeDb;
    }
}
