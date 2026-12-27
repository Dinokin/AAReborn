using System.Collections.Immutable;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Rendering.Characters.Mmd;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Rendering.Poser.Motion;

internal sealed class PoserMotionSources
{
    private readonly Dictionary<TrackSlot, string> _errors = [];
    private readonly Dictionary<ModelTake, PoserGltfMotion> _models = [];
    private readonly Dictionary<string, PoserTrackAsset> _motions = [];
    private readonly HashSet<ModelTake> _usedModels = [];
    private readonly HashSet<string> _usedMotions = [];
    private PoserTrackAsset? _audio;
    private EncounterExpressions? _femaleExpressions;
    private EncounterExpressions? _maleExpressions;
    private IReadOnlyList<EncounterStyle>? _positions;
    private string? _replacedSource;
    internal AudioStream? Sound => _audio?.Sound;
    internal double SoundLength => _audio?.SoundLength ?? 0;
    internal VmdMotion.CameraTrack? Camera { get; private set; }
    internal IReadOnlyList<EncounterStyle> Positions => _positions ??= OriginalEncounterCatalog.LoadStyles(Assets.Instance.ReadMember);

    internal EncounterEyeOpenness EncounterEyes => field ??= new EncounterEyeOpenness();

    internal EncounterExpressions Expressions(int gender)
    {
        if (gender == 1)
            return _femaleExpressions ??= new EncounterExpressions(gender, []);

        return _maleExpressions ??= new EncounterExpressions(gender, []);
    }

    internal PoserGltfMotion? Model(SequenceClip clip) => _models.GetValueOrDefault(new ModelTake(clip.Source, clip.Take));

    internal PoserTrackAsset? Motion(string path) => path.Length == 0 ? null : _motions.GetValueOrDefault(path);

    internal PoserTrackAsset LoadTrack(PerformanceTrack track, string path, bool reload = false)
    {
        if (track == PerformanceTrack.Audio)
            return PoserTrackAsset.LoadSound(path);

        PoserTrackAsset asset = !reload && _motions.TryGetValue(path, out PoserTrackAsset? cached) ? cached : PoserTrackAsset.LoadMotion(path);

        if (track == PerformanceTrack.Camera && asset.Motion!.Camera is null)
            throw new InvalidDataException("The VMD contains no camera keys.");

        return asset;
    }

    internal void Remember(PoserTrackAsset asset)
    {
        if (_motions.TryGetValue(asset.Source, out PoserTrackAsset? previous) && previous != asset)
            _replacedSource = asset.Source;

        _motions[asset.Source] = asset;
    }

    internal bool Replaced(PoserPerformerTracks tracks)
    {
        if (_replacedSource == null)
            return false;

        foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
        {
            if (tracks.Source(layer) == _replacedSource)
                return true;
        }

        foreach (SequenceClip clip in tracks.Clips)
        {
            if (clip.Source == _replacedSource)
                return true;

            foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
            {
                if (clip.Override(layer) == _replacedSource)
                    return true;
            }
        }

        return false;
    }

    internal string? Error(Guid actor, PerformanceTrack track) => _errors.GetValueOrDefault(new TrackSlot(actor, track));

    internal void SyncScene(PoserPerformance? next, PoserTrackAsset? picked)
    {
        _errors.Clear();

        if (picked?.Motion != null)
            Remember(picked);

        if (picked?.Sound != null)
            _audio = picked;
        else if (next?.Audio != _audio?.Source)
            _audio = SyncTrack(Guid.Empty, PerformanceTrack.Audio, next?.Audio ?? "");

        Camera = SyncTrack(Guid.Empty, PerformanceTrack.Camera, next?.CameraMotion ?? "")?.Motion?.Camera;
    }

    internal PoserTrackAsset? SyncTrack(Guid actor, PerformanceTrack track, string path)
    {
        if (path.Length == 0)
            return null;

        try
        {
            return UseTrack(track, path);
        }
        catch (Exception error) when (PoserAssetSource.IsFileError(error))
        {
            _errors[new TrackSlot(actor, track)] = error.Message;

            return null;
        }
    }

    private PoserTrackAsset UseTrack(PerformanceTrack track, string path)
    {
        PoserTrackAsset asset = LoadTrack(track, path);

        if (asset.Motion != null && _usedMotions.Add(path))
            _motions.TryAdd(path, asset);

        return asset;
    }

    internal bool Prepare(SequenceClip clip)
    {
        bool complete;

        switch (clip.Kind)
        {
            case SequenceSource.Gltf:
                var take = new ModelTake(clip.Source, clip.Take);
                complete = _models.ContainsKey(take);

                if (_usedModels.Add(take) && !complete)
                {
                    using var file = new PoserAssetSource(clip.Source);
                    _models.Add(take, PoserGltfMotion.Read(file.Read(), clip.Take));
                    complete = true;
                }

                break;
            case SequenceSource.Vmd:
                complete = UseMotion(clip.Source);

                break;
            case SequenceSource.Encounter:
                complete = true;

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(clip));
        }

        foreach (PerformanceTrack track in PoserPerformerTracks.Layers)
            complete &= UseMotion(clip.Override(track));

