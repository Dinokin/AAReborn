using AAReborn.Audio;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    private const string AudioPack = "jg2p07_00_00";
    private readonly Dictionary<string, AudioStream?> _sounds = new(StringComparer.OrdinalIgnoreCase);
    private Task<AudioStream?>? _preparingMusic;
    private string? _preparingMusicKey;

    internal bool PreparingMusic => _preparingMusic is { IsCompleted: false };

    public AudioStream? Sound(string name) => _sounds.TryGetValue(name, out AudioStream? cached) ? cached : LoadSound(name);

    private AudioStream? LoadSound(string name)
    {
        return GetAsset(_sounds, name, Load);

        AudioStream? Load(Installation installation)
        {
            byte[]? soundBytes = installation.Read(AudioPack, name) ?? installation.ReadRegisteredMember("jg2p07_", name);

            return DecodeAudio(ReportIfMissing(soundBytes, name), name);
        }
    }

    public AudioStream? Music(string name, bool custom)
    {
        CacheProbe<AudioStream> cached = Lookup(_sounds, custom ? "music/True" : "music/False", name);

        return cached.Found ? cached.Asset : LoadMusic(name, custom);
    }

    internal void PrepareMusic(string name, bool custom)
    {
        if (Lookup(_sounds, custom ? "music/True" : "music/False", name).Found)
            return;

        var key = $"music/{custom}/{name}";

        if (StringComparer.OrdinalIgnoreCase.Equals(_preparingMusicKey, key))
            return;

        DiscardMusic();
        _preparingMusicKey = key;
        _preparingMusic = PrepareInBackground(Read, CancellationToken.None);
        Closing += DiscardMusic;

        AudioStream? Read(CancellationToken stop)
        {
            Assets reader = Instance;

            return reader.ReadMusic(reader._installation!, name, custom, false);
        }
    }

    private Task<AudioStream?>? TakeMusicPreparation()
    {
        if (_preparingMusic is not { } pending)
            return null;

        Closing -= DiscardMusic;
        _preparingMusic = null;
        _preparingMusicKey = null;

        return pending;
    }

    private void DiscardMusic()
    {
        if (TakeMusicPreparation() is not { } pending)
            return;

        if (pending.IsCompletedSuccessfully)
            Release(pending);
        else
            _ = pending.ContinueWith(Release, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        static void Release(Task<AudioStream?> read)
        {
            read.Result?.Dispose();
        }
    }

    private AudioStream? LoadMusic(string name, bool custom)
    {
        var key = $"music/{custom}/{name}";

        return GetAsset(_sounds, key, Load);

        AudioStream? Load(Installation installation)
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(_preparingMusicKey, key) && TakeMusicPreparation() is { } pending)
                try
                {
                    if (pending.GetAwaiter().GetResult() is { } track)
                        return track;
                }
                catch (Exception error) when (error is OperationCanceledException || IsAssetError(error))
                {
                    // Retry through the active installation so normal missing-asset reporting applies.
                }

            return ReadMusic(installation, name, custom, true);
        }
    }

    private AudioStream? ReadMusic(Installation installation, string name, bool custom, bool reportMissing)
    {
        if (custom && installation.ReadCustomMusic(name) is { } replacement)
            return replacement;

        byte[]? bytes = installation.Read(AudioPack, name);
        AudioStream? music = DecodeAudio(bytes, name);

        if (music is not null)
            return music;

        string waveName = Path.ChangeExtension(name, ".wav");
        byte[]? waveBytes = installation.Read(AudioPack, waveName);

        if (reportMissing && bytes is null && waveBytes is null)
            ReportMissingAsset(name, AudioPack);

        return DecodeAudio(waveBytes, waveName);
    }

    internal AudioStream? LoadKaraokeTrack(int personality)
    {
        if (_installation is not { } installation || Personalities.Find(personality) is not { } entry)
            return null;

        try
        {
            return installation.ReadKaraokeTrack(entry.DisplayName);
        }
        catch (Exception error) when (IsAssetError(error))
        {
            var karaokeFailureMessage = $"Could not load the karaoke song. {error.Message}";
            Log?.Warn(karaokeFailureMessage);

            return null;
        }
    }

    private static AudioStream? DecodeAudio(byte[]? bytes, string name) => bytes is null ? null : AudioDecoder.Decode(bytes, name);

    private sealed partial class Installation
    {
        public AudioStream? ReadCustomMusic(string name)
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            var relative = $"CustomBgm/AA2{stem}.wav";

            try
            {
                byte[]? bytes = ReadDataFile(relative);

                return DecodeAudio(bytes, relative);
            }
            catch (Exception error) when (IsAssetError(error))
            {
                return null;
            }
        }

        public AudioStream? ReadKaraokeTrack(string personality)
        {
            // 5A01E0 checks WAV and Ogg files in the singer's original sound folder.
            var relative = $"sound/{personality}";
            string? directory = ResolveLoosePath(DataPath, relative);

            if (directory is null || !Files.DirectoryExists(directory))
                return null;

            string[] songs = Files.FilesIn(directory).Where(IsSong).ToArray();

            if (songs.Length == 0)
                return null;

            string song = songs[Random.Shared.Next(songs.Length)];

            byte[]? songBytes = ReadLoose(song);
            string songFileName = Path.GetFileName(song);

            return DecodeAudio(songBytes, songFileName);

            static bool IsSong(string path)
            {
                ReadOnlySpan<char> extension = Path.GetExtension(path.AsSpan());

                return extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) || extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}