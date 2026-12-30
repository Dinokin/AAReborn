using AAReborn.Formats.AA2U;

namespace AAReborn.Gameplay.Modules;

internal readonly record struct AauRelationshipPoints(int Love, int Like, int Dislike, int Hate)
{
    internal AauStoredValue ToStoredValue() => new([
        new AauValue(Love),
        new AauValue(Like),
        new AauValue(Dislike),
        new AauValue(Hate)
    ]);

    internal static AauRelationshipPoints? FromStoredValue(AauStoredValue stored)
    {
        if (stored.List is [{ Type: AauValueKind.Integer } love, { Type: AauValueKind.Integer } like, { Type: AauValueKind.Integer } dislike, { Type: AauValueKind.Integer } hate])
            return new AauRelationshipPoints(love.Integer, like.Integer, dislike.Integer, hate.Integer);

        return null;
    }
}