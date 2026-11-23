using AAReborn.Formats.AA2U;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private const int DefaultAauStyle = 0;
    private IReadOnlyList<AauStyle>? _aauStyles;
    private Dictionary<int, byte[]> _aauStyleEdits = [];
    private byte[]? _defaultAauStyleData;
    private Dictionary<int, AauEyeEdits> _aauEyeEdits = [];
    internal sealed record AauCardSave(RosterMember Member, byte[]? UpdatedChunk = null);

    internal int AauStyleIndex
    {
        get; private set;
    }
    internal bool AauAssetReferencesEdited
    {
        get; private set;
    }

    internal AauFileOverride[] AauFileRules(bool allStyles = false)
    {
        if (ImportedCard.Length == 0)
            return [];

        int preview = RosterCard.PreviewLength(ImportedCard);
        var aau = AauCardMetadata.ReadStyle(ImportedCard, preview, AauStyleIndex, loadAssets: false);

        return aau?.ImportedFileOverrides.Where(
            rule => allStyles || rule.StyleIndex == AauStyleIndex).ToArray() ?? [];
    }

    internal void UpdateAauFileRules(AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        ImportedCard = AauCardMetadata.RewriteFileRules(
            ImportedCard,
            AauStyleIndex,
            kind,
            rules);
        _aauStyles = null;
        AauAssetReferencesEdited = true;
    }

    internal void AddAauStyle(string name)
    {
        var member = ToMember();
        byte[] native = member.NativeCard!;
        int preview = RosterCard.PreviewLength(native);
        var payload = native.AsSpan(preview);
        ImportedCard = AauCardMetadata.CopyStyle(ImportedCard, AauStyleIndex, name, payload);
        _aauStyles = null;
        if (_aauSliderEdits.TryGetValue(AauStyleIndex, out var sliders))
        {
            _aauSliderEdits = new(_aauSliderEdits)
            {
                [AauStyles().Count - 1] = sliders
            };
        }

        if (SelectedEyeEdits is { } eyeEdits)
        {
            _aauEyeEdits = new(_aauEyeEdits)
            {
                [AauStyles().Count - 1] = eyeEdits
            };
        }
    }

    internal void RemoveAauStyle(int index)
    {
        if (index == DefaultAauStyle)
            return;

        byte[] rewritten = AauCardMetadata.RemoveStyle(ImportedCard, index);
        if (index == AauStyleIndex)
            SelectAauStyle(DefaultAauStyle);
        else if (index < AauStyleIndex)
            AauStyleIndex--;

        ImportedCard = rewritten;
        _aauStyles = null;
        _aauStyleEdits = RemoveStyleIndex(_aauStyleEdits, index);
        _aauEyeEdits = RemoveStyleIndex(_aauEyeEdits, index);
        _aauSliderEdits = RemoveStyleIndex(_aauSliderEdits, index);
    }

    private static Dictionary<int, T> RemoveStyleIndex<T>(Dictionary<int, T> styles, int index)
    {
        return styles.Where(
            entry => entry.Key != index).ToDictionary(
            entry => entry.Key > index ? entry.Key - 1 : entry.Key,
            entry => entry.Value);
    }

    internal IReadOnlyList<AauStyle> AauStyles()
    {
        if (ImportedCard.Length == 0)
            return [];
        if (_aauStyles is not null)
            return _aauStyles;

        int preview = RosterCard.PreviewLength(ImportedCard);
        _aauStyles = AauCardMetadata.ReadStyle(ImportedCard, preview, DefaultAauStyle, loadAssets: false)?.Styles ?? [];

        return _aauStyles;
    }

    internal bool CanSelectAauStyle(int index)
    {
        var styles = AauStyles();

        return index >= 0 && index < styles.Count && styles[index].Data is { } data && AauCardMetadata.StyleGender(data) == Gender;
    }

    internal void SelectAauStyle(int index)
    {
        if (index == AauStyleIndex || !CanSelectAauStyle(index) || !CanSelectAauStyle(AauStyleIndex))
            return;

        var member = ToMember();
        byte[] native = member.NativeCard!;
        int preview = RosterCard.PreviewLength(native);
        var payload = native.AsSpan(preview);
        var styleEdits = PendingStyleEdits(payload);
        if (AauStyleIndex == DefaultAauStyle)
            _defaultAauStyleData = AauCardMetadata.CaptureStyle(payload, AauStyles()[DefaultAauStyle].Data!);

        byte[] selected = index == DefaultAauStyle ? _defaultAauStyleData! : styleEdits.GetValueOrDefault(index) ?? AauStyles()[index].Data!;
        AauCardMetadata.ApplyStyle(selected, payload);
        foreach (var field in Fields)
        {
            if (!AauCardMetadata.IsStyleField(field.Offset))
                continue;

            Values[field.Key] = RosterCard.ReadCreatorField(payload, field);
        }

        Wardrobe = WardrobeFile.Decode(payload.Slice(WardrobeFile.Offset, WardrobeFile.Size));
        _styledEyeTextures = RosterCard.ReadEyeTexturePaths(payload);
        _aauStyleEdits = styleEdits;
        AauStyleIndex = index;
    }

    private byte[]? SelectedAauStyleData()
    {
        return AauStyleIndex == DefaultAauStyle
            ? _defaultAauStyleData
            : _aauStyleEdits.GetValueOrDefault(AauStyleIndex) ?? AauStyles()[AauStyleIndex].Data;
    }

    internal AauCardSave WriteAauStyleData(RosterMember member)
    {
        if (!CanSelectAauStyle(AauStyleIndex))
            return new(member);

        byte[]? updatedChunk = null;
        byte[] native = member.NativeCard!;
        int preview = RosterCard.PreviewLength(native);
        var payload = native.AsSpan(preview);
        var styleEdits = PendingStyleEdits(payload);
        if (styleEdits.Count > 0)
        {
            int sourcePreview = RosterCard.PreviewLength(ImportedCard);
            var sourceChunk = RosterCard.AauChunk(ImportedCard.AsSpan(0, sourcePreview));
            updatedChunk = AauCardMetadata.WriteStyles(sourceChunk, AauStyles(), styleEdits);
        }
        if (AauStyleIndex == DefaultAauStyle)
            return new(member, updatedChunk);

        AauCardMetadata.ApplyStyle(_defaultAauStyleData!, payload);
        RosterCard.RestoreDisabledEyePaths(RosterCard.NativeFields(ImportedCard), payload);

        var defaultMember = member with
        {
            AauStyleIndex = DefaultAauStyle,
            EditedAauSliders = _aauSliderEdits.GetValueOrDefault(DefaultAauStyle)?.Updated,
            EditedAauEyes = _aauEyeEdits.GetValueOrDefault(DefaultAauStyle),
            Wardrobe = WardrobeFile.Decode(payload.Slice(WardrobeFile.Offset, WardrobeFile.Size))
        };

        return new(defaultMember, updatedChunk);
    }

    private Dictionary<int, byte[]> PendingStyleEdits(ReadOnlySpan<byte> payload)
    {
        byte[] original = AauStyles()[AauStyleIndex].Data!;
        byte[] captured = AauCardMetadata.CaptureStyle(payload, original);
        if (AauStyleIndex == DefaultAauStyle)
        {
            int preview = RosterCard.PreviewLength(ImportedCard);
            var native = ImportedCard.AsSpan(preview);
            byte[] baseline = AauCardMetadata.CaptureStyle(native, original);
            for (int index = 0; index < captured.Length; index++)
            {
                if (captured[index] == baseline[index])
                    captured[index] = original[index];
            }
        }

        var previous = _aauStyleEdits.GetValueOrDefault(AauStyleIndex);
        if (previous is not null && captured.AsSpan().SequenceEqual(previous))
            return _aauStyleEdits;

        bool sameAsOriginal = captured.AsSpan().SequenceEqual(original);
        if (sameAsOriginal && previous is null)
            return _aauStyleEdits;

        var edits = new Dictionary<int, byte[]>(_aauStyleEdits);
        if (sameAsOriginal)
        {
            edits.Remove(AauStyleIndex);
        }
        else
        {
            edits[AauStyleIndex] = captured;
        }

        return edits;
    }

    internal bool HasSameAauStyleEdits(CreatorDocument other)
    {
        if (_aauStyleEdits.Count != other._aauStyleEdits.Count)
            return false;

        foreach (var entry in _aauStyleEdits)
        {
            if (!other._aauStyleEdits.TryGetValue(entry.Key, out var data) || !entry.Value.AsSpan().SequenceEqual(data))
                return false;
        }

        return HasSameAauSliderEdits(other) && _aauEyeEdits.Count == other._aauEyeEdits.Count && _aauEyeEdits.All(
            entry => other._aauEyeEdits.GetValueOrDefault(entry.Key) == entry.Value);
    }
}
