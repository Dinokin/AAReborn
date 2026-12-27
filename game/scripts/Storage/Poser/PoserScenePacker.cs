using AAReborn.Formats.Reborn.Poser;
using AAReborn.Poser;
using AAReborn.Storage.Cards;

namespace AAReborn.Storage.Poser;

internal sealed class PoserScenePacker(BinaryWriter writer)
{
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<AssetKey, string> _sources = [];
    private int _nextGroup;
    internal IReadOnlySet<string> Paths => _paths;

    internal PoserScene Pack(PoserScene scene)
    {
        if (scene.Album.Count == 0)
            return PackStage(scene);

        var pages = new PoserPage[scene.Album.Count];

        for (var index = 0; index < pages.Length; index++)
        {
            PoserPage page = scene.Album[index];

            pages[index] = page with
            {
                Still = PackStage(page.Still)
            };
        }

        return PackStage(scene) with
        {
            Album = pages
        };
    }

    private PoserScene PackStage(PoserScene scene)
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
                var clips = tracks.Clips.ToBuilder();

                for (var index = 0; index < clips.Count; index++)
                {
                    SequenceClip clip = clips[index];

                    clips[index] = clip with
                    {
                        Source = Add(clip.Source),
                        Lips = Add(clip.Lips),
                        Expression = Add(clip.Expression),
                        Gaze = Add(clip.Gaze)
                    };
                }

                performers[actor] = tracks with
                {
                    Clips = clips.ToImmutable(),
                    Lips = Add(tracks.Lips),
                    Expression = Add(tracks.Expression),
                    Gaze = Add(tracks.Gaze)
                };
            }

            performance = performance with
            {
                Performers = performers.ToImmutable(),
                CameraMotion = Add(performance.CameraMotion),
                Audio = Add(performance.Audio)
            };
        }

        return scene with
        {
            Items = items,
            Environment = environment,
            Performance = performance
        };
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
                    PoserSceneFormat.WriteEmbeddedAsset(writer, _paths, path, input);
                }

                break;
            case AssetKind.Card:
                PoserSceneFormat.WriteEmbeddedAsset(writer, _paths, path, CreatorCardFile.ReadPortableCard(source));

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
        string extension = PoserObjectSource.CollectDependencies(model, bytes, host, Collect);
        // Give parent-relative texture references room inside this model's private directory.
        var directories = new string[depth + 1];
        directories[0] = group;

        for (var level = 1; level <= depth; level++)
            directories[level] = directories[level - 1] + "d/";

        string filename = model.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? model.Name : model.Name + extension;
        string path = directories[depth] + filename;
        PoserSceneFormat.WriteEmbeddedAsset(writer, _paths, path, bytes);

        foreach ((SiblingPath sibling, SiblingSource source) in siblings)
        {
            using Stream input = source.Owner.OpenSibling(source.Relative);

            if (input.Length > Array.MaxLength)
                throw new IOException("The file is too large to read into memory.");

            PoserSceneFormat.WriteEmbeddedAsset(writer, _paths, directories[depth - sibling.ParentLevels] + sibling.Name, input);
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