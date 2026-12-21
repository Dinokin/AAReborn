using System.Collections.Immutable;
using AAReborn.Formats.Reborn;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Cards;

namespace AAReborn.Storage.Poser;

internal sealed class PoserSceneAssets(BinaryWriter writer)
{
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<AssetKey, string> _sources = [];
    private int _nextGroup;
    internal IReadOnlySet<string> Paths => _paths;

    internal PoserScene Pack(PoserScene scene)
    {
        var items = new PoserItem[scene.Items.Count];

        for (var index = 0; index < items.Length; index++)
        {
            PoserItem item = scene.Items[index];

            items[index] = item.Kind switch
            {
                PoserItemKind.Character => item with
                {
                    Source = Add(item.Source, AssetKind.Card)
                },
                PoserItemKind.Object => item with
                {
                    Source = Add(item.Source, AssetKind.Object, item.HostSource),
                    HostSource = Add(item.HostSource)
                },
                _ => item
            };
        }

        PoserEnvironment environment = PackSky(scene.Environment);

        PoserPerformance? performance = scene.Performance;

        if (performance is not null)
        {
            var performers = performance.Performers.ToBuilder();

            foreach ((Guid actor, PoserPerformerTracks tracks) in performance.Performers)
            {
                performers[actor] = tracks with
                {
                    Body = Add(tracks.Body),
                    Lips = Add(tracks.Lips),
                    Expression = Add(tracks.Expression),
                    Gaze = Add(tracks.Gaze)
                };
            }

            PoserSequence sequence = performance.Sequence;
            var clips = sequence.Clips.ToBuilder();

            if (items.Length == 0 && clips.Count != 0)
                PackMotions(clips);
            else
                for (var i = 0; i < clips.Count; i++)
                {
                    clips[i] = clips[i] with
                    {
                        Source = Add(clips[i].Source)
                    };
                }

            var roles = sequence.Roles.ToBuilder();

            foreach ((Guid id, SequenceRole role) in sequence.Roles)
            {
                if (role.Pending is { } pending)
                    roles[id] = role with
                    {
                        Pending = pending with
                        {
                            Body = Add(pending.Body),
                            Lips = Add(pending.Lips),
                            Expression = Add(pending.Expression),
                            Gaze = Add(pending.Gaze)
                        }
                    };
            }

            var keys = sequence.Keys.ToBuilder();

            for (var i = 0; i < keys.Count; i++)
            {
                if (keys[i].Sky is { } sky)
                    keys[i] = keys[i] with
                    {
                        Sky = PackSky(sky)
                    };
            }

            sequence = sequence with
            {
                Roles = roles.ToImmutable(),
                Clips = clips.ToImmutable(),
                Keys = keys.ToImmutable()
            };

            performance = performance with
            {
                Sequence = sequence,
                Performers = performers.ToImmutable(),
                CameraMotion = Add(performance.CameraMotion),
                Audio = Add(performance.Audio)
            };
        }

        return new PoserScene(items, environment, performance);
    }

    private PoserEnvironment PackSky(PoserEnvironment environment)
    {
        if (environment.Sky == PoserSkyKind.Panorama)
        {
            environment = environment with
            {
                PanoramaSource = Add(environment.PanoramaSource)
            };
        }
        else if (environment.CubeSources is { } faces)
        {
            foreach (PoserCubeFace face in PoserCubeSources.Faces)
                faces = faces.Assign(face, Add(faces[face]));

            environment = environment with
            {
                CubeSources = faces
            };
        }

        return environment;
    }

