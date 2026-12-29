using AAReborn.Audio;
using AAReborn.Characters.Personalities;
using Godot;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    private readonly List<Task> _closingVoiceReaders = [];
    private readonly Dictionary<string, AudioStream?> _menuVoices = new(StringComparer.OrdinalIgnoreCase);
    private ClassVoices? _classVoices;

    internal bool CanPrepareVoices => _classVoices is not null;

    internal AudioStream? VoicePreview(int personality) => Personalities.Resolve(personality, PersonalityResourceKind.Audition) is { } preview ? VoiceAsset(preview.Pack, preview.Member) : null;

    internal AudioStream? VoiceAsset(string pack, string member)
    {
        if (_classVoices is { } voices)
            return voices.LoadClip(_installation!, new PersonalityResource(pack, member), this).Stream;

        CacheProbe<AudioStream> cached = Lookup(_menuVoices, pack, member);

        return cached.Found ? cached.Asset : LoadMenuVoice(pack, member);
    }

    private AudioStream? LoadMenuVoice(string pack, string member)
    {
        return GetAsset(_menuVoices, $"{pack}/{member}", Load);

        AudioStream? Load(Installation installation) => DecodeAudio(ReportIfMissing(installation.ReadVoice(pack, member), member, pack), member);
    }

    internal Task<PreparedDialogueVoice?> PrepareDialogueVoice(PersonalityResource resource, bool animateMouth, CancellationToken cancellation) => _classVoices?.PrepareDialogueVoice(resource, animateMouth, cancellation) ?? Task.FromResult<PreparedDialogueVoice?>(null);

    internal Task<PreparedCharacterVoice> PrepareCampusVoice(PersonalityResource? primary, PersonalityResource? fallback, VoicePreparation preparation)
    {
        if (_classVoices is not { } voices)
            return Task.FromResult(default(PreparedCharacterVoice));

        if (primary is null)
            return fallback is null ? Task.FromResult(default(PreparedCharacterVoice)) : voices.Prepare(fallback, preparation);

        Task<PreparedCharacterVoice> first = voices.Prepare(primary, preparation);

        if (fallback is null)
            return first;

        if (first.IsCompletedSuccessfully)
            return first.Result.Duration.HasValue ? first : voices.Prepare(fallback, preparation);

        return ReadWithFallback(voices, first, fallback, preparation);

        static async Task<PreparedCharacterVoice> ReadWithFallback(ClassVoices voices, Task<PreparedCharacterVoice> first, PersonalityResource fallback, VoicePreparation preparation)
        {
            PreparedCharacterVoice prepared = await first.ConfigureAwait(false);

            return prepared.Duration.HasValue ? prepared : await voices.Prepare(fallback, preparation).ConfigureAwait(false);
        }
    }

    private void CloseClassVoices()
    {
        _closingVoiceReaders.RemoveAll(static reader => reader.IsCompletedSuccessfully);

        if (_classVoices is { } voices)
            _closingVoiceReaders.Add(voices.Close());

        _classVoices = null;
    }

    private sealed class ClassVoices(Installation installation)
    {
        private readonly Dictionary<string, Task<PreparedCharacterVoice>> _durations = new(StringComparer.OrdinalIgnoreCase);
        private readonly Lock _gate = new();
        private readonly Dictionary<string, Task<PreparedCharacterVoice>> _pendingPlayback = new(StringComparer.OrdinalIgnoreCase);
        private readonly Installation _reader = new(installation);
        private readonly ConcurrentExclusiveSchedulerPair _scheduler = new(TaskScheduler.Default, 1);
        private volatile bool _closed;

        internal Task<PreparedCharacterVoice> Prepare(PersonalityResource resource, VoicePreparation preparation)
        {
            var key = $"{resource.Pack}/{resource.Member}";

            lock (_gate)
            {
                if (_closed)
                    return Task.FromResult(default(PreparedCharacterVoice));

                _durations.TryGetValue(key, out Task<PreparedCharacterVoice>? duration);

                if (preparation == VoicePreparation.Duration && duration is not null)
                    return duration;

                if (_pendingPlayback.TryGetValue(key, out Task<PreparedCharacterVoice>? clip))
                {
                    if (preparation == VoicePreparation.Playback)
                        return clip;

                    Task<PreparedCharacterVoice> timing = DurationOf(clip);
                    _durations.Add(key, timing);

                    return timing;
                }

                if (duration is { IsCompletedSuccessfully: true, Result.Duration: null })
                    return duration;

                Task<PreparedCharacterVoice> pending = Schedule(resource, key, preparation);

                if (preparation == VoicePreparation.Playback)
                    _pendingPlayback.Add(key, pending);
                else
                    _durations.Add(key, pending);

                return pending;
            }

            static async Task<PreparedCharacterVoice> DurationOf(Task<PreparedCharacterVoice> playback) => new((await playback.ConfigureAwait(false)).Duration);
        }

        private Task<PreparedCharacterVoice> Schedule(PersonalityResource resource, string key, VoicePreparation preparation)
        {
            Func<PreparedCharacterVoice> read = preparation switch
            {
                VoicePreparation.Duration => ReadDuration,
                VoicePreparation.Playback => ReadPlayback,
                _ => throw new ArgumentOutOfRangeException(nameof(preparation))
            };

            return Task.Factory.StartNew(read, CancellationToken.None, TaskCreationOptions.DenyChildAttach, _scheduler.ExclusiveScheduler);

            PreparedCharacterVoice ReadPlayback()
            {
                try
                {
                    return LoadClip(_reader, resource);
                }
                finally
                {
                    lock (_gate)
                    {
                        _pendingPlayback.Remove(key);
                    }
                }
            }

            PreparedCharacterVoice ReadDuration()
            {
                if (_closed)
                    return default;

                try
                {
                    return _reader.ReadVoice(resource.Pack, resource.Member) is { } bytes ? new PreparedCharacterVoice(AudioDecoder.ReadDuration(bytes, resource.Member)) : default;
                }
                catch (Exception error) when (IsAssetError(error))
                {
                    return default;
                }
            }
        }

        internal Task<PreparedDialogueVoice?> PrepareDialogueVoice(PersonalityResource resource, bool animateMouth, CancellationToken cancellation)
        {
            lock (_gate)
            {
                if (_closed)
                    return Task.FromResult<PreparedDialogueVoice?>(null);

                return Task.Factory.StartNew(Read, cancellation, TaskCreationOptions.DenyChildAttach, _scheduler.ExclusiveScheduler);
            }

            PreparedDialogueVoice? Read()
            {
                LoadedVoice loaded = ReadClip(_reader, resource, new DialogueRead(cancellation, animateMouth), null);

                if (loaded.Playback.Stream is not { } stream)
                    return null;

                try
                {
                    VoiceMouth? mouth = animateMouth ? new VoiceMouth(stream, loaded.Pcm) : null;

                    if (!_closed && !cancellation.IsCancellationRequested)
                        return new PreparedDialogueVoice(stream, mouth);
                }
                catch
                {
                    stream.Dispose();

                    throw;
                }

                stream.Dispose();

                return null;
            }
        }

        internal PreparedCharacterVoice LoadClip(Installation reader, PersonalityResource resource, Assets? reportMissingTo = null) => ReadClip(reader, resource, default, reportMissingTo).Playback;

        private LoadedVoice ReadClip(Installation reader, PersonalityResource resource, DialogueRead dialogue, Assets? reportMissingTo)
        {
            var key = $"{resource.Pack}/{resource.Member}";

            if (_closed || dialogue.Cancellation.IsCancellationRequested)
                return default;

            AudioDecoder.DecodedAudio? decoded;

            try
            {
                byte[]? bytes = reader.ReadVoice(resource.Pack, resource.Member);

                if (bytes is null && !_closed && !dialogue.Cancellation.IsCancellationRequested)
                    reportMissingTo?.ReportMissingAsset(resource.Member, resource.Pack);

                decoded = bytes is not null && !_closed && !dialogue.Cancellation.IsCancellationRequested ? AudioDecoder.DecodeClip(bytes, resource.Member, dialogue.AnimateMouth) : null;
            }
            catch (Exception error) when (IsAssetError(error))
            {
                decoded = null;
            }

            AudioStream? stream = decoded?.Stream;
            var prepared = new PreparedCharacterVoice(stream?.GetLength(), stream);

            lock (_gate)
            {
                if (!_closed && !dialogue.Cancellation.IsCancellationRequested)
                {
                    if (!_durations.TryGetValue(key, out Task<PreparedCharacterVoice>? existing) || (prepared.Duration.HasValue && (!existing.IsCompletedSuccessfully || existing.Result.Duration != prepared.Duration)))
                        _durations[key] = Task.FromResult(new PreparedCharacterVoice(prepared.Duration));

                    return new LoadedVoice(prepared, decoded?.Pcm);
                }
            }

            stream?.Dispose();

            return default;
        }

        internal async Task Close()
        {
            lock (_gate)
            {
                _closed = true;
                _scheduler.Complete();
                _pendingPlayback.Clear();
                _durations.Clear();
            }

            await _scheduler.Completion.ConfigureAwait(false);
            _reader.Dispose();
        }

        private readonly record struct DialogueRead(CancellationToken Cancellation, bool AnimateMouth);

        private readonly record struct LoadedVoice(PreparedCharacterVoice Playback, byte[]? Pcm);
    }

    private sealed partial class Installation
    {
        internal byte[]? ReadVoice(string pack, string member)
        {
            byte[]? bytes = Read(pack, member, true);

            return bytes is null && member.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? Read(pack, Path.ChangeExtension(member, ".ogg"), true) : bytes;
        }
    }
}