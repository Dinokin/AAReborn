using System.Globalization;
using Godot;

internal static partial class CharacterModel
{
    internal sealed record CardRenderPose(int Clip, CharacterFaceExpression Face, CharacterConversationCamera Camera);

    internal static CardRenderPose ReadCardPose(CharacterCard selected, bool portrait)
    {
        var bytes = selected.Member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        var fields = bytes.AsSpan(RosterCard.PreviewLength(bytes));
        int personality = fields[0x41d];
        int height = fields[selected.Member.Gender == 0 ? 0x429 : 0x42a];
        string cameraName = FormattableString.Invariant($"e{(portrait ? 1 : 0):D2}_{personality:D2}_{height:D2}.icf");
        var cameraBytes = Assets.Instance.ReadMember(Maker, cameraName) ??
            Assets.Instance.ReadRegisteredMember("jg2p01_", cameraName);
        if (cameraBytes is null || CharacterConversationCamera.Read(cameraBytes) is not { } camera ||
            camera.Fov <= 0 || camera.Fov >= Mathf.Pi)
        {
            throw new InvalidDataException($"Missing or invalid card camera '{cameraName}'.");
        }

        // AA2Edit 5227D0 remaps stock columns 5/6/7/8/9 to selectors
        // 4/5/6/7/8. Registry records put
        // selectors 4/5/6/7/8 in columns 9/10/11/12/13 (523710 remaps selectors).
        string[]? columns = null;
        bool registered = false;
        const string registry = "jg2p_00_00_00_00.lst";
        foreach (string pack in Assets.Instance.MemberPacks("jg2p05_", registry))
        {
            if (Find(Assets.Instance.ReadMember(pack, registry), 1) is { } row)
            {
                columns = row;
                registered = true;
                break;
            }
        }

        columns ??= Find(Assets.Instance.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst"), 0);
        if (columns is null)
        {
            throw new InvalidDataException($"Missing card pose for personality {personality}.");
        }

        int clip = Integer(registered ? 9 : 5);
        if (!CharacterPose.IsClipIndex(clip))
        {
            throw new InvalidDataException("Invalid card pose clip.");
        }
        // 5241D2/5241E5/52421F: brow, eyes, mouth. 5286C0 supplies EYE maximum,
        // not mouth opening. Both exports explicitly close the mouth (XX+294=0).
        int brow = Integer(registered ? 10 : 6);
        int eyes = Integer(registered ? 11 : 7);
        int mouth = Integer(registered ? 13 : 9);
        int eyeColumn = registered ? 12 : 8;
        if (columns.Length <= eyeColumn || !float.TryParse(
            columns[eyeColumn],
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out float eyeMaximum) || !float.IsFinite(eyeMaximum))
        {
            throw new InvalidDataException("Invalid card eye openness.");
        }

        return new(clip, new(
            eyes,
            eyeMaximum,
            mouth,
            0,
            false)
        {
            Brow = brow
        }, camera);

        int Integer(int column)
        {
            return columns.Length > column && int.TryParse(
                columns[column],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int value) ? value : throw new InvalidDataException($"Invalid card expression selector {column} for personality {personality}.");
        }

        string[]? Find(byte[]? table, int idColumn)
        {
            if (table is null)
            {
                return null;
            }

            foreach (string line in ShiftJis.GetString(table).Split('\n'))
            {
                var row = line.TrimEnd('\r', '\0').Split('\t');
                if (row.Length > idColumn && int.TryParse(row[idColumn], out int id) && id == personality)
                {
                    return row;
                }
            }

            return null;
        }
    }
}
