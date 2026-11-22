using Godot;
using FileAccess = Godot.FileAccess;

internal sealed record CharacterCard(RosterMember Member, string Path, ulong Modified)
{
    internal bool PreserveModuleDecalLayers
    {
        get; init;
    }
    internal bool PreserveModuleSkirtBranches
    {
        get; init;
    }
}

internal static class CharacterCards
{
    private const int MaximumCoverDimension = 1024;

    private static string SaveDirectory
    {
        get
        {
            return Path.Combine(Assets.DataDirectory, "save");
        }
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

    internal static CharacterCard PreviewMember(RosterMember member)
    {
        string filename = member.CardFilename;
        if (filename.Length == 0 || filename.IndexOfAny(['/', '\\', ':', '\0']) >= 0)
        {
            return new(member, "", 0);
        }

        string directory = member.Gender == 0 ? "Male" : "Female";
        using var save = DirAccess.Open(SaveDirectory);
        if (save is null || save.IsLink(directory))
        {
            return new(member, "", 0);
        }

        var path = Path.Combine(SaveDirectory, directory);
        using var folder = DirAccess.Open(path);
        if (folder is null || folder.IsLink(filename))
        {
            return new(member, "", 0);
        }

        string cardPath = Path.Combine(path, filename);

        return new(member, cardPath, 0);
    }

    internal static CardModelOverrides? ModelOverrides(CharacterCard selected)
    {
        CharacterAppearanceSettings? appearance = selected.Member.Appearance;
        byte[]? overrideCardBytes = selected.Member.ImportedCardData ?? selected.Member.NativeCard;
        CardModelOverrides? overrides = null;
        if (overrideCardBytes is { Length: > 0 })
        {
            int previewByteCount = RosterCard.PreviewLength(overrideCardBytes);
            overrides = CardModelOverrides.ReadStyle(overrideCardBytes, previewByteCount, selected.Member.AauStyleIndex);
        }
        if (appearance is not null)
        {
            overrides ??= new CardModelOverrides();
            overrides.WithAppearance(appearance);
        }
        if (selected.Member.EditedAauSliders is { } sliders)
        {
            overrides ??= new CardModelOverrides();
            overrides.ApplySliderValues(sliders);
        }
        if (selected.Member.EditedAauEyes is { } eyeEdits)
        {
            overrides ??= new CardModelOverrides();
            overrides.ApplyEyeEdits(eyeEdits);
        }
        if (selected.Member.EmbeddedAssets.Length > 0)
        {
            overrides ??= new CardModelOverrides();
            overrides.WithEmbeddedAssets(selected.Member.EmbeddedAssets);
        }

        return overrides;
    }

    internal static Texture2D? CoverTexture(RosterMember member)
    {
        return member.NativeCard is { } bytes ? PngTexture(bytes, MaximumCoverDimension) : null;
    }

    internal static Texture2D? PortraitTexture(string encoded)
    {
        if (encoded.Length == 0)
        {
            return null;
        }

        byte[] portraitBytes = Marshalls.Base64ToRaw(encoded);

        return PngTexture(portraitBytes, RosterCard.MaximumPortraitDimension);
    }

    private static Texture2D? PngTexture(byte[] bytes, int maxDimension)
    {
        if (!RosterCard.IsBoundedPng(bytes, maxDimension))
        {
            return null;
        }

        using var image = new Image();

        return image.LoadPngFromBuffer(bytes) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
    }
}
