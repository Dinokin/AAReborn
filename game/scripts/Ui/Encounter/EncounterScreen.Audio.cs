using AAReborn.Content.Original;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Audio.Encounter;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private enum EncounterContact
    {
        None = 0,
        Vaginal = 1,
        Anal = 2,
    }

    private const int VoicePreClimaxPhase = 0;
    private const int VoiceClimaxPhase = 1;
    private const int VoiceRecoveryStartPhase = 3;
    private const int MinimumPreferenceVoicePriority = 4;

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
            if (member.Gender != 1 || Assets.Instance.Personalities.Find(member.Personality) is null)
                return;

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
            if (Session.Ending)
            {
                speaker.Player.Stop();
                continue;
            }
            if (!OutsideFinishEffectActive && _style is { Category: >= (int)EncounterStyleCategory.CaressClimax } &&
                (int)Session.EndingPhase < VoiceRecoveryStartPhase)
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
                    PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Action);

                // 0x495805 refreshes the eyes after dispatching the request, even when no voice starts.
                RefreshEncounterActionEyeOpenness(speaker);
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
            if (!speaker.Player.Playing && speaker.Queued.TryDequeue(out var queued))
                PlayEncounterEntry(speaker, queued);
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
                RefreshEncounterActionEyeOpenness(speaker);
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

        string roles = style.ClimaxRoles;
        bool both = roles.Contains('両');
        bool hasResultRole = both || roles.Contains('責') || roles.Contains('受');
        var matches = Session.CurrentPreferenceMatches(style);
        foreach (var speaker in _encounterSpeakers)
        {
            bool primary = speaker.Initiator == Session.PlaybackRoles.InitiatorPrimary;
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
        if (_encounterVoices is null)
            return false;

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
            !EncounterVoiceTable.CanInterrupt(selectedVoice, currentVoice))
        {
            return false;
        }

        return PlayEncounterEntry(speaker, selectedVoice);
    }

    private bool PlayEncounterEntry(EncounterSpeaker speaker, EncounterVoiceTable.Entry voiceEntry)
    {
        string suffix = "_" + voiceEntry.Stem;
        if (CharacterVoice.LoadLine(Assets.Instance, speaker.Member.Personality, suffix) is not { } stream)
            return false;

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
            pitch = CharacterVoice.PitchScale(RosterCard.ReadVoicePitchSelector(nativeCard));
        }
        player.PitchScale = pitch;
        ApplyEncounterVoiceVolume(speaker);
        speaker.Player.Play();

        return true;
    }

    private bool PlayEncounterPreference(EncounterSpeaker speaker)
    {
        if (_preferenceVoices is null || _encounterVoices is null || _style is not { } style ||
            Session.ReceivingRouteFlags(speaker.Initiator, _playerSeat) != 0 ||
            speaker.Player.Playing && speaker.Current is { Priority: >= MinimumPreferenceVoicePriority })
        {
            return false;
        }

        bool primary = speaker.Initiator == Session.PlaybackRoles.InitiatorPrimary;
        var self = speaker.Initiator ? Session.Initiator : Session.Recipient;
        var partner = speaker.Initiator ? Session.Recipient : Session.Initiator;
        int selfPartMask = EncounterVoiceTable.PartMask(style, primary, self.Gender);
        int partnerPartMask = EncounterVoiceTable.PartMask(style, !primary, partner.Gender);
        int compatibilityBand = Session.CompatibilityBand;
        bool isFirstVaginalContact = (EncounterVoiceTable.InitialContact(style, primary, self) & EncounterVoiceTable.VaginalVoicePart) != 0;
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

        var interlude = _encounterVoices.Select(
            (int)EncounterVoiceKind.Interlude,
            EncounterVoiceContext(speaker),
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
        var playback = new EncounterVoiceTable.PlaybackState(_style, Session.PlaybackRoles.InitiatorPrimary, _speed, _playerSeat)
        {
            OutsideFinishEffectActive = OutsideFinishEffectActive
        };
        int seat = speaker.Initiator ? _request.InitiatorSeat : _request.RecipientSeat;
        int partnerSeat = speaker.Initiator ? _request.RecipientSeat : _request.InitiatorSeat;

        return EncounterVoiceTable.ContextForPlayback(Session, playback, new(speaker.Initiator, speaker.Expression, seat, partnerSeat), GameSession.Instance.Social);
    }

    private static void ApplyEncounterVoiceVolume(EncounterSpeaker speaker)
    {
        var settings = GameSettings.Instance;
        speaker.Player.VolumeDb = settings.ChannelVolumeDb("voice", settings.PersonalityVoiceGain(speaker.Member.Personality));
    }
}
