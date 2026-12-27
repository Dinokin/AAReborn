using System.Text.RegularExpressions;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal static partial class CreatorCatalog
{
    internal const string BodyTextureArchive = "jg2e03_00_00";
    private static HashSet<string>? _packedBodyTextures;
    private static readonly Dictionary<string, SortedList<byte, SortedList<byte, string>>> NippleTextures = new(StringComparer.OrdinalIgnoreCase);

    internal static bool IsBodyTexture(string field) => field is "tanType" or "nippleType" or "nippleColor" or "pubicShape" or "mosaic";

    internal static List<Choice> BodyChoices(string field, CreatorDocument document, OriginalSkinTextures skin)
    {
        CheckOwner();
        var choices = new List<Choice>();
        bool male = document.Gender == 0;
        RosterCard.CreatorCardField definition = CreatorDocument.FieldsByKey[field];
        int last = field == "tanType" ? Math.Min(byte.MaxValue, skin.TanSlots - 1) : definition.Maximum;
        HashSet<string> names = field == "tanType" ? TextureNames : _packedBodyTextures ??= Assets.Instance.PackedMemberNames(BodyTextureArchive).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (field is "nippleType" or "nippleColor")
        {
            string? pattern = skin.TexturePattern("tikubi_00");

            if (pattern is null)
                return choices;

            SortedList<byte, SortedList<byte, string>> types = NippleTexturesFor(pattern, names);

            if (field == "nippleType")
            {
                var selectedColor = (byte)document.Get("nippleColor");

                foreach ((byte type, SortedList<byte, string> colors) in types)
                {
                    byte color = selectedColor;

                    if (!colors.TryGetValue(color, out string? texture))
                    {
                        color = colors.Keys[0];
                        texture = colors.Values[0];
                    }

                    choices.Add(new Choice(type, $"{definition.Label} {type:00}")
                    {
                        FileName = texture,
                        NippleColor = color
                    });
                }
            }
            else if (types.TryGetValue(male ? (byte)0 : (byte)document.Get("nippleType"), out SortedList<byte, string>? colors))
            {
                foreach ((byte color, string texture) in colors)
                {
                    choices.Add(new Choice(color, $"{definition.Label} {color:00}")
                    {
                        FileName = texture
                    });
                }
            }

            return choices;
        }

        int? noPatternSlot = null;

        for (var slot = 0; slot <= last; slot++)
        {
            string? name = field switch
            {
                "tanType" => skin.Tan("body_00", slot) ?? skin.Tan("kao", slot) ?? skin.Tan("ude_00", slot),
                "pubicShape" => $"{(male ? "S00" : "A00")}_02_00_00_{slot:D2}.tga",
                "mosaic" => $"AS00_03_00_{slot:D2}_00.tga",
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };

            if (name is not null && !names.Contains(name))
            {
                name = field == "mosaic" ? Path.ChangeExtension(name, ".bmp") : null;

                if (name is not null && !names.Contains(name))
                    name = null;
            }

            if (name is null && field == "tanType")
            {
                if (!noPatternSlot.HasValue || slot == document.Get(field))
                    noPatternSlot = slot;
            }
            else if (name is not null)
            {
                choices.Add(new Choice(slot, $"{definition.Label} {slot:00}")
                {
                    FileName = name
                });
            }
        }

        if (noPatternSlot is { } emptySlot)
            choices.Add(new Choice(emptySlot, "No pattern")
            {
                IsEmpty = true
            });

        return choices;
    }

    private static SortedList<byte, SortedList<byte, string>> NippleTexturesFor(string pattern, HashSet<string> members)
    {
        if (NippleTextures.TryGetValue(pattern, out SortedList<byte, SortedList<byte, string>>? types))
            return types;

        types = [];
        NippleTextures.Add(pattern, types);
        string[] parts = pattern.Split("%02d", 3);
        const string slot = "([0-9]{2}|[1-9][0-9]{2})";
        var matcher = new Regex("\\A" + string.Join(slot, parts.Select(Regex.Escape)) + "\\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        foreach (string member in members)
        {
            Match match = matcher.Match(member);

            if (!match.Success)
                continue;

            byte type = 0;
            byte color = 0;

            if (parts.Length > 1 && !byte.TryParse(match.Groups[1].ValueSpan, out type))
                continue;

            if (parts.Length > 2 && !byte.TryParse(match.Groups[2].ValueSpan, out color))
                continue;

            if (!types.TryGetValue(type, out SortedList<byte, string>? colors))
                types.Add(type, colors = []);

            colors.Add(color, member);
        }

        return types;
    }
}