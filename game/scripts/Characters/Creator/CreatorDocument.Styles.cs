using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.AA2U.Cards;
using AAReborn.Formats.Original.Cards;
using AAReborn.Rendering.Creator;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private CreatorStyle[] _alternateStyles = [];

    private CreatorLook _defaultLook = new();
    private byte[]? _eyeAndHairCard;
    private IReadOnlyDictionary<int, AauExtraHair[]>? _importedExtraHair;
    private AauEyeEdits? _importedEyeNames;
    private string _importedHairHighlight = "";

    internal int StyleIndex { get; private set; }
    internal int StyleCount => _alternateStyles.Length + 1;
    internal int BaseGender => _defaultLook.Gender;
    private CreatorLook CurrentLook => StyleIndex == 0 ? _defaultLook : _alternateStyles[StyleIndex - 1].Look;
    private byte[] AppearanceCard => CurrentLook.Card;

    private void ReadImportedEyesAndHair()
    {
        if (ReferenceEquals(_eyeAndHairCard, AppearanceCard))
            return;

        AauCardMetadata? metadata = AppearanceCard.Length == 0 ? null : AauCardMetadata.Read(AppearanceCard, RosterCard.PreviewLength(AppearanceCard), false);

        _importedEyeNames = metadata is null ? null : new AauEyeEdits(metadata.LeftEye, metadata.RightEye, metadata.EyeHighlight);
        _importedHairHighlight = metadata?.HairHighlight ?? "";
        _importedExtraHair = metadata?.ExtraHairByPart;
        _eyeAndHairCard = AppearanceCard;
    }

    internal string StyleName(int index) => index == 0 ? AauCardMetadata.DefaultStyleName : _alternateStyles[index - 1].Name;

    internal void SelectStyle(int index)
    {
        if ((uint)index >= StyleCount)
            throw new ArgumentOutOfRangeException(nameof(index));

        // Snapshots share inactive styles. Detach before exposing a mutable look.
        if (index != 0 && index != StyleIndex)
        {
            CreatorStyle style = _alternateStyles[index - 1];

            _alternateStyles[index - 1] = style with
            {
                Look = style.Look.Clone()
            };
        }

        StyleIndex = index;
    }

    internal void DuplicateStyle(string name)
    {
        name = ValidateStyleName(name);
        CreatorLook look = CurrentLook.Clone();
        byte[] packed = StyleIndex == 0 ? [] : _alternateStyles[StyleIndex - 1].PackedNative;

        if (StyleIndex == 0 && look.Card.Length != 0)
        {
            IReadOnlyList<AauCardStyle> styles = AauCardMetadata.ReadStyles(look.Card);
            byte[] native = RosterCard.ReadNative(look.Card, "").NativeCard!;

            if (styles.Count == 0 && !AauCardEnvelope.AauChunkFromCard(native).IsEmpty)
                throw new InvalidDataException("This card's AA2U styles cannot be edited.");

            byte[] projectionBase = RosterCard.CreateStyleProjectionBase(native, CreatorPhotoImage.BlankPreview());

            look.Card = styles.Count == 0
                ? projectionBase
                : AauCardMetadata.ProjectStyleCard(native, projectionBase, styles[0] with
                {
                    NativeData = []
                });

            if (styles.Count != 0)
                packed = styles[0].NativeData;
        }

        _alternateStyles =
        [
            .. _alternateStyles,
            new CreatorStyle(name, packed, look)
        ];

        StyleIndex = _alternateStyles.Length;
    }

    internal void RemoveStyle(int index)
    {
        if (index <= 0 || index >= StyleCount)
            throw new ArgumentOutOfRangeException(nameof(index));

        _alternateStyles =
        [
            .. _alternateStyles.AsSpan(0, index - 1),
            .. _alternateStyles.AsSpan(index)
        ];

        if (StyleIndex == index)
            StyleIndex = 0;
        else if (StyleIndex > index)
            StyleIndex--;
    }

    private string ValidateStyleName(string name)
    {
        name = name.Trim();

        if (name.Length == 0 || name.Length > AauCardMetadata.MaximumStyleNameLength || name.Contains('\0'))
            throw new InvalidDataException($"Enter a style name up to {AauCardMetadata.MaximumStyleNameLength} characters.");

        for (var index = 0; index < StyleCount; index++)
        {
            if (name == StyleName(index))
                throw new InvalidDataException("A style with that name already exists.");
        }

        return name;
    }

    private static CreatorLook ReadLook(RosterCard.CreatorCardSnapshot snapshot, byte[] card) => new()
    {
        Gender = snapshot.Member.Gender,
        Card = card,
        Wardrobe = snapshot.Member.Wardrobe!,
        Fields = snapshot.Values,
        ImportedEyes = snapshot.NativeEyes
    };

    private static CreatorStyle ReadStyle(byte[] original, byte[] projectionBase, AauCardStyle style)
    {
        byte[] projection = AauCardMetadata.ProjectStyleCard(original, projectionBase, style);
        CreatorLook look = ReadLook(RosterCard.ReadCreator(projection, "", Fields), projection);

        if (look.Gender == 0)
            // DEVIATION: AAU leaves the native male body-type selector shared; derive the editor selector from the applied style's figure. Reason: the control describes the selected style.
            look.Fields["maleHeight"] = look.Fields["figure"] switch
            {
                0 => 0,
                2 => 3,
                _ => look.Fields["height"] == 2 ? 2u : 1u
            };

        return new CreatorStyle(style.Name, style.NativeData, look);
    }

    private static bool IsStyleField(RosterCard.CreatorCardField field) => field.Offset is >= OriginalCardFields.MaleHeight and < OriginalCardFields.Intelligence;

    private bool HasSameLooks(CreatorDocument other)
    {
        if (!_defaultLook.SameAs(other._defaultLook) || _alternateStyles.Length != other._alternateStyles.Length)
            return false;

        for (var index = 0; index < _alternateStyles.Length; index++)
        {
            CreatorStyle style = _alternateStyles[index];
            CreatorStyle compared = other._alternateStyles[index];

            if (style.Name != compared.Name || !style.Look.SameAs(compared.Look))
                return false;
        }

        return true;
    }

    private sealed record CreatorStyle(string Name, byte[] PackedNative, CreatorLook Look);

    private sealed class CreatorLook
    {
        internal int Gender { get; init; } = 1;
        internal byte[] Card { get; set; } = [];
        internal WardrobeOutfit[] Wardrobe { get; init; } = [];
        internal Dictionary<string, uint> Fields { get; init; } = new(StringComparer.Ordinal);
        internal NativeEyeTexturePaths ImportedEyes { get; init; }
        internal AauEyeEdits? EyeEdits { get; set; }
        internal string? EditedHairHighlight { get; set; }
        internal ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? EditedExtraHair { get; set; }
        internal AauSliderEdit? Sliders { get; set; }
        internal AauTanEdits TanEdits { get; set; }
        internal bool FileRulesEdited { get; set; }
        internal bool HasEditedAssetReferences => FileRulesEdited || EyeEdits is not null || EditedHairHighlight is not null || TanEdits.Name is not null;

        internal CreatorLook Clone() => new()
        {
            Gender = Gender,
            Card = Card,
            Wardrobe = Wardrobe.ToArray(),
            Fields = new Dictionary<string, uint>(Fields, StringComparer.Ordinal),
            ImportedEyes = ImportedEyes,
            EyeEdits = EyeEdits,
            EditedHairHighlight = EditedHairHighlight,
            EditedExtraHair = EditedExtraHair,
            TanEdits = TanEdits,
            Sliders = Sliders,
            FileRulesEdited = FileRulesEdited
        };

        internal bool SameAs(CreatorLook other)
        {
            if (Gender != other.Gender || TanEdits != other.TanEdits || EyeEdits != other.EyeEdits || EditedHairHighlight != other.EditedHairHighlight || !Card.AsSpan().SequenceEqual(other.Card) || !SameSliders(Sliders, other.Sliders) || !SameExtraHair(EditedExtraHair, other.EditedExtraHair) || Wardrobe.Length != other.Wardrobe.Length || Fields.Count != other.Fields.Count)
                return false;

            for (var slot = 0; slot < Wardrobe.Length; slot++)
            {
                if (!Wardrobe[slot].HasSameValues(other.Wardrobe[slot]))
                    return false;
            }

            foreach ((string name, uint contents) in Fields)
            {
                if (!other.Fields.TryGetValue(name, out uint saved) || contents != saved)
                    return false;
            }

            return true;
        }
    }
}