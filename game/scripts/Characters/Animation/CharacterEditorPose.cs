using System.Text;

internal sealed record CharacterEditorPose(int Clip, string Name)
{
    private const int AnimationHeaderBytes = 10;
    private const int NameBytes = 64;
    private const int ShiftJisCodePage = 932;

    internal static IReadOnlyList<CharacterEditorPose> Read(byte[] animationBytes)
    {
        if (!CharacterPose.IsAnimationOnly(animationBytes))
        {
            return [];
        }

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
        var poses = new List<CharacterEditorPose>();
        for (int clip = 0; clip < CharacterPose.ClipCount; clip++)
        {
            int clipByteOffset = AnimationHeaderBytes + clip * CharacterPose.ClipSize;
            var nameBytes = animationBytes.AsSpan(clipByteOffset, NameBytes).ToArray();
            for (int nameByteIndex = 0; nameByteIndex < nameBytes.Length; nameByteIndex++)
            {
                nameBytes[nameByteIndex] ^= byte.MaxValue;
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
