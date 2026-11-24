using System.Buffers.Binary;

namespace AAReborn.Formats.Original.Cards;

internal static class OriginalCardFields
{
    internal const int PersonalityField = RosterCard.NativePersonalityOffset;
    internal const int MaleHeight = 0x429;
    internal const int Height = 0x42a;
    internal const int Figure = 0x42b;
    internal const int HeadSize = 0x42c;
    internal const int HeadLength = 0x42d;
    internal const int Waist = 0x42e;
    internal const int ChestSize = 0x42f;
    internal const int AreolaSize = 0x430;
    internal const int ChestShape = 0x431;
    internal const int ChestRoundness = 0x432;
    internal const int ChestDirection = 0x433;
    internal const int ChestHeight = 0x434;
    internal const int ChestSpacing = 0x435;
    internal const int ChestDepth = 0x436;
    internal const int ChestSoftness = 0x437;
    internal const int SkinColor = 0x438;
    internal const int PubicShape = 0x43c;
    internal const int PubicOpacity = 0x43d;
    internal const int PubicColor = 0x43e;
    internal const int NippleType = 0x442;
    internal const int NippleColor = 0x443;
    internal const int NippleOpacity = 0x444;
    internal const int TanType = 0x445;
    internal const int TanOpacity = 0x446;
    internal const int Mosaic = 0x447;
    internal const int Face = 0x448;
    internal const int EyeWidth = 0x449;
    internal const int EyeHeight = 0x44a;
    internal const int EyePosition = 0x44b;
    internal const int EyeSpacing = 0x44c;
    internal const int EyeAngle = 0x44d;
    internal const int IrisShape = 0x44e;
    internal const int IrisWidth = 0x44f;
    internal const int IrisHeight = 0x450;
    internal const int IrisPosition = 0x451;
    internal const int EyeTexture = 0x452;
    internal const int EyeHighlight = 0x453;
    internal const int Eyebrow = 0x65e;
    internal const int EyebrowAngle = 0x65f;
    internal const int EyebrowColor = 0x660;
    internal const int LeftEyeColor = 0x664;
    internal const int RightEyeColor = 0x668;
    internal const int Eyelid = 0x66c;
    internal const int UpperLash = 0x66d;
    internal const int LowerLash = 0x66e;
    internal const int Mole0 = 0x670;
    internal const int Mole1 = 0x671;
    internal const int Mole2 = 0x672;
    internal const int Mole3 = 0x673;
    internal const int LipColor = 0x674;
    internal const int LipOpacity = 0x675;
    internal const int Glasses = 0x66f;
    internal const int GlassesColor = 0x676;
    internal const int Hair0 = 0x67a;
    internal const int Hair1 = 0x67b;
    internal const int Hair2 = 0x67c;
    internal const int Hair3 = 0x67d;
    internal const int HairAdjust0 = 0x67e;
    internal const int HairAdjust1 = 0x67f;
    internal const int HairAdjust2 = 0x680;
    internal const int HairAdjust3 = 0x681;
    internal const int HairFlip0 = 0x682;
    internal const int HairFlip1 = 0x683;
    internal const int HairFlip2 = 0x684;
    internal const int HairFlip3 = 0x685;
    internal const int HairColor = 0x686;
    internal const int Sociability = 0x69b;
    internal const int Virtue = 0x69d;
    internal const int Orientation = 0x69e;
    internal const int FightingStyle = 0x69c;
    internal const int VoicePitch = 0x6a1;
    internal const int Intelligence = 0x68a;
    internal const int IntelligenceRank = 0x68b;
    internal const int IntelligenceValue = 0x68c;
    internal const int Strength = 0x690;
    internal const int StrengthRank = 0x691;
    internal const int StrengthValue = 0x692;
    internal const int RainbowCard = 0x6c8;
    internal const int Traits = 0x6a2;
    internal const int Preferences = 0x6c9;

    internal const int DefaultMosaicSlot = 0;
    internal const int LastStockMosaicSlot = 4;

    internal enum BodyField
    {
        Height = OriginalCardFields.Height,
        Figure = OriginalCardFields.Figure,
        ChestSize = OriginalCardFields.ChestSize
    }

    internal static uint ReadColor(ReadOnlySpan<byte> card, int offset)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(card[offset..]);
    }

    internal readonly record struct Changes(byte[] Previous, byte[] Current)
    {
        internal bool Face => Changed(EyeWidth, 5) || Changed(IrisWidth, 3) || Changed(Eyebrow, 2);
        internal bool FaceLayers => Changed(IrisShape) || Changed(Eyelid, 3) || Changed(Mole0, 4);
        internal bool Glasses => Changed(OriginalCardFields.Glasses);
        internal bool Head => Changed(HeadSize, 2);
        internal bool ChestSize => Changed(OriginalCardFields.ChestSize);
        internal bool ChestFit => ChestSize || Changed(ChestShape, ChestSoftness - ChestShape + 1);
        internal bool Waist => Changed(OriginalCardFields.Waist);
        internal bool Hair => Changed(HairAdjust0, 4);
        internal bool HairParts => Changed(Hair0, 4) || Changed(HairFlip0, 4);
        internal bool BodyDetailSize => Changed(AreolaSize);

        internal bool HairPart(int index)
        {
            return Changed(Hair0 + index) || Changed(HairFlip0 + index);
        }

        private bool Changed(int start, int length = 1)
        {
            return !Current.AsSpan(start, length).SequenceEqual(Previous.AsSpan(start, length));
        }
    }
}
