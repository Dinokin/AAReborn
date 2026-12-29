using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Audio.Encounter;
using AAReborn.Characters;
using AAReborn.Characters.Personalities;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Settings;
using Godot;
using Environment = System.Environment;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private const int MissingVoiceRetryMilliseconds = 1000;
    private const int MaleVoiceGender = 0;

    private readonly List<EncounterSpeaker> _encounterSpeakers = [];
    private EncounterVoiceTable? _encounterVoices;
    private EncounterVoicePlayback.PreClimaxTiming _preClimaxTiming;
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

    private static OpeningAudio LoadEncounterVoices()
    {
        if (OriginalEncounterVoiceCatalog.Load() is not { } entries)
            return new OpeningAudio(null, null);

        return new OpeningAudio(new EncounterVoiceTable(entries), OriginalPreferenceVoiceCatalog.Load() is { } linked ? new EncounterPreferenceVoices(linked) : null);
    }

    private void SetEncounterVoices(CampusEncounterActors actors, OpeningAudio audio)
    {
        _playerSeat = actors.PlayerSeat;
        _encounterVoices = audio.Voices;
        _preferenceVoices = audio.Preferences;

        if (_encounterVoices is not null)
            AddEncounterSpeakers(actors.Initiator, actors.Recipient);
    }

    private void PrepareOpeningVoices()
    {
        if (_encounterVoices is not { } voices || !Assets.Instance.CanPrepareVoices)
            return;

        // The opening draw still uses the live playback context when the screen enters the tree.
        var candidates = new List<string>();

        foreach (EncounterSpeaker speaker in _encounterSpeakers)
        {
            candidates.Clear();
            EncounterVoiceTable.Context context = EncounterVoiceContext(speaker, (int)EncounterVoiceKind.Breathing, EncounterVoiceCondition.None);
            voices.AddCandidateStems((int)EncounterVoiceKind.Breathing, context, speaker.Played, candidates);
            QueueCandidates(speaker, candidates, candidates.Count, 0);
        }
    }

    private void InitializeEncounterAudio()
    {
        if (_encounterVoices is null)
            return;

        if (IsNodeReady())
            StartBreathingVoices();
        else
            Ready += StartBreathingVoices;

        void StartBreathingVoices()
        {
            foreach (EncounterSpeaker speaker in _encounterSpeakers)
            {
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Breathing, true);
                DiscardPreparedEncounterVoices(speaker);
            }
        }
    }

    private void AddEncounterSpeakers(RosterMember initiator, RosterMember recipient)
    {
        Add(initiator, true);
        Add(recipient, false);

        void Add(RosterMember member, bool isInitiator)
        {
            // DEVIATION: retail excludes male actors; now any known personality can speak. Reason: AA2Unlimited and voice packs supply male clips.
            if (Assets.Instance.Personalities.Find(member.Personality) is null)
                return;

            var player = new AudioStreamPlayer
            {
                Name = isInitiator ? "InitiatorVoice" : "RecipientVoice"
            };

            player.TreeExiting += player.Stop;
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

            if (!EncounterVoicePlayback.CanRefreshVoices(_style, Session.EndingPhase, OutsideFinishEffectActive))
                continue;

            if (speaker.Queued.Count > 0)
                continue;

            if (EncounterVoicePlayback.CanRefreshAction(_style, _clock.Speed) && (!speaker.Player.Playing || speaker.Current is { Loop: true }))
            {
                if (!PlayEncounterPreference(speaker))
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
            PlayEncounterEntry(speaker, queued.Entry, queued.Preparation?.TakeForPlayback());

            // The last queued line ends a preference pair, so the next refresh skips preference selection.
            if (speaker.Queued.Count == 0 && !speaker.Stopped && EncounterVoicePlayback.CanRefreshAction(_style, _clock.Speed))
                PrepareActionVoices(speaker);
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
            EncounterAudioPhaseChanged(EncounterEndingPhase.Initial);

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
            if (EncounterVoicePlayback.SelectBoundaryCue(speaker.Current, _clock.Speed) is { } cue)
            {
                PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Action, cue.Interrupt);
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

    private void EncounterAudioPhaseChanged(EncounterEndingPhase endingPhase)
    {
        if (_style is not { } style)
            return;

        if (endingPhase == EncounterEndingPhase.Initial)
        {
            _preClimaxTiming = default;
            EncounterEffectsPreClimaxStarted();
        }
        else
        {
            StopEncounterLoopEffects();
        }

        bool startsTimingPhase = endingPhase is EncounterEndingPhase.Initial or EncounterEndingPhase.Climax;

        foreach (EncounterSpeaker speaker in _encounterSpeakers)
        {
            bool male = speaker.Member.Gender == MaleVoiceGender;

            if (startsTimingPhase && male)
            {
                DiscardQueuedEncounterVoices(speaker);

                if (endingPhase == EncounterEndingPhase.Climax)
                    StopEncounterVoice(speaker);
            }

            EncounterVoiceEntry? selected = DispatchEncounterEndingVoice(speaker, style, endingPhase);

            if (endingPhase == EncounterEndingPhase.Initial)
                speaker.ReplayPreClimaxVariant = selected is { IsVariant: true } && _preClimaxTiming.RegisterVariant(male, male && !selected.Loop && speaker.Player.Playing);
        }

        EncounterExpressionState faceState = endingPhase >= EncounterEndingPhase.Recovery ? EncounterExpressionState.Recovery : EncounterExpressionState.Action;
        RefreshEncounterFaces(faceState, false);
    }

    private EncounterVoiceEntry? DispatchEncounterEndingVoice(EncounterSpeaker speaker, EncounterStyle style, EncounterEndingPhase endingPhase)
    {
        if (EncounterVoicePlayback.SelectEndingCue(Session, style, endingPhase, speaker.Initiator) is not { } cue)
            return null;

        EncounterVoiceEntry? selected = SelectEncounterVoice(speaker, (int)cue.Kind, cue.EventFlags);

        if (selected is not null)
            PlayDirectEncounterVoice(speaker, selected);

        return selected;
    }

    private bool PreClimaxVoicesFinished(EncounterStyle style, double delta)
    {
        if (_preClimaxTiming.CanAdvance(delta, EncounterVoicesFinished()))
            return true;

        foreach (EncounterSpeaker speaker in _encounterSpeakers)
        {
            if (speaker.ReplayPreClimaxVariant && !speaker.Player.Playing)
                DispatchEncounterEndingVoice(speaker, style, EncounterEndingPhase.Initial);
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
            DiscardPreparedEncounterVoices(speaker);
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

    private static void DiscardPreparedEncounterVoices(EncounterSpeaker speaker)
    {
        DiscardQueuedEncounterVoices(speaker);

        foreach (QueuedDialogueVoice pending in speaker.Actions.Values)
            pending.Discard();

        speaker.Actions.Clear();
    }

    private static void DiscardQueuedEncounterVoices(EncounterSpeaker speaker)
    {
        while (speaker.Queued.TryDequeue(out QueuedEncounterVoice queued))
            queued.Preparation?.Discard();
    }

    private bool PlayEncounterVoice(EncounterSpeaker speaker, int voiceKind, bool force = false)
    {
        EncounterVoiceEntry? selectedVoice = SelectEncounterVoice(speaker, voiceKind, EncounterVoiceCondition.None);

        if (selectedVoice is null || (!force && speaker.Player.Playing && speaker.Current is { } currentVoice && !EncounterVoicePlayback.CanInterrupt(selectedVoice, currentVoice)))
            return false;

        PlayDirectEncounterVoice(speaker, selectedVoice);

        return true;
    }

    private EncounterVoiceEntry? SelectEncounterVoice(EncounterSpeaker speaker, int voiceKind, EncounterVoiceCondition eventFlags)
    {
        if (_encounterVoices is null)
            return null;

        EncounterVoiceTable.Context context = EncounterVoiceContext(speaker, voiceKind, eventFlags);

        return _encounterVoices.Select(voiceKind, context, speaker.Played, speaker.Current, () => Random.Shared.Next());
    }

    private void PlayDirectEncounterVoice(EncounterSpeaker speaker, EncounterVoiceEntry entry)
    {
        // 49B260 clears the queue only for direct dispatch.
        DiscardQueuedEncounterVoices(speaker);
        PlayEncounterEntry(speaker, entry);
    }

    private void PlayEncounterEntry(EncounterSpeaker speaker, EncounterVoiceEntry voiceEntry, PreparedDialogueVoice? prepared = null)
    {
        bool replay = prepared is null && speaker.Mouth is not null && speaker.Current is { } previous && previous.Stem == voiceEntry.Stem && previous.Loop == voiceEntry.Loop;

        if (!replay && prepared is null && speaker.Actions.Remove(voiceEntry.Stem, out QueuedDialogueVoice? pending))
            prepared = pending.TakeForPlayback();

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
            // Class voices are decoded per playback. Only the menu fallback shares its cached stream.
            bool shared = prepared is null && !Assets.Instance.CanPrepareVoices;
            stream = LoopEncounterStream(stream, "Unsupported encounter voice stream.", shared);
        }

        if (replay)
            speaker.Mouth!.Reset();
        else
            speaker.Mouth = prepared?.Mouth ?? new VoiceMouth(stream);

        speaker.VoiceName = voiceMemberName;
        SelectEncounterVoiceFace(speaker, voiceEntry);
        AudioStreamPlayer player = speaker.Player;

        if (replay)
            player.Stop();
        else
            player.Stream = stream;

        player.PitchScale = CharacterVoice.PitchScale(speaker.Member);
        ApplyEncounterVoiceVolume(speaker);
        speaker.Stopped = false;
        player.Play();

        if (voiceEntry.Kind is (int)EncounterVoiceKind.Insertion or (int)EncounterVoiceKind.Action)
            PrepareActionVoices(speaker);

        if (GameSettings.Instance.SubtitlesEnabled)
            _subtitles.Begin(player, SubtitleCaption.Find(voiceMemberName), $"{speaker.Member.Family} {speaker.Member.Given}".Trim(), voiceEntry.Loop);
    }

    private void PrepareActionVoices(EncounterSpeaker speaker)
    {
        if (_encounterVoices is null || !Assets.Instance.CanPrepareVoices)
            return;

        // Prepare alternatives during playback. Selection and its random draw still happen at dispatch.
        EncounterPreferenceVoices.LeaderCandidates leaders = default;

        if (_preferenceVoices is not null && speaker.Current is { Loop: false } && EncounterVoicePlayback.CanRefreshAction(_style, _clock.Speed) && EncounterPreferenceVoices.CanRefresh(Session, speaker.Initiator, _clock.Speed, speaker.Current))
        {
            var playback = new EncounterVoicePlayback.PlaybackState(_style, Session.PlaybackRoles.InitiatorPrimary, _clock.Speed, _playerSeat);
            leaders = _preferenceVoices.LeaderStems(Session, playback, speaker.Initiator, speaker.PreparationFilter);
        }

        List<string> candidates = leaders.Stems ?? [];
        int leaderCount = candidates.Count;
        int fallbackSlots = EncounterVoicePlayback.MaxPreparedActions - leaderCount;

        // Playback draws a leader before testing its links, so an unpaired row can still fall back to an action.
        if (fallbackSlots > 0 && (!leaders.AllPaired || speaker.Actions.Count != 0))
        {
            EncounterVoiceTable.Context context = EncounterVoiceContext(speaker, (int)EncounterVoiceKind.Action, EncounterVoiceCondition.None);
            _encounterVoices.AddCandidateStems((int)EncounterVoiceKind.Action, context, speaker.Played, candidates);
        }

        foreach ((string stem, QueuedDialogueVoice pending) in speaker.Actions)
        {
            int index = candidates.IndexOf(stem);

            if (index >= 0 && index < leaderCount)
                continue;

            if (index >= leaderCount && fallbackSlots > 0)
            {
                fallbackSlots--;

                continue;
            }

            speaker.Actions.Remove(stem);
            pending.Discard();
        }

        // Keep eligible action clips between paired lines, but only load new ones if playback can fall back.
        QueueCandidates(speaker, candidates, leaders.AllPaired ? leaderCount : candidates.Count, leaderCount);
    }

    private static void QueueCandidates(EncounterSpeaker speaker, List<string> candidates, int loadCount, int leaderCount)
    {
        for (var index = 0; index < loadCount && speaker.Actions.Count < EncounterVoicePlayback.MaxPreparedActions; index++)
        {
            string stem = candidates[index];

            if (speaker.Actions.ContainsKey(stem) || (index >= leaderCount && !speaker.CanPrepare(stem)))
                continue;

            if (CharacterVoice.ResolveLine(Assets.Instance, speaker.Member.Personality, "_" + stem) is not { } resource)
                continue;

            speaker.Actions.Add(stem, new QueuedDialogueVoice(resource, true));
        }
    }

    private static AudioStream LoopEncounterStream(AudioStream source, string unsupportedMessage, bool shared = true)
    {
        AudioStream stream = shared ? (AudioStream)source.Duplicate() : source;

        if (!AudioStreamLoop.TryConfigure(stream, 0))
            throw new NotSupportedException(unsupportedMessage);

        return stream;
    }

    private bool PlayEncounterPreference(EncounterSpeaker speaker)
    {
        if (_preferenceVoices is null || _encounterVoices is null || !EncounterPreferenceVoices.CanRefresh(Session, speaker.Initiator, _clock.Speed, speaker.Current))
            return false;

        var playback = new EncounterVoicePlayback.PlaybackState(_style, Session.PlaybackRoles.InitiatorPrimary, _clock.Speed, _playerSeat);

        if (_preferenceVoices.SelectForPlayback(Session, playback, speaker.Initiator, speaker.Player.Playing ? speaker.Current : null) is not { } pair)
            return false;

        PlayDirectEncounterVoice(speaker, pair.First);
        EncounterVoiceEntry? interlude = SelectEncounterVoice(speaker, (int)EncounterVoiceKind.Interlude, EncounterVoiceCondition.None);

        if (interlude is not null)
            QueueEncounterVoice(speaker, interlude);

        QueueEncounterVoice(speaker, pair.Second);

        return true;
    }

    private static void QueueEncounterVoice(EncounterSpeaker speaker, EncounterVoiceEntry entry)
    {
        PersonalityResource? resource = CharacterVoice.ResolveLine(Assets.Instance, speaker.Member.Personality, "_" + entry.Stem);
        QueuedDialogueVoice? preparation = resource is null ? null : new QueuedDialogueVoice(resource, !entry.Loop);
        speaker.Queued.Enqueue(new QueuedEncounterVoice(entry, preparation));
    }

    private EncounterVoiceTable.Context EncounterVoiceContext(EncounterSpeaker speaker, int voiceKind, EncounterVoiceCondition eventFlags)
    {
        var playback = new EncounterVoicePlayback.PlaybackState(_style, Session.PlaybackRoles.InitiatorPrimary, _clock.Speed, _playerSeat)
        {
            EventFlags = eventFlags,
            BeingWatched = _encounterVoices!.UsesWatchedCondition(voiceKind) && IsEncounterWatched?.Invoke() == true,
            OutsideFinishEffectActive = OutsideFinishEffectActive
        };

        return EncounterVoicePlayback.ContextForPlayback(Session, playback, speaker.Initiator, GameSession.Instance.Social);
    }

    private static void ApplyEncounterVoiceVolume(EncounterSpeaker speaker)
    {
        GameSettings settings = GameSettings.Instance;
        speaker.Player.VolumeDb = settings.ChannelVolumeDb("voice", settings.PersonalityVoiceGain(speaker.Member.Personality));
    }

    private sealed record OpeningAudio(EncounterVoiceTable? Voices, EncounterPreferenceVoices? Preferences);

    private sealed class EncounterSpeaker(RosterMember member, bool initiator, AudioStreamPlayer player)
    {
        internal readonly Dictionary<string, QueuedDialogueVoice> Actions = new(EncounterVoicePlayback.MaxPreparedActions);
        internal readonly bool Initiator = initiator;
        internal readonly RosterMember Member = member;
        internal readonly HashSet<int> Played = [];
        internal readonly AudioStreamPlayer Player = player;
        internal readonly Queue<QueuedEncounterVoice> Queued = [];
        internal EncounterVoiceEntry? Current;

        internal VoiceMouth? Mouth;
        internal bool ReplayPreClimaxVariant;
        internal bool Stopped;
        internal string VoiceName = "";
        private Dictionary<string, long>? _missingClips;
        private int _missingGeneration;

        internal Predicate<string> PreparationFilter => field ??= CanPrepare;

        internal bool CanPrepare(string stem) => stem != Current?.Stem && !IsMissing(stem);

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

    private readonly record struct QueuedEncounterVoice(EncounterVoiceEntry Entry, QueuedDialogueVoice? Preparation);
}