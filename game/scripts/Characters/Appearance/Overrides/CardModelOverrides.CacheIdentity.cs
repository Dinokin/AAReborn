using System.IO.Hashing;
using System.Runtime.InteropServices;
using AAReborn.Formats.AA2U.Cards;

namespace AAReborn.Characters.Appearance.Overrides;

internal sealed partial class CardModelOverrides
{
    internal void AppendCacheIdentity(XxHash128 hash, RosterMember member)
    {
        Text(_editedHairHighlight ?? _metadata.HairHighlight);
        Text(EyeTextureName(ExternalTextureKind.LeftEye));
        Text(EyeTextureName(ExternalTextureKind.RightEye));
        Text(EyeTextureName(ExternalTextureKind.Highlight));
        Text(TanName);
        Append(CustomTanColor);
        Optional(_metadata.OutlineColor);

        for (var part = 0; part < AauExtraHair.PartCount; part++)
        {
            IReadOnlyList<AauExtraHair> layers = ExtraHair(part);
            Append(layers.Count);

            for (var index = 0; index < layers.Count; index++)
            {
                AauExtraHair hair = layers[index];

                hash.Append([
                    hair.Slot,
                    hair.Flip,
                    hair.Adjustment
                ]);
            }
        }

        ReadOnlySpan<AauSliderValue> sliders = member.EditedAauSliders ?? _metadata.SliderRecords;
        Append(sliders.Length);
        hash.Append(MemoryMarshal.AsBytes(sliders));
        Transforms(_metadata.FrameTransformRules);
        Transforms(_metadata.BoneTransformRules);
        Append(_metadata.SubmeshOutlines.Count);

        foreach (AauCardMetadata.SubmeshOutlineRule outline in _metadata.SubmeshOutlines)
        {
            Selector(outline.Selector);
            Append(outline.Color);
            Append(outline.Rate);
        }

        Append(_metadata.SubmeshShadows.Count);

        foreach (AauCardMetadata.SubmeshShadowRule shadow in _metadata.SubmeshShadows)
        {
            Selector(shadow.Selector);
            Append(shadow.Color);
            Optional(shadow.Facing);
            Optional(shadow.Blur);
        }

        Append(_metadata.Rules.Count);

        foreach (AauCardMetadata.Rule rule in _metadata.Rules)
        {
            Text(rule.Archive);
            Text(rule.Member);
            Text(rule.Replacement);
        }

        Append(_metadata.Redirects.Count);

        foreach (AauCardMetadata.Redirect redirect in _metadata.Redirects)
        {
            Text(redirect.Archive);
            Text(redirect.Member);
            Text(redirect.TargetArchive);
            Text(redirect.TargetMember);
        }

        Replacements(_metadata.Textures);
        Replacements(_metadata.Objects);
        Append(_attachedAssets.Count);

        foreach ((string path, byte[] bytes) in _attachedAssets)
        {
            Text(path);
            Append(bytes.Length);
            hash.Append(bytes);
        }

        Append(_metadata.Blobs.Count);

        if (_metadata.Blobs.Count > 0)
        {
            foreach (AauCardMetadata.Blob blob in _metadata.Blobs.Values)
            {
                Text(blob.Path);
                Append(blob.DecodedOffset);
                Append(blob.Length);
            }

            // Reading DecodedAssets would unpack the entire card even on a cache hit.
            hash.Append(_metadata.CompressedAssets(member.ImportedCardData ?? member.NativeCard));
        }

        void Append<T>(in T field) where T : unmanaged
        {
            hash.Append(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in field)));
        }

        void Optional<T>(T? field) where T : unmanaged
        {
            Append(field.HasValue);

            if (field is { } present)
                Append(present);
        }

        void Text(string name)
        {
            Append(name.Length);
            hash.Append(MemoryMarshal.AsBytes(name.AsSpan()));
        }

        void Selector(AauCardMetadata.SubmeshSelector selector)
        {
            Text(selector.Model);
            Text(selector.Frame);
            Text(selector.Material);
        }

        void Transforms(IReadOnlyDictionary<AauTransformSelector, List<AauSrt>> rules)
        {
            Append(rules.Count);

            foreach ((AauTransformSelector selector, List<AauSrt> transforms) in rules)
            {
                Text(selector.Model);
                Text(selector.Name);
                Append(transforms.Count);
                hash.Append(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(transforms)));
            }
        }

        void Replacements(IReadOnlyDictionary<string, List<string>> rules)
        {
            Append(rules.Count);

            foreach ((string source, List<string> targets) in rules)
            {
                Text(source);
                Append(targets.Count);

                foreach (string target in targets)
                    Text(target);
            }
        }
    }
}