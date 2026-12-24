using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Audio.Encounter;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;
using Godot;
using Environment = System.Environment;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private const int MaxPreparedActions = 3;
    private const int MissingVoiceRetryMilliseconds = 1000;
    private const int VoicePreClimaxPhase = 0;
    private const int VoiceClimaxPhase = 1;
    private const int VoiceRecoveryStartPhase = 3;
    private const int MaleVoiceGender = 0;
    private const int MinimumPreferenceVoicePriority = 4;
    private const double MinimumPreClimaxVariantSeconds = 10;

    private readonly List<EncounterSpeaker> _encounterSpeakers = [];
    private EncounterVoiceTable? _encounterVoices;
    private double _preClimaxVoiceElapsed;
    private EncounterPreferenceVoices? _preferenceVoices;
    private EncounterSubtitles _subtitles = null!;

    internal Func<bool>? IsEncounterWatched { get; set; }

    private void AddEncounterSubtitles()
    {
        _subtitles = new EncounterSubtitles
        {
            Name = "EncounterSubtitles"
        };

        AddChild(_subtitles);
        _subtitles.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private void InitializeEncounterAudio(RosterMember initiator, RosterMember recipient)
    {
        byte[]? voiceTableBytes = Assets.Instance.ReadMember("jg2p09_00_00", "H_Voice.lst");

        if (voiceTableBytes is null)
            return;

        _encounterVoices = new EncounterVoiceTable(voiceTableBytes);

        if (Assets.Instance.ReadMember("jg2p09_00_00", "H_TasteHitVoice.lst") is { } linked)
            _preferenceVoices = new EncounterPreferenceVoices(linked);

        Add(initiator, true);
        Add(recipient, false);

        if (IsNodeReady())
            StartBreathingVoices();
        else
            Ready += StartBreathingVoices;

        void StartBreathingVoices()
        {
            foreach (EncounterSpeaker speaker in _encounterSpeakers)
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Breathing, true);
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
        foreach (EncounterSpeaker speaker in _encounterSpeakers)
        {
            if (Session.Ending)
            {
                StopEncounterVoice(speaker);

                continue;
            }

            if (!OutsideFinishEffectActive && _style is { Category: >= (int)EncounterStyleCategory.CaressClimax } && (int)Session.EndingPhase < VoiceRecoveryStartPhase)
                continue;

            if (speaker.Queued.Count > 0)
                continue;

            // Motion-boundary requests below handle slow speech and speed changes.
            bool canRefreshActionVoice = _style is { Category: < (int)EncounterStyleCategory.CaressClimax } && _clock.Speed >= EncounterVoiceTable.MinimumMediumSpeed;

            if (canRefreshActionVoice && (!speaker.Player.Playing || speaker.Current is { Loop: true }))
            {
                CampusEncounterSession.PreferenceMatches matches = Session.CurrentPreferenceMatches;
                bool preferred = (speaker.Initiator ? matches.Initiator : matches.Recipient) > 0;
                // 0x49574E includes the default speed in the preference voice range.
                bool playedPreferencePair = preferred && _clock.Speed <= EncounterVoiceTable.MaximumMediumSpeed && speaker.Current?.Kind != (int)EncounterVoiceKind.Preference && PlayEncounterPreference(speaker);

                if (!playedPreferencePair)
                    PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Action);

                // 0x495805 refreshes the eyes after dispatching the request, even when no voice starts.
                RefreshEncounterActionEyeOpenness(speaker);
            }

            if (!speaker.Player.Playing)
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Breathing);
        }
    }

    private void TickEncounterQueuedAudio()
    {
        // 4806D0 advances the phase before 49BAB0 starts queued speech.
        foreach (EncounterSpeaker speaker in _encounterSpeakers)
        {
            if (speaker.Queued.Count == 0 || speaker.Player.Playing)
                continue;

            QueuedEncounterVoice queued = speaker.Queued.Dequeue();
            PlayEncounterEntry(speaker, queued.Entry, queued.Preparation?.TakeIfReady());
        }
    }

    private void EncounterAudioPositionChanged(EncounterStyle? previousStyle, EncounterStyle currentStyle)
    {
        StopEncounterLoopEffects();
        int newContact = CampusEncounterSession.ContactParts(currentStyle);
        bool beginsContact = newContact != 0 && newContact != CampusEncounterSession.ContactParts(previousStyle);

        // 4818F0 stops the previous position's voices before its next dispatch.
        foreach (EncounterSpeaker speaker in _encounterSpeakers)
            StopEncounterVoice(speaker);

        if (currentStyle.Category >= (int)EncounterStyleCategory.CaressClimax)
        {
            EncounterAudioPhaseChanged(VoicePreClimaxPhase);

            return;
        }

        EncounterExpressionState faceState = beginsContact ? EncounterExpressionState.Insertion : EncounterExpressionState.Action;
        RefreshEncounterFaces(faceState);

        if (beginsContact)
            foreach (EncounterSpeaker speaker in _encounterSpeakers)
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Insertion, true);
    }

    private void EncounterAudioMotionBoundary()
    {
        EncounterEffectsMotionBoundary();

        if (!_motion.PrimaryActionBoundary)
            return;

        foreach (EncounterSpeaker speaker in _encounterSpeakers)
        {
            bool changedSpeed = speaker.Current is { Speed: >= 0 } currentVoice && currentVoice.Speed != EncounterVoiceTable.SpeedClass(_clock.Speed);
            bool slow = _clock.Speed < EncounterVoiceTable.MinimumMediumSpeed;

            if (slow || changedSpeed)
            {
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Action, !slow && changedSpeed);
                RefreshEncounterActionEyeOpenness(speaker);
            }
        }
    }

    private void EncounterAudioOutsideFinish()
    {
        StopEncounterLoopEffects();
        RefreshEncounterFaces(EncounterExpressionState.OutsideWait);

        foreach (EncounterSpeaker speaker in _encounterSpeakers)
            PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Breathing, true);
    }

    private void EncounterAudioPhaseChanged(int endingPhase)
    {
        if (_style is not { } style)
            return;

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

        foreach (EncounterSpeaker speaker in _encounterSpeakers)
        {
            bool male = speaker.Member.Gender == MaleVoiceGender;

            if (startsTimingPhase && male)
            {
                DiscardQueuedEncounterVoices(speaker);

                if (endingPhase == VoiceClimaxPhase)
                    StopEncounterVoice(speaker);
            }

            EncounterVoiceTable.Entry? selected = DispatchEncounterEndingVoice(speaker, style, endingPhase);

            if (endingPhase == VoicePreClimaxPhase)
                speaker.UsesPreClimaxVariantTiming = selected is { IsVariant: true } && (!male || (!selected.Loop && speaker.Player.Playing));
        }

        EncounterExpressionState faceState = endingPhase >= VoiceRecoveryStartPhase ? EncounterExpressionState.Recovery : EncounterExpressionState.Action;
        RefreshEncounterFaces(faceState, false);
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
        CampusEncounterSession.Participant participant = speaker.Initiator ? Session.Initiator : Session.Recipient;
        bool expressionEvent = endingPhase == VoicePreClimaxPhase && participant.PreClimaxExpressionEvent;

        int voiceKind = endingPhase switch
        {
            VoicePreClimaxPhase => !hasResultRole ? (int)EncounterVoiceKind.Breathing : both ? (int)EncounterVoiceKind.BothBefore : self ? (int)EncounterVoiceKind.SelfBefore : (int)EncounterVoiceKind.PartnerBefore,
            VoiceClimaxPhase => !hasResultRole ? (int)EncounterVoiceKind.Breathing : both ? (int)EncounterVoiceKind.BothClimax : self ? (int)EncounterVoiceKind.SelfClimax : (int)EncounterVoiceKind.PartnerClimax,
            // 496CA0 tests the role index against this mask.
            >= VoiceRecoveryStartPhase => (int)EncounterVoiceKind.PartnerAfter - (((primary ? 0 : 1) & (primaryClimaxes ? 1 : secondaryClimaxes ? 2 : 0)) != 0 ? 1 : 0),
            _ => -1
        };

        if (voiceKind < 0)
            return null;

        EncounterVoiceCondition eventFlags = expressionEvent ? EncounterVoiceCondition.ExpressionEvent : EncounterVoiceCondition.None;
        EncounterVoiceTable.Entry? selected = SelectEncounterVoice(speaker, voiceKind, eventFlags);

        if (selected is not null)
            PlayDirectEncounterVoice(speaker, selected);

        return selected;
    }

    private bool PreClimaxVoicesFinished(EncounterStyle style, double delta)
    {
        bool voicesFinished = EncounterVoicesFinished();

        if (!_encounterSpeakers.Any(static speaker => speaker.UsesPreClimaxVariantTiming))
            return voicesFinished;

        // 496190 advances once the minimum time has passed and all voices have finished.
        bool canAdvance = _preClimaxVoiceElapsed >= MinimumPreClimaxVariantSeconds && voicesFinished;
        _preClimaxVoiceElapsed += delta;

        if (canAdvance)
            return true;

        // 496190 replays lead-in variants only for female actors. AA2Unlimited also starts variants for male actors at 496360.
        foreach (EncounterSpeaker speaker in _encounterSpeakers)
        {
            if (speaker.Member.Gender != MaleVoiceGender && speaker.UsesPreClimaxVariantTiming && !speaker.Player.Playing)
                DispatchEncounterEndingVoice(speaker, style, VoicePreClimaxPhase);
        }

        return false;
    }

    private bool EncounterVoicesFinished()
    {
        // 481FF0 checks both channels' DirectSound playing status, including loops.
        foreach (EncounterSpeaker speaker in _encounterSpeakers)
        {
            if (speaker.Player.Playing)
                return false;
        }

        return true;
    }

    private void StopEncounterAudio()
    {
        foreach (EncounterSpeaker speaker in _encounterSpeakers)
        {
            DiscardQueuedEncounterVoices(speaker);

            foreach (QueuedDialogueVoice pending in speaker.Actions.Values)
                pending.Discard();

            speaker.Actions.Clear();
            StopEncounterVoice(speaker);
        }

        foreach (AudioStreamPlayer effect in _encounterEffects.Values)
            effect.Stop();
    }

    private void StopEncounterVoice(EncounterSpeaker speaker)
    {
        if (speaker.Stopped)
            return;

        speaker.Stopped = true;
        speaker.Player.Stop();
        _subtitles.Clear(speaker.Player);
    }

    private static void DiscardQueuedEncounterVoices(EncounterSpeaker speaker)
    {
        while (speaker.Queued.TryDequeue(out QueuedEncounterVoice queued))
            queued.Preparation?.Discard();
    }

    private bool PlayEncounterVoice(EncounterSpeaker speaker, int voiceKind, bool force = false)
    {
        EncounterVoiceTable.Entry? selectedVoice = SelectEncounterVoice(speaker, voiceKind, EncounterVoiceCondition.None);

        if (selectedVoice is null || (!force && speaker.Player.Playing && speaker.Current is { } currentVoice && !EncounterVoiceTable.CanInterrupt(selectedVoice, currentVoice)))
            return false;

        PlayDirectEncounterVoice(speaker, selectedVoice);

        return true;
    }

    private EncounterVoiceTable.Entry? SelectEncounterVoice(EncounterSpeaker speaker, int voiceKind, EncounterVoiceCondition eventFlags)
    {
        if (_encounterVoices is null)
            return null;

        EncounterVoiceTable.Context context = EncounterVoiceContext(speaker, voiceKind, eventFlags);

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
        bool replay = prepared is null && speaker.Mouth is not null && speaker.Current is { } previous && previous.Stem == voiceEntry.Stem && previous.Loop == voiceEntry.Loop;

        if (!replay && prepared is null && speaker.Actions.Remove(voiceEntry.Stem, out QueuedDialogueVoice? pending))
            prepared = pending.TakeIfReady();

        // 49B260 keeps the selection even when the audio resource is unavailable.
        speaker.Current = voiceEntry;
        speaker.Played.Add(voiceEntry.SourceRecord);
        AudioStream? stream = replay ? speaker.Player.Stream : prepared?.Stream;

        // Unvoiced personalities can request the same breathing clip on every frame.
        if (stream is null && !speaker.IsMissing(voiceEntry.Stem))
        {
            using var assetContext = new Assets.CharacterAssetContext(speaker.Member);
            stream = CharacterVoice.LoadLine(Assets.Instance, speaker.Member.Personality, "_" + voiceEntry.Stem);

            if (stream is null)
                speaker.RememberMissing(voiceEntry.Stem);
        }

        if (stream is null)
        {
            StopEncounterVoice(speaker);
            speaker.Mouth = null;

            return;
        }

        string voiceMemberName = replay ? speaker.VoiceName : stream.ResourceName;

        if (voiceEntry.Loop && !replay)
        {
            stream = LoopEncounterStream(stream, "Unsupported encounter voice stream.");
            prepared?.Stream.Dispose();
        }

        if (replay)
            speaker.Mouth!.Reset();
        else
            speaker.Mouth = prepared?.Mouth ?? new VoiceMouth(stream);

        speaker.VoiceName = voiceMemberName;
        SelectEncounterVoiceFace(speaker, voiceEntry);
        speaker.Player.Stream = stream;
        AudioStreamPlayer player = speaker.Player;
        player.PitchScale = CharacterVoice.PitchScale(speaker.Member);
        ApplyEncounterVoiceVolume(speaker);
        speaker.Stopped = false;
        speaker.Player.Play();

        if (voiceEntry.Kind is (int)EncounterVoiceKind.Insertion or (int)EncounterVoiceKind.Action)
            PrepareActionVoices(speaker);

        if (GameSettings.Instance.SubtitlesEnabled)
            _subtitles.Begin(player, Assets.Instance.Subtitles.Find(voiceMemberName), $"{speaker.Member.Family} {speaker.Member.Given}".Trim(), voiceEntry.Loop);
    }

    private void PrepareActionVoices(EncounterSpeaker speaker)
    {
        if (_encounterVoices is null || !Assets.Instance.CanPrepareVoices)
            return;

        // Prepare alternatives during playback. Selection and its random draw still happen at dispatch.
        EncounterVoiceTable.Context context = EncounterVoiceContext(speaker, (int)EncounterVoiceKind.Action, EncounterVoiceCondition.None);

        List<EncounterVoiceTable.Entry> candidates = _encounterVoices.Candidates((int)EncounterVoiceKind.Action, context, speaker.Played);

        foreach ((string stem, QueuedDialogueVoice pending) in speaker.Actions)
        {
            if (StillEligible(stem))
                continue;

            speaker.Actions.Remove(stem);
            pending.Discard();
        }

        foreach (EncounterVoiceTable.Entry candidate in candidates)
        {
            if (speaker.Actions.Count == MaxPreparedActions)
                break;

            if (candidate.Stem == speaker.Current?.Stem || speaker.Actions.ContainsKey(candidate.Stem) || speaker.IsMissing(candidate.Stem))
                continue;

            if (CharacterVoice.ResolveLine(Assets.Instance, speaker.Member.Personality, "_" + candidate.Stem) is not { } resource)
                continue;

            speaker.Actions.Add(candidate.Stem, new QueuedDialogueVoice(resource, true));
        }

        bool StillEligible(string stem)
        {
            foreach (EncounterVoiceTable.Entry candidate in candidates)
            {
                if (candidate.Stem == stem)
                    return true;
            }

            return false;
        }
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
        if (_preferenceVoices is null || _encounterVoices is null || _style is not { } style || Session.ReceivingRouteFlags(speaker.Initiator, _playerSeat) != 0 || (speaker.Player.Playing && speaker.Current is { Priority: >= MinimumPreferenceVoicePriority }))
            return false;

        bool primary = speaker.Initiator == Session.PlaybackRoles.InitiatorPrimary;
        CampusEncounterSession.Participant self = speaker.Initiator ? Session.Initiator : Session.Recipient;
        CampusEncounterSession.Participant partner = speaker.Initiator ? Session.Recipient : Session.Initiator;
        int selfPartMask = EncounterVoiceTable.PartMask(style, primary, self.Gender);
        int partnerPartMask = EncounterVoiceTable.PartMask(style, !primary, partner.Gender);
        int compatibilityBand = Session.CompatibilityBand;
        bool isFirstVaginalContact = (EncounterVoiceTable.InitialContact(style, selfPartMask, self) & EncounterVoiceTable.VaginalVoicePart) != 0;
        bool isFemalePair = Session.PairMode == (int)EncounterPairMode.Female;
        var preferenceContext = new EncounterPreferenceVoices.Context(selfPartMask, partnerPartMask, compatibilityBand, self.ExpressionActive, isFirstVaginalContact, isFemalePair);

        if (_preferenceVoices.Select(preferenceContext, () => Random.Shared.Next()) is not { } pair)
            return false;

        PlayDirectEncounterVoice(speaker, pair.First.Voice);
        EncounterVoiceTable.Entry? interlude = SelectEncounterVoice(speaker, (int)EncounterVoiceKind.Interlude, EncounterVoiceCondition.None);

        if (interlude is not null)
            QueueEncounterVoice(speaker, interlude);

        QueueEncounterVoice(speaker, pair.Second.Voice);

        return true;
    }

    private static void QueueEncounterVoice(EncounterSpeaker speaker, EncounterVoiceTable.Entry entry)
    {
        PersonalityResource? resource = CharacterVoice.ResolveLine(Assets.Instance, speaker.Member.Personality, "_" + entry.Stem);
        QueuedDialogueVoice? preparation = resource is null ? null : new QueuedDialogueVoice(resource, !entry.Loop);
        speaker.Queued.Enqueue(new QueuedEncounterVoice(entry, preparation));
    }

    private EncounterVoiceTable.Context EncounterVoiceContext(EncounterSpeaker speaker, int voiceKind, EncounterVoiceCondition eventFlags)
    {
        var playback = new EncounterVoiceTable.PlaybackState(_style, Session.PlaybackRoles.InitiatorPrimary, _clock.Speed, _playerSeat)
        {
            EventFlags = eventFlags,
            BeingWatched = _encounterVoices!.UsesWatchedCondition(voiceKind) && IsEncounterWatched?.Invoke() == true,
            OutsideFinishEffectActive = OutsideFinishEffectActive
        };

        return EncounterVoiceTable.ContextForPlayback(Session, playback, speaker.Initiator, GameSession.Instance.Social);
    }

    private static void ApplyEncounterVoiceVolume(EncounterSpeaker speaker)
    {
        GameSettings settings = GameSettings.Instance;
        speaker.Player.VolumeDb = settings.ChannelVolumeDb("voice", settings.PersonalityVoiceGain(speaker.Member.Personality));
    }

    private sealed class EncounterSpeaker(RosterMember member, bool initiator, AudioStreamPlayer player)
    {
        internal readonly Dictionary<string, QueuedDialogueVoice> Actions = new(MaxPreparedActions);
        internal readonly bool Initiator = initiator;
        internal readonly RosterMember Member = member;
        internal readonly HashSet<int> Played = [];
        internal readonly AudioStreamPlayer Player = player;
        internal readonly Queue<QueuedEncounterVoice> Queued = [];
        internal EncounterVoiceTable.Entry? Current;

        internal VoiceMouth? Mouth;
        internal bool Stopped;
        internal bool UsesPreClimaxVariantTiming;
        internal string VoiceName = "";
        private Dictionary<string, long>? _missingClips;
        private int _missingGeneration;

        internal bool IsMissing(string stem) => _missingGeneration == Assets.Instance.ClassCacheGeneration && _missingClips is not null && _missingClips.TryGetValue(stem, out long retryAt) && Environment.TickCount64 < retryAt;

        internal void RememberMissing(string stem)
        {
            if (_missingGeneration != Assets.Instance.ClassCacheGeneration)
            {
                _missingClips?.Clear();
                _missingGeneration = Assets.Instance.ClassCacheGeneration;
            }

            (_missingClips ??= [])[stem] = Environment.TickCount64 + MissingVoiceRetryMilliseconds;
        }
    }

    private readonly record struct QueuedEncounterVoice(EncounterVoiceTable.Entry Entry, QueuedDialogueVoice? Preparation);
}