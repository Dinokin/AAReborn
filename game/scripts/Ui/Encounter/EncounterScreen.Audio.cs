using AAReborn.Content.Original;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Audio.Encounter;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private const int VoicePreClimaxPhase = 0;
    private const int VoiceClimaxPhase = 1;
    private const int VoiceRecoveryStartPhase = 3;
    private const int MaleVoiceGender = 0;
    private const int MinimumPreferenceVoicePriority = 4;
    private const double MinimumPreClimaxVariantSeconds = 10;

    private sealed class EncounterSpeaker(RosterMember member, bool initiator, AudioStreamPlayer player)
    {
        internal readonly RosterMember Member = member;
        internal readonly bool Initiator = initiator;
        internal readonly AudioStreamPlayer Player = player;
        internal readonly HashSet<int> Played = [];
        internal readonly Queue<QueuedEncounterVoice> Queued = [];
        internal EncounterVoiceTable.Entry? Current;
        internal VoiceMouth? Mouth;
        internal HashSet<string>? MissingClips;
        internal bool UsesPreClimaxVariantTiming;
    }

    private readonly List<EncounterSpeaker> _encounterSpeakers = [];
    private EncounterSubtitles _subtitles = null!;
    private EncounterVoiceTable? _encounterVoices;
    private EncounterPreferenceVoices? _preferenceVoices;
    private double _preClimaxVoiceElapsed;
    private bool _hasEndingTimingVoice;

    private bool UseEndingMotionTiming => Session.PairMode == (int)EncounterPairMode.Male && !_hasEndingTimingVoice;

    private void AddEncounterSubtitles()
    {
        _subtitles = new() { Name = "EncounterSubtitles" };
        AddChild(_subtitles);
        _subtitles.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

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
            // DEVIATION: retail excludes male actors; now any known personality can speak. Reason: AA2Unlimited and voice packs supply male clips.
            if (Assets.Instance.Personalities.Find(member.Personality) is null)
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

    private void TickEncounterAudio()
    {
        foreach (var speaker in _encounterSpeakers)
        {
            ApplyEncounterVoiceVolume(speaker);
            if (Session.Ending)
            {
                StopEncounterVoice(speaker);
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
                var matches = Session.CurrentPreferenceMatches;
                bool preferred = (speaker.Initiator ? matches.Initiator : matches.Recipient) > 0;
                // 0x49574E includes the default speed in the preference voice range.
                bool playedPreferencePair = preferred && _speed <= EncounterVoiceTable.MaximumMediumSpeed && speaker.Current?.Kind != (int)EncounterVoiceKind.Preference &&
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

    private readonly record struct QueuedEncounterVoice(EncounterVoiceTable.Entry Entry, QueuedDialogueVoice? Preparation);

    private void TickEncounterQueuedAudio()
    {
        // 4806D0 advances the phase before 49BAB0 starts queued speech.
        foreach (var speaker in _encounterSpeakers)
        {
            if (!speaker.Player.Playing && speaker.Queued.TryDequeue(out var queued))
                PlayEncounterEntry(speaker, queued.Entry, queued.Preparation?.TakeIfReady());
        }
    }

    private void EncounterAudioPositionChanged(EncounterStyle? previousStyle, EncounterStyle currentStyle)
    {
        StopEncounterLoopEffects();
        int newContact = CampusEncounterSession.ContactParts(currentStyle);
        bool beginsContact = newContact != 0 && newContact != CampusEncounterSession.ContactParts(previousStyle);

        // 4818F0 stops the previous position's voices before its next dispatch.
        foreach (var speaker in _encounterSpeakers)
            StopEncounterVoice(speaker);

        if (currentStyle.Category >= (int)EncounterStyleCategory.CaressClimax)
        {
            EncounterAudioPhaseChanged(VoicePreClimaxPhase);

            return;
        }

        var faceState = beginsContact ? EncounterExpressionState.Insertion : EncounterExpressionState.Action;
        RefreshEncounterFaces(faceState);

        if (beginsContact)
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
            PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Breathing, force: true);
    }

    private void EncounterAudioPhaseChanged(int endingPhase)
    {
        if (_style is not { } style)
        {
            return;
        }

        if (endingPhase == VoicePreClimaxPhase)
        {
            _preClimaxVoiceElapsed = 0;
            EncounterEffectsPreClimaxStarted();
        }
        else
        {
            StopEncounterLoopEffects();
        }

        bool startsTimingPhase = endingPhase is VoicePreClimaxPhase or VoiceClimaxPhase;
        if (startsTimingPhase)
            _hasEndingTimingVoice = false;

        foreach (var speaker in _encounterSpeakers)
        {
            bool male = speaker.Member.Gender == MaleVoiceGender;
            if (startsTimingPhase && male)
            {
                DiscardQueuedEncounterVoices(speaker);
                if (endingPhase == VoiceClimaxPhase)
                    StopEncounterVoice(speaker);
            }

            var selected = DispatchEncounterEndingVoice(speaker, style, endingPhase);
            bool startedTimingVoice = selected is { Loop: false } && speaker.Player.Playing;
            if (startsTimingPhase && startedTimingVoice)
                _hasEndingTimingVoice = true;

            if (endingPhase == VoicePreClimaxPhase)
                speaker.UsesPreClimaxVariantTiming = selected is { IsVariant: true } && (!male || startedTimingVoice);
        }
        // DEVIATION: original uses 4x for the lead-in; now silent male pairs use authored speed. Reason: the motion supplies the timing when no voice does.
        if (endingPhase == VoicePreClimaxPhase && UseEndingMotionTiming)
            _speed = StandardPlaybackSpeed;

        var faceState = endingPhase >= VoiceRecoveryStartPhase ? EncounterExpressionState.Recovery : EncounterExpressionState.Action;
        RefreshEncounterFaces(faceState, clearVoice: false);
    }

    private EncounterVoiceTable.Entry? DispatchEncounterEndingVoice(EncounterSpeaker speaker, EncounterStyle style, int endingPhase)
    {
        string roles = style.ClimaxRoles;
        bool both = roles.Contains('両');
        bool primaryClimaxes = both || roles.Contains('責');
        bool secondaryClimaxes = both || roles.Contains('受');
        bool hasResultRole = primaryClimaxes || secondaryClimaxes;
        bool primary = speaker.Initiator == Session.PlaybackRoles.InitiatorPrimary;
        bool self = primary ? primaryClimaxes : secondaryClimaxes;
        var participant = speaker.Initiator ? Session.Initiator : Session.Recipient;
        bool expressionEvent = endingPhase == VoicePreClimaxPhase && participant.PreClimaxExpressionEvent;

        int voiceKind = endingPhase switch
        {
            VoicePreClimaxPhase => !hasResultRole ? (int)EncounterVoiceKind.Breathing : both ? (int)EncounterVoiceKind.BothBefore : self ? (int)EncounterVoiceKind.SelfBefore : (int)EncounterVoiceKind.PartnerBefore,
            VoiceClimaxPhase => !hasResultRole ? (int)EncounterVoiceKind.Breathing : both ? (int)EncounterVoiceKind.BothClimax : self ? (int)EncounterVoiceKind.SelfClimax : (int)EncounterVoiceKind.PartnerClimax,
            // 496CA0 tests the role index against this mask.
            >= VoiceRecoveryStartPhase => (int)EncounterVoiceKind.PartnerAfter - (((primary ? 0 : 1) & (primaryClimaxes ? 1 : secondaryClimaxes ? 2 : 0)) != 0 ? 1 : 0),
            _ => -1,
        };
        if (voiceKind < 0)
            return null;

        var eventFlags = expressionEvent ? EncounterVoiceCondition.ExpressionEvent : EncounterVoiceCondition.None;
        var selected = SelectEncounterVoice(speaker, voiceKind, eventFlags);
        if (selected is not null)
            PlayDirectEncounterVoice(speaker, selected);

        return selected;
    }

    private bool PreClimaxVoicesFinished(EncounterStyle style, double delta, bool useMotionTiming)
    {
        bool voicesFinished = EncounterVoicesFinished(useMotionTiming);
        if (!_encounterSpeakers.Any(static speaker => speaker.UsesPreClimaxVariantTiming))
            return voicesFinished;

        // 496190 advances once the minimum time has passed and all voices have finished.
        bool canAdvance = _preClimaxVoiceElapsed >= MinimumPreClimaxVariantSeconds && voicesFinished;
        _preClimaxVoiceElapsed += delta;
        if (canAdvance)
            return true;

        // 496190 replays lead-in variants only for female actors. AA2Unlimited also starts variants for male actors at 496360.
        foreach (var speaker in _encounterSpeakers)
            if (speaker.Member.Gender != MaleVoiceGender && speaker.UsesPreClimaxVariantTiming && !speaker.Player.Playing)
                DispatchEncounterEndingVoice(speaker, style, VoicePreClimaxPhase);

        return false;
    }

    private bool EncounterVoicesFinished(bool useMotionTiming)
    {
        // 481FF0 checks both channels' DirectSound playing status, including loops.
        // DEVIATION: original waits for loops; now the unvoiced male-pair motion fallback ignores them. Reason: an ambient loop has no ending event.
        foreach (var speaker in _encounterSpeakers)
            if (speaker.Player.Playing && (!useMotionTiming || speaker.Current is not { Loop: true }))
                return false;

        return true;
    }

    private void StopEncounterAudio()
    {
        foreach (var speaker in _encounterSpeakers)
        {
            DiscardQueuedEncounterVoices(speaker);
            StopEncounterVoice(speaker);
        }
        foreach (var effect in _encounterEffects.Values)
            effect.Stop();
    }

    private void StopEncounterVoice(EncounterSpeaker speaker)
    {
        speaker.Player.Stop();
        _subtitles.Clear(speaker.Player);
    }

    private static void DiscardQueuedEncounterVoices(EncounterSpeaker speaker)
    {
        while (speaker.Queued.TryDequeue(out var queued))
            queued.Preparation?.Discard();
    }

    private bool PlayEncounterVoice(EncounterSpeaker speaker, int voiceKind, bool force = false)
    {
        var selectedVoice = SelectEncounterVoice(speaker, voiceKind, EncounterVoiceCondition.None);
        if (selectedVoice is null || !force && speaker.Player.Playing && speaker.Current is { } currentVoice &&
            !EncounterVoiceTable.CanInterrupt(selectedVoice, currentVoice))
        {
            return false;
        }

        PlayDirectEncounterVoice(speaker, selectedVoice);

        return true;
    }

    private EncounterVoiceTable.Entry? SelectEncounterVoice(EncounterSpeaker speaker, int voiceKind, EncounterVoiceCondition eventFlags)
    {
        if (_encounterVoices is null)
            return null;

        var context = EncounterVoiceContext(speaker, eventFlags);

        return _encounterVoices.Select(voiceKind, context, speaker.Played, speaker.Current, () => Random.Shared.Next());
    }

    private void PlayDirectEncounterVoice(EncounterSpeaker speaker, EncounterVoiceTable.Entry entry)
    {
        // 49B260 clears the queue only for direct dispatch.
        DiscardQueuedEncounterVoices(speaker);
        PlayEncounterEntry(speaker, entry);
    }

    private void PlayEncounterEntry(EncounterSpeaker speaker, EncounterVoiceTable.Entry voiceEntry, PreparedDialogueVoice? prepared = null)
    {
        // 49B260 keeps the selection even when the audio resource is unavailable.
        speaker.Current = voiceEntry;
        speaker.Played.Add(voiceEntry.SourceRecord);
        var stream = prepared?.Stream;
        // Unvoiced personalities can request the same breathing clip on every frame.
        if (stream is null && speaker.MissingClips?.Contains(voiceEntry.Stem) != true)
        {
            using var assetContext = new Assets.CharacterAssetContext(speaker.Member);
            stream = CharacterVoice.LoadLine(Assets.Instance, speaker.Member.Personality, "_" + voiceEntry.Stem);
            if (stream is null && speaker.Member.Gender == MaleVoiceGender)
                (speaker.MissingClips ??= []).Add(voiceEntry.Stem);
        }
        if (stream is null)
        {
            StopEncounterVoice(speaker);
            speaker.Mouth = null;

            return;
        }

        string voiceMemberName = stream.ResourceName;
        if (voiceEntry.Loop)
        {
            stream = LoopEncounterStream(stream, "Unsupported encounter voice stream.");
            prepared?.Stream.Dispose();
        }

        speaker.Mouth = prepared?.Mouth ?? new VoiceMouth(stream);
        SelectEncounterVoiceFace(speaker, voiceEntry);
        speaker.Player.Stream = stream;
        var player = speaker.Player;
        player.PitchScale = CharacterVoice.PitchScale(speaker.Member);
        ApplyEncounterVoiceVolume(speaker);
        speaker.Player.Play();
        if (GameSettings.Instance.SubtitlesEnabled)
            _subtitles.Begin(player, Assets.Instance.Subtitles.Find(voiceMemberName), $"{speaker.Member.Family} {speaker.Member.Given}".Trim(), voiceEntry.Loop);
    }

    private static AudioStream LoopEncounterStream(AudioStream source, string unsupportedMessage)
    {
        var stream = (AudioStream)source.Duplicate();
        switch (stream)
        {
            case AudioStreamWav wav:
                AudioDecoder.LoopWaveToEnd(wav, 0);
                break;
            case AudioStreamOggVorbis vorbis:
                vorbis.Loop = true;
                break;
            default:
                throw new NotSupportedException(unsupportedMessage);
        }

        return stream;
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
        bool isFirstVaginalContact = (EncounterVoiceTable.InitialContact(style, selfPartMask, self) & EncounterVoiceTable.VaginalVoicePart) != 0;
        bool isFemalePair = Session.PairMode == (int)EncounterPairMode.Female;
        var preferenceContext = new EncounterPreferenceVoices.Context(
            selfPartMask,
            partnerPartMask,
            compatibilityBand,
            self.ExpressionActive,
            isFirstVaginalContact,
            isFemalePair);
        if (_preferenceVoices.Select(preferenceContext, () => Random.Shared.Next()) is not { } pair)
        {
            return false;
        }

        PlayDirectEncounterVoice(speaker, pair.First.Voice);
        var interlude = _encounterVoices.Select(
            (int)EncounterVoiceKind.Interlude,
            EncounterVoiceContext(speaker, EncounterVoiceCondition.None),
            speaker.Played,
            speaker.Current,
            () => Random.Shared.Next());
        if (interlude is not null)
        {
            QueueEncounterVoice(speaker, interlude);
        }

        QueueEncounterVoice(speaker, pair.Second.Voice);

        return true;
    }

    private static void QueueEncounterVoice(EncounterSpeaker speaker, EncounterVoiceTable.Entry entry)
    {
        var resource = CharacterVoice.ResolveLine(Assets.Instance, speaker.Member.Personality, "_" + entry.Stem);
        var preparation = resource is null ? null : new QueuedDialogueVoice(resource, animateMouth: !entry.Loop);
        speaker.Queued.Enqueue(new(entry, preparation));
    }

    private EncounterVoiceTable.Context EncounterVoiceContext(EncounterSpeaker speaker, EncounterVoiceCondition eventFlags)
    {
        var playback = new EncounterVoiceTable.PlaybackState(_style, Session.PlaybackRoles.InitiatorPrimary, _speed, _playerSeat)
        {
            EventFlags = eventFlags,
            OutsideFinishEffectActive = OutsideFinishEffectActive
        };

        return EncounterVoiceTable.ContextForPlayback(Session, playback, speaker.Initiator, GameSession.Instance.Social);
    }

    private static void ApplyEncounterVoiceVolume(EncounterSpeaker speaker)
    {
        var settings = GameSettings.Instance;
        speaker.Player.VolumeDb = settings.ChannelVolumeDb("voice", settings.PersonalityVoiceGain(speaker.Member.Personality));
    }
}
