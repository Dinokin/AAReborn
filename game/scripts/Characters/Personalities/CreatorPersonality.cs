using AAReborn.Content.Original;
using System.Globalization;
using System.Text;
using AAReborn.AssetLoading;

namespace AAReborn.Characters.Personalities;

internal enum CreatorItem
{
    Lover = 0,
    Friend = 1,
    Sexual = 2,
}

internal enum CreatorPreference
{
    Kissing = 0,
    BreastGroping = 1,
    VaginalPlay = 2,
    PenilePlay = 3,
    Cunnilingus = 4,
    Fellatio = 5,
    DoggyStyle = 6,
    Femdom = 7,
    AnalPlay = 8,
    NoCondom = 9,
    Swallowing = 10,
    Creampies = 11,
    Bukkake = 12,
}

internal static class CreatorPersonality
{
    internal const int MaximumItemCharacters = 259;
    internal static readonly (CreatorPreference Preference, string Label)[] Preferences =
    [
        (CreatorPreference.Kissing, "Kissing"),
        (CreatorPreference.BreastGroping, "Breast Groping"),
        (CreatorPreference.VaginalPlay, "Vaginal Play"),
        (CreatorPreference.PenilePlay, "Penile Play"),
        (CreatorPreference.Cunnilingus, "Cunnilingus"),
        (CreatorPreference.Fellatio, "Fellatio"),
        (CreatorPreference.DoggyStyle, "Doggy Style"),
        (CreatorPreference.Femdom, "Femdom"),
        (CreatorPreference.AnalPlay, "Anal Play"),
        (CreatorPreference.NoCondom, "No Condom"),
        (CreatorPreference.Swallowing, "Swallowing"),
        (CreatorPreference.Creampies, "Creampies"),
        (CreatorPreference.Bukkake, "Bukkake"),
    ];

    internal static readonly (CreatorItem Item, string Label)[] Items =
    [
        (CreatorItem.Lover, "Lover's Item"),
        (CreatorItem.Friend, "Friend's Item"),
        (CreatorItem.Sexual, "Sexual Item"),
    ];

    internal static string PreferenceKey(CreatorPreference preference)
    {
        return $"preference{(int)preference}";
    }

    internal static string RandomItem(CreatorItem item)
    {
        if (!Enum.IsDefined(item))
        {
            throw new ArgumentOutOfRangeException(nameof(item));
        }

        var choices = OriginalCreatorItems.Read(item);
        int selected = Random.Shared.Next(choices.Count);

        return choices[selected];
    }
}
