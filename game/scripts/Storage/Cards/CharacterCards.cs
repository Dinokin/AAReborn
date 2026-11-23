using Godot;
using FileAccess = Godot.FileAccess;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Storage.Cards;

internal sealed record CharacterCard(RosterMember Member, string Path, ulong Modified);

internal static class CharacterCards
{
    private static string SaveDirectory
    {
        get
        {
            return Path.Combine(Assets.DataDirectory, "save");
        }
    }

    internal static string SaveDirectoryForGender(int gender)
    {
        return Path.Combine(SaveDirectory, gender == 0 ? "Male" : "Female");
    }

    internal static List<CharacterCard> Catalog()
    {
        var cards = new List<CharacterCard>();
        using var save = DirAccess.Open(SaveDirectory);
        if (save is null)
        {
            return cards;
        }

        foreach (var directory in new[]
        {
            "Male",
            "Female"
        })
        {
            if (save.IsLink(directory))
            {
                continue;
            }

            var path = Path.Combine(SaveDirectory, directory);
            using var folder = DirAccess.Open(path);
            if (folder is null)
            {
                continue;
            }

            foreach (var name in folder.GetFiles())
            {
                if (!name.GetExtension().Equals("png", StringComparison.OrdinalIgnoreCase) || folder.IsLink(name))
                {
                    continue;
                }

                string cardPath = path.PathJoin(name);
                if (Read(cardPath) is { } card)
                {
                    cards.Add(card);
                }
            }
        }

        return cards;
    }

    private static CharacterCard? Read(string path)
    {
        try
        {
            byte[] bytes = CreatorCardFile.ReadBytes(path);
            string filename = path.GetFile();
            var member = RosterCard.ReadNative(bytes, filename).Member;

            ulong modifiedAt = FileAccess.GetModifiedTime(path);

            return new(member, path, modifiedAt);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    internal static CharacterCard? FindTransferCard(string dataDirectory, bool female, string filename)
    {
        if (filename.Length == 0 || filename is "." or ".." || filename.IndexOfAny(['/', '\\', ':', '\0']) >= 0)
            return null;

        string directory = female ? "Female" : "Male";
        string saveDirectory = Path.Combine(dataDirectory, "save");
        using var save = DirAccess.Open(saveDirectory);
        if (save is null || save.IsLink(directory))
            return null;

        string path = Path.Combine(saveDirectory, directory);
        using var folder = DirAccess.Open(path);
        if (folder is null)
            return null;

        string? found = folder.FileExists(filename) ? filename
            : folder.GetFiles().FirstOrDefault(name => name.Equals(filename, StringComparison.OrdinalIgnoreCase));

        return found is not null && !folder.IsLink(found) ? Read(Path.Combine(path, found)) : null;
    }
}
