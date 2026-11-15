using System.Text;

internal sealed record CharacterEditorPose(int Clip, string Name)
{
    private const int AnimationHeaderBytes = 10;
    private const int NameBytes = 64;
    private const int ShiftJisCodePage = 932;

    internal static IReadOnlyList<CharacterEditorPose> Read(byte[] bytes)
    {
        if (!CharacterPose.IsAnimationOnly(bytes))
        {
            return [];
        }

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
        var poses = new List<CharacterEditorPose>();
        for (int clip = 0; clip < CharacterPose.ClipCount; clip++)
        {
            int offset = AnimationHeaderBytes + clip * CharacterPose.ClipSize;
            var nameBytes = bytes.AsSpan(offset, NameBytes).ToArray();
            for (int index = 0; index < nameBytes.Length; index++)
            {
                nameBytes[index] ^= byte.MaxValue;
            }
            string name = encoding.GetString(nameBytes).TrimEnd('\0');
            if (!string.IsNullOrWhiteSpace(name))
            {
                poses.Add(new CharacterEditorPose(clip, name));
            }
        }

        return poses;
    }
}
