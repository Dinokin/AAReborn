using AAReborn.Formats.AA2U.Cards;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Appearance;

internal sealed record WardrobeStyle(string Name, int Source, WardrobeOutfit[] Outfits);

internal sealed class WardrobeEdits
{
    private readonly WardrobeStyle[] _looks;
    private readonly RosterMember _member;
    private readonly IReadOnlyList<AauCardStyle> _sources;

    internal WardrobeEdits(RosterMember member, string defaultName)
    {
        _member = member;
        _sources = AauCardMetadata.ReadStyles(member.ImportedCardData ?? member.NativeCard!);
        _looks = new WardrobeStyle[Math.Max(1, _sources.Count)];
        _looks[0] = new WardrobeStyle(defaultName, 0, member.Wardrobe?.ToArray() ?? WardrobeFormat.Read(member));

        for (var index = 1; index < _sources.Count; index++)
        {
            AauCardStyle source = _sources[index];
            _looks[index] = new WardrobeStyle(source.Name, index, WardrobeFormat.ReadNative(source.ProjectAppearance(member.NativeCard!)));
        }
    }

    internal int Count => _looks.Length;
    internal int Selected { get; private set; }
    internal AauMemberAppearance? Style { get; private set; }
    internal WardrobeOutfit[] Outfits => _looks[Selected].Outfits;

    internal string Name(int index) => _looks[index].Name;

    internal int Select(int index)
    {
        Selected = index;

        if (index == 0)
        {
            Style = null;

            return _member.Gender;
        }

        // DEVIATION: a style without packed fields borrowed the live card and lost edits on refresh. Always project into private memory.
        byte[] card = _sources[index].ProjectAppearance(_member.NativeCard!);
        Style = new AauMemberAppearance(index, card);

        return RosterCard.CardGender(card);
    }

    internal RosterMember Preview()
    {
        if (Style is { } style)
            WardrobeFormat.WriteNative(style.NativeCard, Outfits);

        return _member with
        {
            Wardrobe = Outfits
        };
    }

    internal RosterMember Apply() => AauCardMetadata.ApplyWardrobes(_member, _looks);
}