namespace AAReborn.Characters;

internal readonly record struct CardPortrait(string Encoded, byte[]? Png = null)
{
    internal string AsBase64() => Png is { } png ? Convert.ToBase64String(png) : Encoded;
}