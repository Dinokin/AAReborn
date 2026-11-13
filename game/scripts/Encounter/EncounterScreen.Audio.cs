using Godot;

public partial class EncounterScreen
{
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
                PlayEncounterVoice(speaker, 0, force: true);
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
            _encounterSpeakers.Add(new(member, first, player));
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
            bool ordinary = _style is { Category: < 5 } && _speed >= 1;
            bool changedSpeed = speaker.Current is { Speed: >= 0 } current &&
                current.Speed != EncounterVoiceTable.SpeedClass(_speed);
            if (ordinary && (!speaker.Player.Playing || speaker.Current is { Loop: true } || changedSpeed))
            {
                bool preferred = _style is { } style && Session.CurrentPreferenceMatches(style) is var matches &&
                    (speaker.Initiator ? matches.Initiator : matches.Recipient) > 0;
                bool linked = preferred && _speed > 1 && _speed <= 2.5f && speaker.Current?.Kind != 12 &&
                    PlayEncounterPreference(speaker);
                if (!linked)
                {
                    PlayEncounterVoice(speaker, 4, force: changedSpeed);
                }
            }
            if (!speaker.Player.Playing)
            {
                PlayEncounterVoice(speaker, 0);
            }
        }
    }

    private void EncounterAudioPositionChanged(EncounterStyle? previous, EncounterStyle current)
    {
        if (current.Category >= 5)
        {
            EncounterAudioPhaseChanged(0);

            return;
        }
        int oldContact = previous?.Category is 3 ? 1 : previous?.Category is 4 ? 2 : 0;
        int newContact = current.Category is 3 ? 1 : current.Category is 4 ? 2 : 0;
        if (newContact != 0 && oldContact != newContact)
        {
            foreach (var speaker in _encounterSpeakers)
            {
                PlayEncounterVoice(speaker, 3, force: true);
            }
        }
    }

    private void EncounterAudioPhaseChanged(int phase)
    {
        if (_style is not { } style)
        {
            return;
        }

        string roles = style.Fields[2];
        bool both = roles.Contains('両');
        bool hasResultRole = both || roles.Contains('責') || roles.Contains('受');
        foreach (var speaker in _encounterSpeakers)
        {
            bool primary = speaker.Initiator == _motion.InitiatorIsPrimary;
            bool self = both || (primary ? roles.Contains('責') : roles.Contains('受'));
            int kind = phase switch
            {
                0 => !hasResultRole ? 0 : both ? 7 : self ? 6 : 5,
                1 => !hasResultRole ? 0 : both ? 10 : self ? 9 : 8,
                // 496CA0 tests the role index itself against this mask (rather
                // than 1<<index). Preserve that native recovery dispatch.
                >= 3 => 2 - (((primary ? 0 : 1) & (both || roles.Contains('責') ? 1 : roles.Contains('受') ? 2 : 0)) != 0 ? 1 : 0),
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
        if (CampusLowTalk.VoiceCode(speaker.Member.Personality) is not { } voice ||
            Assets.Instance.Voice(voice, "_" + entry.Stem) is not { } stream)
        {
            return false;
        }

        speaker.Current = entry;
        speaker.Played.Add(entry.Stem);
        speaker.Player.Stream = stream;
        speaker.Player.PitchScale = speaker.Member.NativeCard is { } card
            ? CharacterVoice.PitchScale(card.AsSpan(RosterCard.PreviewLength(card))) : 1;
        ApplyEncounterVoiceVolume(speaker);
        speaker.Player.Play();

        return true;
    }

    private bool PlayEncounterPreference(EncounterSpeaker speaker)
    {
        if (_preferenceVoices is null || _encounterVoices is null || _style is not { } style ||
            speaker.Player.Playing && speaker.Current is { Priority: >= 4 })
        {
            return false;
        }

        bool primary = speaker.Initiator == _motion.InitiatorIsPrimary;
        var self = speaker.Initiator ? Session.Initiator : Session.Recipient;
        var context = new EncounterPreferenceVoices.Context(
            EncounterVoiceTable.Parts(style.Fields[primary ? 3 : 4]),
            EncounterVoiceTable.Parts(style.Fields[primary ? 4 : 3]),
            Session.CompatibilityBand,
            false,
            self.FirstExperience,
            Session.PairMode == 1);
        if (_preferenceVoices.Select(
            context,
            () => Random.Shared.Next()) is not { } pair ||
            !PlayEncounterEntry(speaker, pair.First.Voice))
        {
            return false;
        }

        var interlude = _encounterVoices.Select(
            13,
            EncounterVoiceContext(speaker),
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
            ["H相性高"] = Session.CompatibilityBand >= 3,
            ["女同士"] = Session.PairMode == 1,
            ["危険日"] = Session.CycleRisk == 2,
            ["自分連続絶頂"] = self.Climaxes + self.SharedClimaxes > 0,
            ["相手連続絶頂"] = partner.Climaxes + partner.SharedClimaxes > 0,
        };
        if (_style is { } style)
        {
            bool contact = style.Category is 3 or 7;
            conditions["生挿入"] = contact && !Session.Condom;
            conditions["男主導"] = primary ? self.Gender == 0 : partner.Gender == 0;
            conditions["女主導"] = style.ForcedPrimaryGender == 1;
            conditions["同時絶頂"] = style.Fields[2].Contains('両');
        }
        // Public-space, willingness and expression state have separate native
        // owners. Leave them unknown until those owners supply the values;
        // constrained rows are skipped instead of guessing their dialogue.
        bool? preference = _style is { } currentStyle && Session.CurrentPreferenceMatches(currentStyle) is var matches
            ? (speaker.Initiator ? matches.Initiator : matches.Recipient) > 0 : null;

        return new(
            _style is { } current ? EncounterVoiceTable.Parts(current.Fields[primary ? 3 : 4]) : 0,
            EncounterVoiceTable.SpeedClass(_speed),
            _style?.Fields[12] != "0" && _style is not null,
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
        speaker.Player.VolumeDb = settings.GetValue("sound", key + "_enabled").AsBool()
            ? settings.ChannelVolumeDb("voice", settings.GetValue("sound", key + "_volume").AsSingle() / 100f)
            : -100;
    }
}
