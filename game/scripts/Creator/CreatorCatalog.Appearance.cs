using System.Globalization;
using Godot;

internal enum CreatorAppearanceKind
{
    SkinTable = 0,
    BodyStyle = 1,
    Tan = 2,
    CampusSkinTable = 3
}

internal static partial class CreatorCatalog
{
    private const string SkinTableArchive = "jg2e00_00_00";
    private const string SkinTextureArchive = "jg2e03_00_00";
    private const string CampusSkinTableArchive = "jg2p00_00_00";
    private const string CampusSkinTextureArchive = "jg2p03_00_00";
    private const int SkinFilenameRow = 1;
    private const int SkinDimensionRow = 3;
    private const int BodyTextureColumn = 1;
    private const int MinimumAppearanceThumbnailDimension = 1;
    private const int TanComponentCount = 5;

    internal static string AppearanceField(CreatorAppearanceKind kind)
    {
        return kind switch
        {
            CreatorAppearanceKind.SkinTable => "skinTable",
            CreatorAppearanceKind.BodyStyle => "bodyStyle",
            CreatorAppearanceKind.Tan => "customTan",
            CreatorAppearanceKind.CampusSkinTable => "campusSkinTable",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    internal static bool IsAppearanceField(string field)
    {
        return field is "skinTable" or "bodyStyle" or "customTan" or "campusSkinTable";
    }

    internal static List<Choice> AppearanceChoices(CreatorAppearanceKind kind, int gender, string selected)
    {
        var choices = new List<Choice>
        {
            new(0, "Default") { FileName = "" }
        };
        switch (kind)
        {
            case CreatorAppearanceKind.SkinTable:
            case CreatorAppearanceKind.CampusSkinTable:
                AddSkinTables(
                    choices,
                    kind,
                    gender,
                    selected);
                break;
            case CreatorAppearanceKind.BodyStyle:
                AddBodyStyles(choices, gender);
                break;
            case CreatorAppearanceKind.Tan:
                AddTans(choices);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        if (!choices.Any(
            choice => SameAppearanceChoice(choice.FileName!, selected)))
        {
            int id = choices.Count;
            string name = $"Imported / unavailable: {selected}";
            var missing = new Choice(id, name)
            {
                FileName = selected
            };
            choices.Add(missing);
        }

        return choices;
    }

    internal static bool SameAppearanceChoice(string first, string second)
    {
        string normalizedFirst = first.Replace('\\', '/');
        string normalizedSecond = second.Replace('\\', '/');

        return normalizedFirst.Equals(normalizedSecond, StringComparison.OrdinalIgnoreCase);
    }

    private static void AddSkinTables(
        List<Choice> choices,
        CreatorAppearanceKind kind,
        int gender,
        string selected)
    {
        bool campus = kind == CreatorAppearanceKind.CampusSkinTable;
        string prefix = campus ? $"jg2pl_00_{gender:00}_00_03" : $"jg2p_00_{gender:00}_00_02";
        string archive = campus ? CampusSkinTableArchive : SkinTableArchive;
        string[] suffixes = campus ? ["-tan", "-untan"] : ["-1k", "-2k", "-vanilla"];
        var sources = new List<AssetFile>();
        foreach (string suffix in suffixes)
        {
            string member = prefix + suffix + ".lst";
            if (Assets.Instance.ReadMember(archive, member) is { } packed)
            {
                var source = new AssetFile(member, packed);
                sources.Add(source);
            }
        }

        foreach (string file in Assets.Instance.AppearanceFileNames("override/list"))
        {
            string name = Path.GetFileName(file);
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !name.EndsWith(".lst", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string relative = "list/" + file;
            if (ReadSkinTable(relative, kind) is { } bytes)
            {
                var source = new AssetFile(relative, bytes);
                sources.Add(source);
            }
        }

        var added = new List<AssetFile>();
        foreach (var source in sources)
        {
            string name = Path.GetFileName(source.Name);
            int duplicate = added.FindIndex(
                previous => Path.GetFileName(previous.Name).Equals(name, StringComparison.OrdinalIgnoreCase) &&
                    previous.Bytes.AsSpan().SequenceEqual(source.Bytes));
            if (duplicate >= 0)
            {
                if (SameAppearanceChoice(source.Name, selected))
                {
                    int choiceIndex = duplicate + 1;
                    choices[choiceIndex] = choices[choiceIndex] with
                    {
                        FileName = source.Name
                    };
                }

                continue;
            }

            int pixels = 0;
            if (!campus)
            {
                string dimension = TableCell(source.Bytes, SkinDimensionRow, BodyTextureColumn);
                if (!int.TryParse(dimension, CultureInfo.InvariantCulture, out pixels) || pixels <= 0)
                {
                    continue;
                }
            }

            const string listPrefix = "list/";
            string displayPath = source.Name.StartsWith(listPrefix, StringComparison.OrdinalIgnoreCase) ? source.Name[listPrefix.Length..] : source.Name;
            string directory = Path.GetDirectoryName(displayPath)?.Replace('\\', '/') ?? "";
            string variant = Path.GetFileNameWithoutExtension(name)[prefix.Length..].TrimStart('-', '_');
            string label = directory.Replace('_', ' ');
            if (variant.Length > 0)
            {
                string resolution = campus ? variant : variant.ToUpperInvariant();
                label = label.Length == 0 ? resolution : resolution + " · " + label;
            }

            string title = campus ? label : $"{label} ({pixels} px)";
            int id = choices.Count;
            var choice = new Choice(id, title)
            {
                FileName = source.Name
            };
            choices.Add(choice);
            added.Add(source);
        }
    }

    private static void AddBodyStyles(List<Choice> choices, int gender)
    {
        foreach (string directory in Assets.Instance.AppearanceDirectoryNames("override/meshes/body"))
        {
            string relative = "override/meshes/body/" + directory;
            if (BodySwatchName(relative, gender) is null)
            {
                continue;
            }

            int id = choices.Count;
            string label = directory.Replace('_', ' ');
            var choice = new Choice(id, label)
            {
                FileName = directory
            };
            choices.Add(choice);
        }
    }

    private static void AddTans(List<Choice> choices)
    {
        foreach (string directory in Assets.Instance.AppearanceDirectoryNames("override/tan"))
        {
            string relative = "override/tan/" + directory;
            if (TanSwatchName(relative) is null)
            {
                continue;
            }

            int id = choices.Count;
            var choice = new Choice(id, directory)
            {
                FileName = directory
            };
            choices.Add(choice);
        }
    }

    private static string? TanSwatchName(string relative)
    {
        var files = Assets.Instance.DataFileNames(relative);
        for (int component = 0; component < TanComponentCount; component++)
        {
            string filename = component.ToString("D2", CultureInfo.InvariantCulture) + ".bmp";
            if (files.Contains(filename, StringComparer.OrdinalIgnoreCase))
            {
                return filename;
            }
        }

        return null;
    }

    private static string? BodySwatchName(string relative, int gender)
    {
        string prefix = gender == 0 ? "S00" : "A00";

        return Assets.Instance.DataFileNames(relative)
            .Where(
                name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                    name.Contains("_00_00_", StringComparison.OrdinalIgnoreCase) &&
                    IsAppearanceImage(name))
            .OrderBy(
                name => name.Length)
            .ThenBy(
                name => name,
                StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    private static bool IsAppearanceImage(string name)
    {
        return Path.GetExtension(name).ToLowerInvariant() is ".bmp" or ".png" or ".tga" or ".dds";
    }

    private static byte[]? ReadSkinTable(string name, CreatorAppearanceKind kind)
    {
        string archive = kind == CreatorAppearanceKind.CampusSkinTable ? CampusSkinTableArchive : SkinTableArchive;

        return name.Contains('/') || name.Contains('\\')
            ? Assets.Instance.ReadDataFile("override/" + name)
            : Assets.Instance.ReadMember(archive, name);
    }

    private static string TableCell(byte[] bytes, int row, int column)
    {
        string[] rows = Text.GetString(bytes).Split('\n');
        if (row >= rows.Length)
        {
            return "";
        }

        string[] cells = rows[row].TrimEnd('\r').Split('\t');

        return column < cells.Length ? cells[column] : "";
    }

    internal static AssetFile? ReadAppearanceSwatch(string field, string selection, int gender)
    {
        switch (field)
        {
            case "skinTable":
                return ReadSkinSwatch(selection, CreatorAppearanceKind.SkinTable);
            case "campusSkinTable":
                return ReadSkinSwatch(selection, CreatorAppearanceKind.CampusSkinTable);
            case "bodyStyle":
                string directory = "override/meshes/body/" + selection;
                string? body = BodySwatchName(directory, gender);

                return body is null ? null : ReadAppearanceImage(directory + "/" + body);
            case "customTan":
                string tanDirectory = $"override/tan/{selection}";
                string? tan = TanSwatchName(tanDirectory);

                return tan is null ? null : ReadAppearanceImage(tanDirectory + "/" + tan);
            default:
                throw new ArgumentOutOfRangeException(nameof(field));
        }
    }

    private static AssetFile? ReadSkinSwatch(string selection, CreatorAppearanceKind kind)
    {
        if (ReadSkinTable(selection, kind) is not { } table)
        {
            return null;
        }

        string template = TableCell(table, SkinFilenameRow, BodyTextureColumn);
        string name = template.Replace("%02d", "00", StringComparison.Ordinal);
        string archive = kind == CreatorAppearanceKind.CampusSkinTable ? CampusSkinTextureArchive : SkinTextureArchive;
        byte[]? bytes = Assets.Instance.ReadMember(archive, name);

        return bytes is null ? null : new AssetFile(name, bytes);
    }

    private static AssetFile? ReadAppearanceImage(string relative)
    {
        byte[]? bytes = Assets.Instance.ReadDataFile(relative);

        return bytes is null ? null : new AssetFile(relative, bytes);
    }

    internal static Image ReadAppearanceThumbnail(string field, string selection, int gender, Vector2I size)
    {
        var file = ReadAppearanceSwatch(field, selection, gender)
            ?? throw new FileNotFoundException($"Appearance texture {selection} is unavailable.");
        using var source = new Image();
        string extension = CharacterTextureFormat.Extension(file.Name, file.Bytes);
        var status = extension switch
        {
            ".bmp" => CharacterBitmap.Load(source, file.Bytes),
            ".png" => source.LoadPngFromBuffer(file.Bytes),
            ".tga" => source.LoadTgaFromBuffer(file.Bytes),
            ".dds" => CharacterDds.Load(source, file.Bytes),
            _ => throw new InvalidDataException("Unsupported appearance texture.")
        };
        if (status != Error.Ok || source.IsEmpty())
        {
            throw new InvalidDataException($"Could not decode appearance texture {selection} ({status}).");
        }

        // Native skin alpha drives its palette; the catalog swatch must remain visible.
        source.Convert(Image.Format.Rgb8);
        float widthScale = (float)size.X / source.GetWidth();
        float heightScale = (float)size.Y / source.GetHeight();
        float scale = Mathf.Min(widthScale, heightScale);
        int scaledWidth = Mathf.RoundToInt(source.GetWidth() * scale);
        int scaledHeight = Mathf.RoundToInt(source.GetHeight() * scale);
        int width = Mathf.Max(MinimumAppearanceThumbnailDimension, scaledWidth);
        int height = Mathf.Max(MinimumAppearanceThumbnailDimension, scaledHeight);
        source.Resize(width, height, Image.Interpolation.Lanczos);
        source.Convert(Image.Format.Rgba8);
        var image = Image.CreateEmpty(
            size.X,
            size.Y,
            false,
            Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        var scaledSize = new Vector2I(width, height);
        var sourceRect = new Rect2I(Vector2I.Zero, scaledSize);
        var destination = (size - scaledSize) / 2;
        image.BlitRect(source, sourceRect, destination);

        return image;
    }
}
