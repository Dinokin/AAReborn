using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Storage.Cards;

internal sealed record CharacterCardSummary(RosterCard.CatalogEntry Entry, string Path, ulong Modified, UInt128 Revision)
{
    internal string Family => Entry.Name.Family;
    internal string Given => Entry.Name.Given;
    internal int Gender => Entry.Name.Gender;
    internal int Personality => Entry.Personality;
    internal byte[] Portrait => Entry.Portrait;

    internal CharacterCard? Load() => CharacterCards.Read(Path, Revision);

    internal byte[]? ReadCover()
    {
        try
        {
            // DEVIATION: highlighting a card used to unpack its assets. Browsing must leave the installation unchanged.
            return CharacterCards.ReadBytes(Path, Revision);
        }
        catch (Exception error) when (CharacterCards.IsCardError(error))
        {
            return null;
        }
    }

    internal RosterMember? ReadPreview()
    {
        if (ReadCover() is not { } bytes)
            return null;

        try
        {
            // Keep the packed tail available to the model resolver until the transfer is confirmed.
            return RosterCard.ProjectPreview(bytes, System.IO.Path.GetFileName(Path));
        }
        catch (Exception error) when (CharacterCards.IsCardError(error))
        {
            return null;
        }
    }
}