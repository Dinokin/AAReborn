using AAReborn.AssetLoading;
using AAReborn.Formats.Images;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Cards;

internal enum CardImportResult
{
    Saved,
    NeedsConfirmation
}

internal static class BepisCardImport
{
    internal static bool[] FindSavedCards(ReadOnlySpan<BepisCard> cards, CancellationToken cancellation)
    {
        string male = CharacterCards.SaveDirectoryForGender(false);
        string female = CharacterCards.SaveDirectoryForGender(true);
        IInstallationFiles files = Assets.Files;
        var found = new bool[cards.Length];

        for (var index = 0; index < cards.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            string filename = cards[index].Filename;
            found[index] = files.FileExists(Path.Combine(female, filename)) || files.FileExists(Path.Combine(male, filename));
        }

        return found;
    }

    internal static CardImportResult Save(BepisCard card, byte[] bytes, bool overwrite, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();

        if (!PngFormat.IsBoundedPng(bytes, int.MaxValue))
            throw new InvalidDataException("Invalid character card preview.");

        // Validate the native layout without projecting a second copy of the bundled assets.
        string directory = CharacterCards.SaveDirectoryForGender(RosterCard.ReadLayout(bytes).Gender != 0);
        string path = Path.Combine(directory, card.Filename);
        IInstallationFiles files = Assets.Files;

        if (files.IsLink(CharacterCards.SaveDirectory) || files.IsLink(directory) || files.IsLink(path))
            throw new IOException("Cannot save a card through a link.");

        if (!overwrite && files.FileExists(path))
            return CardImportResult.NeedsConfirmation;

        files.CreateDirectory(directory);
        string staging = Path.Combine(directory, $".aareborn-{Guid.NewGuid():N}.tmp");

        try
        {
            files.WriteNewFile(staging, bytes);
            cancellation.ThrowIfCancellationRequested();
            files.MoveFile(staging, path, overwrite);
        }
        catch
        {
            files.TryDeleteFile(staging);

            throw;
        }

        return CardImportResult.Saved;
    }
}