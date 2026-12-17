using AAReborn.Content.Original;

namespace AAReborn.Characters.Creator;

internal static class CreatorNames
{
    internal static string RandomFamily(int gender)
    {
        string[] names = OriginalCreatorNames.Read(gender).Family;

        return names[Random.Shared.Next(names.Length)];
    }

    internal static string RandomGiven(int gender)
    {
        string[] names = OriginalCreatorNames.Read(gender).Given;

        return names[Random.Shared.Next(names.Length)];
    }
}