        return complete;
    }

    private bool UseMotion(string path)
    {
        if (path.Length == 0)
            return true;

        // A failed read marks the path used. Every performer sharing it must retry on the next edit.
        if (!_usedMotions.Add(path))
            return _motions.ContainsKey(path);

        if (!_motions.ContainsKey(path))
            _motions.Add(path, PoserTrackAsset.LoadMotion(path));

        return true;
    }

    internal void ReleaseUnused()
    {
        foreach (ModelTake take in _models.Keys)
        {
            if (!_usedModels.Contains(take))
                _models.Remove(take);
        }

        foreach (string path in _motions.Keys)
        {
            if (!_usedMotions.Contains(path))
                _motions.Remove(path);
        }

        _replacedSource = null;
        _usedModels.Clear();
        _usedMotions.Clear();
    }

    internal static PoserPerformance AddEncounter(PoserPerformance? performance, EncounterStyle position, PoserInstance? first, PoserInstance? second)
    {
        if (first == second)
            throw new InvalidDataException("Select one or two distinct characters.");

        int firstGender = (first?.Visual as PoserCharacter)?.Document.Gender ?? 0;
        int secondGender = (second?.Visual as PoserCharacter)?.Document.Gender ?? 1;
        bool initiatorPrimary = firstGender == secondGender ? position.ForcedPrimaryGender != 1 : firstGender == (position.ForcedPrimaryGender ?? 0);
        PoserInstance? primary = initiatorPrimary ? first : second;
        PoserInstance? secondary = initiatorPrimary ? second : first;
        var source = new EncounterMotion.PositionSource(position, Height(primary), Height(secondary));

        return (performance ?? new PoserPerformance()).AppendEncounter(primary?.Item.Id, secondary?.Item.Id, source.Take, source.Duration());

        static int Height(PoserInstance? entry) => entry?.Visual is PoserCharacter actor ? (int)actor.Document.Get("height") : 1;
    }

    internal EncounterMotion.PositionSource DecodeEncounter(int take) => EncounterMotion.PositionSource.Decode(Positions, take);

    internal PoserPerformance ResolveBodyMotions<T>(PoserPerformance performance, Dictionary<Guid, T> entries, Action<string> notice) where T : PoserInstance
    {
        ImmutableDictionary<Guid, PoserPerformerTracks> performers = performance.Performers;

        foreach ((Guid id, PoserPerformerTracks tracks) in performance.Performers)
        {
            if (tracks.Clips is not [{ Kind: SequenceSource.Vmd, Duration: 0 } body, ..])
                continue;

            SequenceClip resolved;

            try
            {
                resolved = ResolveBody(body, entries[id].Visual as PoserCharacter);
            }
            catch (Exception error) when (PoserAssetSource.IsFileError(error))
            {
                notice(error.Message);

                resolved = body with
                {
                    Duration = SequenceClip.MinimumLength,
                    Out = SequenceClip.MinimumLength
                };
            }

            performers = performers.SetItem(id, tracks with
            {
                Clips = tracks.Clips.SetItem(0, resolved)
            });
        }

        return performers == performance.Performers
            ? performance
            : performance with
            {
                Performers = performers
            };
    }

    private SequenceClip ResolveBody(SequenceClip clip, PoserCharacter? actor)
    {
        VmdMotion motion = UseTrack(PerformanceTrack.Body, clip.Source).Motion!;
        int last = actor == null ? motion.LastFrame : new MmdBodyMotion(actor.Rig, new MmdTrackLookup(motion)).LastFrame;
        double duration = Math.Max(SequenceClip.MinimumLength, last / (double)VmdMotion.FramesPerSecond);

        return clip with
        {
            Duration = duration,
            Out = duration
        };
    }

    internal SequenceClip LoadClip(PoserInstance entry, string path, int take, bool reload = false)
    {
        if (entry.Visual == null)
            throw new InvalidDataException("Relink the model before adding motion.");

        using var file = new PoserAssetSource(path);

        if (file.Name.EndsWith(".vmd", StringComparison.OrdinalIgnoreCase) && entry.Visual is PoserCharacter actor)
        {
            PoserTrackAsset asset = LoadTrack(PerformanceTrack.Body, path, reload);
            var lookup = new MmdTrackLookup(asset.Motion!);
            var body = new MmdBodyMotion(actor.Rig, lookup);
            MmdFaceMotion face = MotionBinding.NewFace(actor, entry.Item);
            int last = body.BoundTrackCount > 0 ? body.LastFrame : -1;

            foreach (PerformanceTrack track in PoserPerformerTracks.Layers)
                last = Math.Max(last, MotionBinding.BindChannel(face, track, lookup));

            if (last < 0)
                throw new InvalidDataException("No supported character channels in this VMD.");

            Remember(asset);

            return new SequenceClip(SequenceSource.Vmd, path, Math.Max(SequenceClip.MinimumLength, last / (double)VmdMotion.FramesPerSecond));
        }

        var source = new ModelTake(path, take);
        PoserGltfMotion model = !reload && _models.TryGetValue(source, out PoserGltfMotion? loaded) ? loaded : PoserGltfMotion.Read(file.Read(), take);
        model.Bind(entry);

        if (reload)
            _replacedSource = path;

        _models[source] = model;

        return new SequenceClip(SequenceSource.Gltf, path, Math.Max(model.Duration, SequenceClip.MinimumLength))
        {
            Take = take
        };
    }

    private readonly record struct TrackSlot(Guid Actor, PerformanceTrack Kind);
    private readonly record struct ModelTake(string Source, int Take);
}