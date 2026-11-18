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
    private const int FirstOriginalUnwillingFlag = 1 << 2;
    private const int SecondOriginalUnwillingFlag = 1 << 4;
    private const int OriginalReceivingRouteMask = 0x6;
    private const int OriginalAcceptedRouteFlag = 0x2;
    private const int OriginalRouteSlotShift = 2;
    private const int VaginalVoicePart = 0x1;
    private const int AnalVoicePart = 0x2;
    private const int PenileVoicePart = 0x80;
    private const int BreathingVoicePart = 0x40;
    private static readonly int[] VoiceOrientationWeights = [2, 0, 2, 1, 2, 2, 1, 2, 0, 2];
    private const int CreampiesVoicePreferenceMask = 1 << (int)CreatorPreference.Creampies;
    private const float VoiceVolumePercentageDivisor = 100f;
    private const float MutedVoiceVolumeDb = -100;

    private sealed class EncounterSpeaker(RosterMember member, bool initiator, AudioStreamPlayer player)
    {
        internal readonly RosterMember Member = member;
        internal readonly bool Initiator = initiator;
        internal readonly AudioStreamPlayer Player = player;
        internal readonly HashSet<int> Played = [];
        internal readonly Queue<EncounterVoiceTable.Entry> Queued = [];
        internal EncounterVoiceTable.Entry? Current;
        internal bool Expression;
        internal bool ExpressionReady;
        internal bool UnfinishedPreferredClimax;
        internal VoiceMouth? Mouth;
    }

    private readonly List<EncounterSpeaker> _encounterSpeakers = [];
    private EncounterVoiceTable? _encounterVoices;
    private EncounterPreferenceVoices? _preferenceVoices;

    private void InitializeEncounterAudio(RosterMember initiator, RosterMember recipient)
    {
        var voiceTableBytes = Assets.Instance.ReadMember("jg2p09_00_00", "H_Voice.lst");
        if (voiceTableBytes is null)
        {
            return;
        }

        _encounterVoices = new(voiceTableBytes);
        if (Assets.Instance.ReadMember("jg2p09_00_00", "H_TasteHitVoice.lst") is { } linked)
        {
            _preferenceVoices = new(linked);
        }

        Add(initiator, true);
        Add(recipient, false);
        if (IsNodeReady())
        {
            StartBreathingVoices();
        }
        else
        {
            Ready += StartBreathingVoices;
        }

        void StartBreathingVoices()
        {
            foreach (var speaker in _encounterSpeakers)
            {
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Breathing, force: true);
            }
        }

        void Add(RosterMember member, bool isInitiator)
        {
            // 483160 dispatches these voice requests only for the female actor rig.
            if (member.Gender != 1 || CampusLowTalk.VoiceCode(member.Personality) is null)
            {
                return;
            }

            var player = new AudioStreamPlayer
            {
                Name = isInitiator ? "InitiatorVoice" : "RecipientVoice"
            };
            AddChild(player);
            var speaker = new EncounterSpeaker(member, isInitiator, player);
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
            if (!OutsideFinishEffectActive && _style is { Category: >= (int)EncounterStyleCategory.CaressClimax } &&
                _endingPhase < VoiceRecoveryStartPhase)
            {
                continue;
            }

            if (speaker.Queued.Count > 0)
            {
                continue;
            }
            // Motion-boundary requests below handle slow speech and speed changes.
            bool canRefreshActionVoice = _style is { Category: < (int)EncounterStyleCategory.CaressClimax } && _speed >= EncounterVoiceTable.MinimumMediumSpeed;
            if (canRefreshActionVoice && (!speaker.Player.Playing || speaker.Current is { Loop: true }))
            {
                bool preferred = _style is { } style && Session.CurrentPreferenceMatches(style) is var matches &&
                    (speaker.Initiator ? matches.Initiator : matches.Recipient) > 0;
                bool playedPreferencePair = preferred && _speed > EncounterVoiceTable.MinimumMediumSpeed && _speed <= EncounterVoiceTable.MaximumMediumSpeed && speaker.Current?.Kind != (int)EncounterVoiceKind.Preference &&
                    PlayEncounterPreference(speaker);
                if (!playedPreferencePair)
                {
                    PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Action);
                }
            }
            if (!speaker.Player.Playing)
            {
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Breathing);
            }
        }
    }

    private void TickEncounterQueuedAudio()
    {
        // 4806D0 advances the phase before 49BAB0 starts queued speech.
        foreach (var speaker in _encounterSpeakers)
        {
            if (!speaker.Player.Playing && speaker.Queued.TryPeek(out var queued) && PlayEncounterEntry(speaker, queued))
            {
                speaker.Queued.Dequeue();
            }
        }
    }

    private void EncounterAudioPositionChanged(EncounterStyle? previousStyle, EncounterStyle currentStyle)
    {
        StopEncounterLoopEffects();
        int oldContact = previousStyle?.Category switch
        {
            (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax => (int)EncounterContact.Vaginal,
            (int)EncounterStyleCategory.Anal or (int)EncounterStyleCategory.AnalClimax => (int)EncounterContact.Anal,
            _ => (int)EncounterContact.None
        };
        int newContact = currentStyle.Category switch
        {
            (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax => (int)EncounterContact.Vaginal,
            (int)EncounterStyleCategory.Anal or (int)EncounterStyleCategory.AnalClimax => (int)EncounterContact.Anal,
            _ => (int)EncounterContact.None
        };
        foreach (var speaker in _encounterSpeakers)
        {
            // 496910 arms the preferred climax roles only on an unfinished exit.
            if (speaker.UnfinishedPreferredClimax && !speaker.Expression)
            {
                speaker.ExpressionReady = true;
            }

            speaker.UnfinishedPreferredClimax = false;
            if (newContact == (int)EncounterContact.None || oldContact != newContact)
            {
                speaker.Expression = false;
            }
            if (currentStyle.Category < (int)EncounterStyleCategory.CaressClimax)
            {
                speaker.ExpressionReady = false;
            }

            // 4818F0 stops the old position's voice channels before its new dispatch.
            speaker.Player.Stop();
        }

        if (currentStyle.Category >= (int)EncounterStyleCategory.CaressClimax)
        {
            EncounterAudioPhaseChanged(VoicePreClimaxPhase);

            return;
        }

        var faceState = newContact != (int)EncounterContact.None && oldContact != newContact ? EncounterExpressionState.Insertion : EncounterExpressionState.Action;
        RefreshEncounterFaces(faceState);

        if (newContact != (int)EncounterContact.None && oldContact != newContact)
        {
            foreach (var speaker in _encounterSpeakers)
            {
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Insertion, force: true);
            }
        }
    }

    private void EncounterAudioMotionBoundary()
    {
        EncounterEffectsMotionBoundary();
        if (!_motion.PrimaryActionBoundary)
        {
            return;
        }

        foreach (var speaker in _encounterSpeakers)
        {
            bool changedSpeed = speaker.Current is { Speed: >= 0 } currentVoice && currentVoice.Speed != EncounterVoiceTable.SpeedClass(_speed);
            bool slow = _speed < EncounterVoiceTable.MinimumMediumSpeed;
            if (slow || changedSpeed)
            {
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Action, force: !slow && changedSpeed);
            }
        }
    }

    private void EncounterAudioOutsideFinish()
    {
        StopEncounterLoopEffects();
        RefreshEncounterFaces(EncounterExpressionState.OutsideWait);
        foreach (var speaker in _encounterSpeakers)
        {
            speaker.UnfinishedPreferredClimax = false;
            PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Breathing, force: true);
        }
    }

    private void EncounterAudioPhaseChanged(int endingPhase)
    {
        if (_style is not { } style)
        {
            return;
        }

        if (endingPhase == VoicePreClimaxPhase)
        {
            EncounterEffectsPreClimaxStarted();
        }
        else
        {
            StopEncounterLoopEffects();
        }

        string roles = style.Fields[VoiceRoleColumn];
        bool both = roles.Contains('両');
        bool hasResultRole = both || roles.Contains('責') || roles.Contains('受');
        var matches = Session.CurrentPreferenceMatches(style);
        foreach (var speaker in _encounterSpeakers)
        {
            bool primary = speaker.Initiator == _motion.InitiatorIsPrimary;
            bool self = both || (primary ? roles.Contains('責') : roles.Contains('受'));
            bool preferred = (speaker.Initiator ? matches.Initiator : matches.Recipient) > 0;
            bool expressionRole = hasResultRole && self && preferred;
            bool expressionEvent = endingPhase == VoicePreClimaxPhase && expressionRole && speaker.ExpressionReady;
            // 495D60 sets participant+64 before entering the 496360 dispatch.
            if (expressionEvent)
            {
                speaker.Expression = true;
            }
            if (endingPhase == VoiceClimaxPhase)
            {
                speaker.UnfinishedPreferredClimax = expressionRole;
            }
            else if (endingPhase >= VoiceRecoveryStartPhase)
            {
                speaker.UnfinishedPreferredClimax = false;
            }

            int voiceKind = endingPhase switch
            {
                VoicePreClimaxPhase => !hasResultRole ? (int)EncounterVoiceKind.Breathing : both ? (int)EncounterVoiceKind.BothBefore : self ? (int)EncounterVoiceKind.SelfBefore : (int)EncounterVoiceKind.PartnerBefore,
                VoiceClimaxPhase => !hasResultRole ? (int)EncounterVoiceKind.Breathing : both ? (int)EncounterVoiceKind.BothClimax : self ? (int)EncounterVoiceKind.SelfClimax : (int)EncounterVoiceKind.PartnerClimax,
                // 496CA0 tests the role index itself against this mask (rather
                // than 1<<index). Preserve that native recovery dispatch.
                >= VoiceRecoveryStartPhase => (int)EncounterVoiceKind.PartnerAfter - (((primary ? 0 : 1) & (both || roles.Contains('責') ? 1 : roles.Contains('受') ? 2 : 0)) != 0 ? 1 : 0),
                _ => -1,
            };
            if (voiceKind >= 0)
            {
                var eventFlags = expressionEvent ? EncounterVoiceCondition.ExpressionEvent : EncounterVoiceCondition.None;
                PlayEncounterVoice(
                    speaker,
                    voiceKind,
                    force: true,
                    eventFlags);
            }
        }
        var faceState = endingPhase >= VoiceRecoveryStartPhase ? EncounterExpressionState.Recovery : EncounterExpressionState.Action;
        RefreshEncounterFaces(faceState, clearVoice: false);
    }

    private bool EncounterVoicesFinished()
    {
        return _encounterSpeakers.All(
            speaker => !speaker.Player.Playing);
    }

    private void StopEncounterAudio()
    {
        foreach (var speaker in _encounterSpeakers)
        {
            speaker.Queued.Clear();
            speaker.Player.Stop();
        }
        foreach (var effect in _encounterEffects.Values)
            effect.Stop();
    }

    private bool PlayEncounterVoice(
        EncounterSpeaker speaker,
        int voiceKind,
        bool force = false,
        EncounterVoiceCondition eventFlags = EncounterVoiceCondition.None)
    {
        if (_encounterVoices is null || CampusLowTalk.VoiceCode(speaker.Member.Personality) is not { } voice)
        {
            return false;
        }

        var voiceContext = EncounterVoiceContext(speaker) with
        {
            EventFlags = eventFlags
        };
        var selectedVoice = _encounterVoices.Select(
            voiceKind,
            voiceContext,
            speaker.Played,
            speaker.Current,
            () => Random.Shared.Next());
        if (selectedVoice is null || !force && speaker.Player.Playing && speaker.Current is { } currentVoice &&
            (selectedVoice.Priority < currentVoice.Priority || selectedVoice.Priority == currentVoice.Priority && !selectedVoice.EqualPriorityInterrupt))
        {
            return false;
        }

        return PlayEncounterEntry(speaker, selectedVoice);
    }

    private bool PlayEncounterEntry(EncounterSpeaker speaker, EncounterVoiceTable.Entry voiceEntry)
    {
        if (CampusLowTalk.VoiceCode(speaker.Member.Personality) is not { } voice)
        {
            return false;
        }

        string suffix = "_" + voiceEntry.Stem;
        if (Assets.Instance.Voice(voice, suffix) is not { } stream)
        {
            return false;
        }

        if (voiceEntry.Loop)
        {
            stream = (AudioStream)stream.Duplicate();
            switch (stream)
            {
                case AudioStreamWav wav:
                    wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                    wav.LoopBegin = 0;
                    double sampleCount = wav.GetLength() * wav.MixRate;
                    wav.LoopEnd = (int)Math.Round(sampleCount);
                    break;
                case AudioStreamOggVorbis vorbis:
                    vorbis.Loop = true;
                    break;
                default:
                    throw new NotSupportedException("Unsupported encounter voice stream.");
            }
        }

        speaker.Current = voiceEntry;
        speaker.Mouth = new VoiceMouth(stream);
        SelectEncounterVoiceFace(speaker, voiceEntry);
        speaker.Played.Add(voiceEntry.SourceRecord);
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
            (OriginalSpeakerRouteFlags(speaker) & OriginalReceivingRouteMask) != 0 ||
            speaker.Player.Playing && speaker.Current is { Priority: >= MinimumPreferenceVoicePriority })
        {
            return false;
        }

        bool primary = speaker.Initiator == _motion.InitiatorIsPrimary;
        var self = speaker.Initiator ? Session.Initiator : Session.Recipient;
        var partner = speaker.Initiator ? Session.Recipient : Session.Initiator;
        int selfPartMask = EncounterVoiceParts(style, primary, self.Gender);
        int partnerPartMask = EncounterVoiceParts(style, !primary, partner.Gender);
        int compatibilityBand = Session.CompatibilityBand;
        bool isFirstVaginalContact = (EncounterInitialContact(speaker) & VaginalVoicePart) != 0;
        bool isFemalePair = Session.PairMode == (int)EncounterPairMode.Female;
        var preferenceContext = new EncounterPreferenceVoices.Context(
            selfPartMask,
            partnerPartMask,
            compatibilityBand,
            speaker.Expression,
            isFirstVaginalContact,
            isFemalePair);
        if (_preferenceVoices.Select(
            preferenceContext,
            () => Random.Shared.Next()) is not { } pair ||
            !PlayEncounterEntry(speaker, pair.First.Voice))
        {
            return false;
        }

        global::EncounterVoiceTable voiceTable = _encounterVoices;
        global::EncounterVoiceTable.Context interludeContext = EncounterVoiceContext(speaker);
        var interlude = voiceTable.Select(
            (int)EncounterVoiceKind.Interlude,
            interludeContext,
            speaker.Played,
            speaker.Current,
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
        int selfRoute = OriginalSpeakerRouteFlags(speaker);
        int partnerRoute = Session.RouteFlags >> (EncounterSpeakerIsOriginalFirst(speaker) ? OriginalRouteSlotShift : 0);
        bool sameGender = self.Gender == partner.Gender;
        int orientationIndex = self.Actor.Orientation * 2 + (sameGender ? 1 : 0);
        int partnerSeat = speaker.Initiator ? _request.RecipientSeat : _request.InitiatorSeat;
        int speakerSeat = speaker.Initiator ? _request.InitiatorSeat : _request.RecipientSeat;
        var voiceConditions = new Dictionary<string, bool>
        {
            ["初挿入先"] = EncounterInitialContact(speaker) != 0,
            ["外出しSTG中"] = OutsideFinishEffectActive,
            ["愛高"] = GameSession.Instance.Social.RelationshipLevel(speakerSeat, partnerSeat, 0) == 0,
            ["H相性高"] = Session.CompatibilityBand >= HighVoiceCompatibilityBand,
            ["女同士"] = Session.PairMode == (int)EncounterPairMode.Female,
            ["危険日"] = Session.CycleRisk == RiskyVoiceCyclePhase,
            ["中出しOK"] = (Session.RouteFlags & (int)CampusEncounterReplyFlags.InternalAllowed) != 0,
            ["外出しお願い"] = (Session.RouteFlags & (int)CampusEncounterReplyFlags.WithdrawRequested) != 0,
            ["中出し好き"] = Session.PairMode == (int)EncounterPairMode.Mixed && (self.Preferences & CreampiesVoicePreferenceMask) != 0,
            ["自分連続絶頂"] = self.Climaxes + self.SharedClimaxes > 0,
            ["相手連続絶頂"] = partner.Climaxes + partner.SharedClimaxes > 0,
            ["やられる"] = (selfRoute & OriginalReceivingRouteMask) != 0,
            ["やられ許容"] = (selfRoute & OriginalAcceptedRouteFlag) != 0,
            ["やってる"] = (partnerRoute & OriginalReceivingRouteMask) != 0,
            ["貞操Lv2以下"] = self.Actor.Virtue <= 1,
            ["貞操Lv3以上"] = self.Actor.Virtue >= 2,
            ["非性愛対象"] = VoiceOrientationWeights[orientationIndex] <= 1,
            // Controller+64 is initialized to zero; no stock nonzero producer is confirmed.
            ["見られてる"] = false,
        };
        if (_style is { } style)
        {
            voiceConditions["生挿入"] = Session.PairMode == (int)EncounterPairMode.Mixed && !Session.Condom;
            voiceConditions["男主導"] = style.ForcedPrimaryGender == 0 && !primary && partner.Gender == 0;
            voiceConditions["女主導"] = style.ForcedPrimaryGender == 1 && primary && self.Gender == 1;
            voiceConditions["同時絶頂"] = style.Fields[VoiceRoleColumn].Contains('両');
        }
        // 479700/478B00 copy the route flags into controller+60. 49B590 uses
        // bits 2/4 for the original participant slots, independent of role swaps.
        bool initiatorFirst = (_request.InitiatorSeat == _playerSeat) == ((Session.RouteFlags & CampusEncounterSession.ReversedOriginalOrderFlag) == 0);
        int unwillingFlag = speaker.Initiator == initiatorFirst ? FirstOriginalUnwillingFlag : SecondOriginalUnwillingFlag;
        bool unwilling = (Session.RouteFlags & unwillingFlag) != 0;
        bool? preference = _style is { } currentStyle && Session.CurrentPreferenceMatches(currentStyle) is var matches
            ? (speaker.Initiator ? matches.Initiator : matches.Recipient) > 0 : null;

        int speakerPartMask = 0;
        if (_style is { } styleForParts)
        {
            speakerPartMask = EncounterVoiceParts(styleForParts, primary, self.Gender);
        }
        int speedClass = EncounterVoiceTable.SpeedClass(_speed);
        bool allowsKiss = _style?.Fields[VoiceKissColumn] != "0" && _style is not null;

        return new(
            speakerPartMask,
            speedClass,
            allowsKiss,
            false,
            preference,
            speaker.Expression,
            unwilling,
            voiceConditions);
    }

    private bool EncounterSpeakerIsOriginalFirst(EncounterSpeaker speaker)
    {
        bool initiatorFirst = (_request.InitiatorSeat == _playerSeat) == ((Session.RouteFlags & CampusEncounterSession.ReversedOriginalOrderFlag) == 0);

        return speaker.Initiator == initiatorFirst;
    }

    private int OriginalSpeakerRouteFlags(EncounterSpeaker speaker)
    {
        return Session.RouteFlags >> (EncounterSpeakerIsOriginalFirst(speaker) ? 0 : OriginalRouteSlotShift);
    }

    private int EncounterInitialContact(EncounterSpeaker speaker)
    {
        var self = speaker.Initiator ? Session.Initiator : Session.Recipient;
        if (self.Gender != 1 || _style is not { } style)
        {
            return 0;
        }

        int contactPartMask = style.Category switch
        {
            (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax => VaginalVoicePart,
            (int)EncounterStyleCategory.Anal or (int)EncounterStyleCategory.AnalClimax => AnalVoicePart,
            _ => 0,
        };
        bool primary = speaker.Initiator == _motion.InitiatorIsPrimary;
        int parts = EncounterVoiceParts(style, primary, self.Gender);
        int inexperienced = (self.Experienced ? 0 : VaginalVoicePart) | (self.AnalExperience ? 0 : AnalVoicePart);

        return contactPartMask & parts & inexperienced;
    }

    private static int EncounterVoiceParts(EncounterStyle style, bool primary, int gender)
    {
        int parts = EncounterVoiceTable.Parts(style.Fields[primary ? PrimaryVoicePartsColumn : PartnerVoicePartsColumn]);
        if (gender == 1 && (parts & PenileVoicePart) != 0)
        {
            parts = (parts & ~PenileVoicePart) | BreathingVoicePart;
        }

        return parts;
    }

    private static void ApplyEncounterVoiceVolume(EncounterSpeaker speaker)
    {
        var settings = GameSettings.Instance;
        string personalityKey = GameSettings.Personalities[speaker.Member.Personality].ToLowerInvariant();
        var player = speaker.Player;
        float volumeDb = MutedVoiceVolumeDb;
        string enabledKey = personalityKey + "_enabled";
        if (settings.GetValue("sound", enabledKey).AsBool())
        {
            string volumeKey = personalityKey + "_volume";
            float volume = settings.GetValue("sound", volumeKey).AsSingle() / VoiceVolumePercentageDivisor;
            volumeDb = settings.ChannelVolumeDb("voice", volume);
        }
        player.VolumeDb = volumeDb;
    }
}
