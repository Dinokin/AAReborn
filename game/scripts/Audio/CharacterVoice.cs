// AA2Play 0x4EF800: changing the buffer frequency changes pitch and duration together.
internal static class CharacterVoice
{
    internal const int CardPitchOffset = 0x6a1;

    internal static float PitchScale(int selector)
    {
        int pitchBits = selector switch
        {
            0 => 0x3f7139eb,
            1 => 0x3f78811b,
            3 => 0x3f83dc9c,
            4 => 0x3f87d70a,
            _ => 0x3f800000,
        };

        return BitConverter.Int32BitsToSingle(pitchBits);
    }

    // The serialized v103 payload starts after the preview PNG. Runtime field +6CA
    // is serialized at +6A1 by 0x537E80. +6A2 starts the trait bytes.
    internal static float PitchScale(ReadOnlySpan<byte> cardData)
    {
        return cardData.Length > CardPitchOffset ? PitchScale(cardData[CardPitchOffset]) : 1;
    }
}
