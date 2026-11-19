using System.Buffers.Binary;

internal sealed partial class CreatorDocument
{
    private const int DefaultAauStyle = 0;
    private IReadOnlyList<AauStyle>? _aauStyles;
    private Dictionary<int, byte[]> _aauStyleEdits = [];
    private byte[]? _defaultAauStyleData;
    private Dictionary<int, AauEyeEdits> _aauEyeEdits = [];
    private sealed record AauEyeEdits(string? Texture, string? Highlight);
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
        var aau = CardModelOverrides.ReadStyle(ImportedCard, preview, AauStyleIndex, loadAssets: false);

        return aau?.ImportedFileOverrides.Where(
            rule => allStyles || rule.StyleIndex == AauStyleIndex).ToArray() ?? [];
    }

    internal void UpdateAauFileRules(AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        ImportedCard = CardModelOverrides.RewriteFileRules(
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
        ImportedCard = CardModelOverrides.CopyStyle(
            ImportedCard,
            AauStyleIndex,
            name,
            payload,
            EyeTextureFile,
            EyeHighlightFile);
        _aauStyles = null;
        if (_aauSliderEdits.TryGetValue(AauStyleIndex, out var sliders))
        {
            _aauSliderEdits = new(_aauSliderEdits)
            {
                [AauStyles().Count - 1] = sliders
            };
        }

        AauAssetReferencesEdited |= EyeTextureFile is not null || EyeHighlightFile is not null;
    }

    internal void RemoveAauStyle(int index)
    {
        if (index == DefaultAauStyle)
            return;

        byte[] rewritten = CardModelOverrides.RemoveStyle(ImportedCard, index);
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
        _aauStyles = CardModelOverrides.ReadStyle(ImportedCard, preview, DefaultAauStyle, loadAssets: false)?.Styles ?? [];

        return _aauStyles;
    }

    internal bool CanSelectAauStyle(int index)
    {
        var styles = AauStyles();

        return index >= 0 && index < styles.Count && styles[index].Data is { } data && data[0] == Gender;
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
            _defaultAauStyleData = CardModelOverrides.CaptureStyle(payload, AauStyles()[DefaultAauStyle].Data!);

        var eyeEdits = new Dictionary<int, AauEyeEdits>(_aauEyeEdits);
        eyeEdits[AauStyleIndex] = new(EyeTextureFile, EyeHighlightFile);
        _aauEyeEdits = eyeEdits;
        byte[] selected = index == DefaultAauStyle ? _defaultAauStyleData! : styleEdits.GetValueOrDefault(index) ?? AauStyles()[index].Data!;
        CardModelOverrides.ApplyStyle(selected, payload);
        foreach (var field in Fields)
        {
            if (!CardModelOverrides.IsStyleField(field.Offset))
                continue;

            var value = payload[field.Offset..];
            Values[field.Key] = field.Width == sizeof(uint) ? BinaryPrimitives.ReadUInt32LittleEndian(value) : value[0];
        }

        Wardrobe = payload.Slice(WardrobeFile.Offset, WardrobeFile.Size).ToArray();
        var selectedEyes = _aauEyeEdits.GetValueOrDefault(index);
        EyeTextureFile = selectedEyes?.Texture;
        EyeHighlightFile = selectedEyes?.Highlight;
        _aauStyleEdits = styleEdits;
        AauStyleIndex = index;
    }

    private void ApplySelectedAauStyle(byte[] payload)
    {
        byte[]? data = AauStyleIndex == DefaultAauStyle
            ? _defaultAauStyleData
            : _aauStyleEdits.GetValueOrDefault(AauStyleIndex) ?? AauStyles()[AauStyleIndex].Data;
        if (data is not null)
            CardModelOverrides.ApplyStyle(data, payload);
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
            updatedChunk = CardModelOverrides.WriteStyles(sourceChunk, AauStyles(), styleEdits);
        }
        if (AauStyleIndex == DefaultAauStyle)
            return new(member, updatedChunk);

        int originalPreview = RosterCard.PreviewLength(ImportedCard);
        var original = ImportedCard.AsSpan(originalPreview, NativeFieldBytes);
        CardModelOverrides.ApplyStyle(_defaultAauStyleData!, payload);
        // Native card saves open on the default style. Disabled eye buffers retain their imported padding.
        for (int index = 0; index < ExternalEyePathCount; index++)
        {
            int enabledOffset = ExternalEyeEnabledOffset + index;
            if (payload[enabledOffset] != 0)
                continue;

            int offset = ExternalEyePathsOffset + index * NameBufferBytes;
            original.Slice(offset, NameBufferBytes).CopyTo(payload[offset..]);
        }

        var defaultEyes = _aauEyeEdits.GetValueOrDefault(DefaultAauStyle);
        var defaultMember = member with
        {
            AauStyleIndex = DefaultAauStyle,
            EditedAauSliders = _aauSliderEdits.GetValueOrDefault(DefaultAauStyle)?.Updated,
            EyeTextureEdited = defaultEyes?.Texture is not null,
            EyeHighlightEdited = defaultEyes?.Highlight is not null,
            Wardrobe = payload.Slice(WardrobeFile.Offset, WardrobeFile.Size).ToArray()
        };

        return new(defaultMember, updatedChunk);
    }

    private Dictionary<int, byte[]> PendingStyleEdits(ReadOnlySpan<byte> payload)
    {
        byte[] original = AauStyles()[AauStyleIndex].Data!;
        byte[] captured = CardModelOverrides.CaptureStyle(payload, original);
        if (AauStyleIndex == DefaultAauStyle)
        {
            int preview = RosterCard.PreviewLength(ImportedCard);
            var native = ImportedCard.AsSpan(preview);
            byte[] baseline = CardModelOverrides.CaptureStyle(native, original);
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
