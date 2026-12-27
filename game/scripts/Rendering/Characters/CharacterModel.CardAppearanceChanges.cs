using AAReborn.Formats.Original.Cards;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private readonly record struct CardAppearanceChanges(byte[] Previous, byte[] Current)
    {
        internal bool Face => Changed(OriginalCardFields.EyeWidth, 5) || Changed(OriginalCardFields.IrisWidth, 3) || Changed(OriginalCardFields.Eyebrow, 2);
        internal bool FaceLayers => Changed(OriginalCardFields.IrisShape) || Changed(OriginalCardFields.Eyelid, 3) || Changed(OriginalCardFields.Mole0, 4);
        internal bool Glasses => Changed(OriginalCardFields.Glasses);
        internal bool Head => Changed(OriginalCardFields.HeadSize, 2);
        internal bool ChestSize => Changed(OriginalCardFields.ChestSize);
        internal bool ChestFit => ChestSize || Changed(OriginalCardFields.ChestShape, OriginalCardFields.ChestSoftness - OriginalCardFields.ChestShape + 1);
        internal bool Waist => Changed(OriginalCardFields.Waist);
        internal bool Hair => Changed(OriginalCardFields.HairAdjust0, 4);
        internal bool HairParts => Changed(OriginalCardFields.Hair0, 4) || Changed(OriginalCardFields.HairFlip0, 4);
        internal bool BodyDetailSize => Changed(OriginalCardFields.AreolaSize);

        internal bool HairPart(int index) => Changed(OriginalCardFields.Hair0 + index) || Changed(OriginalCardFields.HairFlip0 + index);

        private bool Changed(int start, int length = 1) => !Current.AsSpan(start, length).SequenceEqual(Previous.AsSpan(start, length));
    }
}