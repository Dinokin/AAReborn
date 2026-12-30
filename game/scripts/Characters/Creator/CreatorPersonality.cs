using AAReborn.Characters.Personalities;

namespace AAReborn.Characters.Creator;

internal static class CreatorPersonality
{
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
        (CreatorPreference.Bukkake, "Bukkake")
    ];

    internal static readonly (CreatorItem Item, string Label)[] Items =
    [
        (CreatorItem.Lover, "Lover's Item"),
        (CreatorItem.Friend, "Friend's Item"),
        (CreatorItem.Sexual, "Sexual Item")
    ];

    internal static string PreferenceKey(CreatorPreference preference) => $"preference{(int)preference}";
}