    private string Add(string source, AssetKind kind = AssetKind.File, string host = "")
    {
        if (source.Length == 0)
            return "";

        var key = new AssetKey(source, kind, host);

        if (_sources.TryGetValue(key, out string? path))
            return path;

        using var asset = new PoserAssetSource(source);
        var group = $"assets/{_nextGroup++}/";
        path = group + asset.Name;

        switch (kind)
        {
            case AssetKind.File:
                using (Stream input = asset.OpenRead())
                {
                    WriteStream(path, input);
                }

                break;
            case AssetKind.Card:
                WriteBytes(path, CreatorCardFile.ReadPortableCard(source));

                break;
            case AssetKind.Object:
                using (PoserAssetSource? materials = host.Length == 0 ? null : new PoserAssetSource(host))
                {
                    path = WriteModel(group, asset, materials);
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        _sources.Add(key, path);

        return path;
    }

    private string WriteModel(string group, PoserAssetSource model, PoserAssetSource? host)
    {
        byte[] bytes = model.Read();
        var siblings = new Dictionary<SiblingPath, SiblingSource>();
        var depth = 0;
        string extension = PoserObjectLoader.CollectDependencies(model, bytes, host, Collect);
        // Give parent-relative texture references room inside this model's private directory.
        var directories = new string[depth + 1];
        directories[0] = group;

        for (var level = 1; level <= depth; level++)
            directories[level] = directories[level - 1] + "d/";

        string filename = model.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? model.Name : model.Name + extension;
        string path = directories[depth] + filename;
        WriteBytes(path, bytes);

        foreach ((SiblingPath sibling, SiblingSource source) in siblings)
        {
            using Stream input = source.Owner.OpenSibling(source.Relative);

            if (input.Length > Array.MaxLength)
                throw new IOException("The file is too large to read into memory.");

            WriteStream(directories[depth - sibling.ParentLevels] + sibling.Name, input);
        }

        return path;

        void Collect(PoserAssetSource owner, string relative)
        {
            var source = new SiblingSource(owner, relative);
            relative = relative.Replace('\\', '/');
            List<string> parts = [];
            var parents = 0;

            foreach (string part in relative.Split('/'))
            {
                switch (part)
                {
                    case "." or "":
                        break;
                    case ".." when parts.Count > 0:
                        parts.RemoveAt(parts.Count - 1);

                        break;
                    case "..":
                        parents++;

                        break;
                    default:
                        parts.Add(part);

                        break;
                }
            }

            depth = Math.Max(depth, parents);
            siblings.TryAdd(new SiblingPath(parents, string.Join('/', parts)), source);
        }
    }

    private void WriteBytes(string path, byte[] bytes)
    {
        WritePath(path);
        writer.Write(bytes.LongLength);
        writer.Write(bytes);
    }

    private void WriteStream(string path, Stream input)
    {
        WritePath(path);
        Stream output = writer.BaseStream;
        long header = output.Position;
        writer.Write(0L);
        input.CopyTo(output);
        long end = output.Position;
        output.Position = header;
        writer.Write(end - header - sizeof(long));
        output.Position = end;
    }

    private void WritePath(string path)
    {
        PoserSceneStore.ValidateEmbeddedPath(path);

        if (!_paths.Add(path))
            throw new InvalidDataException($"Conflicting embedded asset names at '{path}'.");

        writer.Write(path);
    }

    private void PackMotions(ImmutableArray<SequenceClip>.Builder clips)
    {
        foreach (IGrouping<string, int> group in Enumerable.Range(0, clips.Count).GroupBy(index => clips[index].Source))
        {
            if (group.Key.Length == 0)
                continue;

            if (clips[group.First()].Kind == SequenceSource.Vmd)
            {
                string source = Add(group.Key);

                foreach (int index in group)
                {
                    clips[index] = clips[index] with
                    {
                        Source = source
                    };
                }

                continue;
            }

            using var asset = new PoserAssetSource(group.Key);
            var path = $"assets/{_nextGroup++}/{asset.Name}";
            var takes = new Dictionary<int, int>();

            foreach (int index in group)
            {
                SequenceClip clip = clips[index];

                if (!takes.TryGetValue(clip.Take, out int take))
                {
                    take = takes.Count;
                    takes.Add(clip.Take, take);
                }

                clips[index] = clip with
                {
                    Source = path,
                    Take = take
                };
            }

            using MemoryStream packed = PoserMotionFormat.Pack(asset.Read(), takes);
            WritePath(path);
            writer.Write(packed.Length);
            packed.WriteTo(writer.BaseStream);
        }
    }

    private enum AssetKind
    {
        File,
        Card,
        Object
    }

    private readonly record struct AssetKey(string Source, AssetKind Kind, string Host);
    private readonly record struct SiblingSource(PoserAssetSource Owner, string Relative);
    private readonly record struct SiblingPath(int ParentLevels, string Name);
}