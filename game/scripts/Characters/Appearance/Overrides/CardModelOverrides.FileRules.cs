using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Appearance.Overrides;

internal enum AauFileOverrideKind
{
    ArchiveReplacement = 0,
    TextureReplacement = 1,
    ObjectReplacement = 2,
    ArchiveRedirect = 3
}

internal sealed record AauFileOverride(AauFileOverrideKind Kind, string InputPath, string OutputPath);

internal sealed partial class CardModelOverrides
{
    internal bool HasObjectOverrides => _metadata.Objects.Count > 0;

    internal AssetFile? FindTexture(string name) => FindNamedRule(_metadata.Textures, name);

    internal XxFrame ApplyObjectOverrides(XxFrame frame)
    {
        if (FindNamedRule(_metadata.Objects, frame.Name) is { } replacement)
            return XxModel.DecodeReplacementFrame(replacement.Bytes, replacement.Name);

        for (var index = 0; index < frame.Children.Length; index++)
            frame.Children[index] = ApplyObjectOverrides(frame.Children[index]);

        return frame;
    }

    private AssetFile? FindNamedRule(IReadOnlyDictionary<string, List<string>> rules, string name)
    {
        if (rules.TryGetValue(name, out List<string>? targets))
            foreach (string target in targets)
            {
                if (target.Length > 0 && ReadOverride(target) is { } bytes)
                    return new AssetFile(target, bytes);
            }

        return null;
    }
}