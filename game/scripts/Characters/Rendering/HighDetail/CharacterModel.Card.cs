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
    private const int RegisteredEyeMaximumColumn = 12;
    private const int StockEyeMaximumColumn = 8;
    private const int NeutralExpressionIndex = 0;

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

        // AA2Edit 5227D0 maps stock columns 5–8 to selectors 4–7. Registry records use columns 9–12 (523710).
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
        int browColumn = registered ? RegisteredBrowColumn : StockBrowColumn;
        int brow = Integer(browColumn);
        int eyesColumn = registered ? RegisteredEyesColumn : StockEyesColumn;
        // Save resets the face (4360D0) and freezes its expression clock. The cover applies its eye selector immediately.
        int eyes = portrait ? NeutralExpressionIndex : Integer(eyesColumn);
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
            NeutralExpressionIndex,
            0,
            false)
        {
            Brow = brow,
            UseRestoredCardBrow = portrait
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
