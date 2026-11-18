using System.Globalization;
using Godot;

internal static partial class CharacterModel
{
    internal sealed record CardRenderPose(int Clip, CharacterFaceExpression Face, CharacterConversationCamera Camera);
    private const int CardPersonalityOffset = 0x41d;
    private const int MaleCardHeightOffset = 0x429;
    private const int FemaleCardHeightOffset = 0x42a;
    private const int RegisteredClipColumn = 9;
    private const int StockClipColumn = 5;
    private const int RegisteredBrowColumn = 10;
    private const int StockBrowColumn = 6;
    private const int RegisteredEyesColumn = 11;
    private const int StockEyesColumn = 7;
    private const int RegisteredMouthColumn = 13;
    private const int StockMouthColumn = 9;
    private const int RegisteredEyeMaximumColumn = 12;
    private const int StockEyeMaximumColumn = 8;

    internal static CardRenderPose ReadCardPose(CharacterCard selected, bool portrait)
    {
        var cardBytes = selected.Member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        int previewLength = RosterCard.PreviewLength(cardBytes);
        var cardFields = cardBytes.AsSpan(previewLength);
        int personality = cardFields[CardPersonalityOffset];
        int height = cardFields[selected.Member.Gender == 0 ? MaleCardHeightOffset : FemaleCardHeightOffset];
        global::System.FormattableString cardCameraNameFormat = $"e{(portrait ? 1 : 0):D2}_{personality:D2}_{height:D2}.icf";
        string cameraName = FormattableString.Invariant(cardCameraNameFormat);
        var cameraBytes = Assets.Instance.ReadMember(Maker, cameraName) ??
            Assets.Instance.ReadRegisteredMember("jg2p01_", cameraName);
        if (cameraBytes is null || CharacterConversationCamera.Read(cameraBytes) is not { } camera ||
            camera.Fov <= 0 || camera.Fov >= Mathf.Pi)
        {
            string invalidCardCameraMessage = $"Missing or invalid card camera '{cameraName}'.";
            throw new InvalidDataException(invalidCardCameraMessage);
        }

        // AA2Edit 5227D0 remaps stock columns 5/6/7/8/9 to selectors
        // 4/5/6/7/8. Registry records put
        // selectors 4/5/6/7/8 in columns 9/10/11/12/13 (523710 remaps selectors).
        string[]? columns = null;
        bool registered = false;
        const string registry = "jg2p_00_00_00_00.lst";
        foreach (string pack in Assets.Instance.MemberPacks("jg2p05_", registry))
        {
            var registeredTable = Assets.Instance.ReadMember(pack, registry);
            if (Find(registeredTable, 1) is { } registeredPoseRow)
            {
                columns = registeredPoseRow;
                registered = true;
                break;
            }
        }

        if (columns is null)
        {
            var stockTable = Assets.Instance.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst");
            columns = Find(stockTable, 0);
        }
        if (columns is null)
        {
            string missingCardPoseMessage = $"Missing card pose for personality {personality}.";
            throw new InvalidDataException(missingCardPoseMessage);
        }

        int clipColumn = registered ? RegisteredClipColumn : StockClipColumn;
        int clip = Integer(clipColumn);
        if (!CharacterPose.IsClipIndex(clip))
        {
            throw new InvalidDataException("Invalid card pose clip.");
        }
        // 5241D2/5241E5/52421F: brow, eyes, mouth. 5286C0 supplies EYE maximum,
        // not mouth opening. Both exports explicitly close the mouth (XX+294=0).
        int browColumn = registered ? RegisteredBrowColumn : StockBrowColumn;
        int brow = Integer(browColumn);
        int eyesColumn = registered ? RegisteredEyesColumn : StockEyesColumn;
        int eyes = Integer(eyesColumn);
        int mouthColumn = registered ? RegisteredMouthColumn : StockMouthColumn;
        int mouth = Integer(mouthColumn);
        int eyeColumn = registered ? RegisteredEyeMaximumColumn : StockEyeMaximumColumn;
        if (columns.Length <= eyeColumn || !float.TryParse(
            columns[eyeColumn],
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out float eyeMaximum) || !float.IsFinite(eyeMaximum))
        {
            throw new InvalidDataException("Invalid card eye openness.");
        }

        var face = new CharacterFaceExpression(
            eyes,
            eyeMaximum,
            mouth,
            0,
            false)
        {
            Brow = brow
        };

        return new(clip, face, camera);

        int Integer(int selectorColumn)
        {
            if (columns.Length > selectorColumn && int.TryParse(
                columns[selectorColumn],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int selectorValue))
            {
                return selectorValue;
            }

            string message = $"Invalid card expression selector {selectorColumn} for personality {personality}.";
            throw new InvalidDataException(message);
        }

        string[]? Find(byte[]? table, int idColumn)
        {
            if (table is null)
            {
                return null;
            }

            foreach (string line in ShiftJis.GetString(table).Split('\n'))
            {
                var poseTableColumns = line.TrimEnd('\r', '\0').Split('\t');
                if (poseTableColumns.Length > idColumn && int.TryParse(poseTableColumns[idColumn], out int personalityId) && personalityId == personality)
                {
                    return poseTableColumns;
                }
            }

            return null;
        }
    }
}
