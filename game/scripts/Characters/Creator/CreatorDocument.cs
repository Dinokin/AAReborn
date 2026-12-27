using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Personalities;

namespace AAReborn.Characters.Creator;

// Named editor values are authoritative. The imported card retains fields and
// AAU metadata that the editor does not yet expose.
internal sealed partial class CreatorDocument
{
    private const byte MaleSwimsuitIndoorShoes = 3;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Family { get; set; } = "";

    public string Given { get; set; } = "";

    public string Description { get; set; } = "";

    public int Gender => CurrentLook.Gender;
    public byte[] ImportedCard => _defaultLook.Card;
    internal CoverStyle CoverStyle { get; set; } = CoverStyle.Default;
    public byte[] Cover { get; set; } = [];

    public byte[] Portrait { get; set; } = [];

    internal bool HasSameContent(CreatorDocument other)
    {
        if (Id != other.Id || Family != other.Family || Given != other.Given || Description != other.Description || CoverStyle != other.CoverStyle || EmbedCharacterAssets != other.EmbedCharacterAssets || !ReferenceEquals(EmbeddedAssets, other.EmbeddedAssets) || !Cover.AsSpan().SequenceEqual(other.Cover) || !Portrait.AsSpan().SequenceEqual(other.Portrait) || !HasSameLooks(other) || !HasSamePrograms(other))
            return false;

        foreach ((CreatorItem Item, string Label) item in CreatorPersonality.Items)
        {
            if (GetItem(item.Item) != other.GetItem(item.Item))
                return false;
        }

        return true;
    }

    internal CreatorDocument Clone()
    {
        return new CreatorDocument
        {
            Id = Id,
            Family = Family,
            Given = Given,
            Description = Description,
            LoverItem = LoverItem,
            FriendItem = FriendItem,
            SexualItem = SexualItem,
            EmbedCharacterAssets = EmbedCharacterAssets,
            EmbeddedAssets = EmbeddedAssets,
            StyleIndex = StyleIndex,
            _defaultLook = _defaultLook.Clone(),
            _alternateStyles = CloneStyles(),
            _importedAssets = _importedAssets,
            _importedPrograms = _importedPrograms,
            _editedPrograms = _editedPrograms,
            CoverStyle = CoverStyle,
            Cover = Cover,
            Portrait = Portrait
        };

        CreatorStyle[] CloneStyles()
        {
            if (_alternateStyles.Length == 0)
                return [];

            var styles = (CreatorStyle[])_alternateStyles.Clone();

            if (StyleIndex > 0)
            {
                CreatorStyle current = styles[StyleIndex - 1];

                styles[StyleIndex - 1] = current with
                {
                    Look = current.Look.Clone()
                };
            }

            return styles;
        }
    }

    internal static CreatorDocument New(int gender)
    {
        if (gender is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(gender));

        // AA2Edit 0x41bb40 (command 0x2731) loads these bundled presets.
        // Constructor defaults are only a fallback and do not describe this character.
        var name = $"def{gender:00}.png";
        byte[] packed = Assets.Instance.ReadMember("jg2e01_00_00", name) ?? throw new InvalidDataException($"The original creator preset {name} is missing.");
        CreatorDocument document = Import(packed, "");

        if (document.Gender != gender)
        {
            var presetGenderMismatchMessage = $"The original creator preset {name} has the wrong gender.";

            throw new InvalidDataException(presetGenderMismatchMessage);
        }

        document.CoverStyle = CoverStyle.Default;
        document.Cover = [];
        document.Portrait = [];

        // 0x41caf0 clears garment patterns and installs the native garment flags.
        for (var index = 0; index < document.Wardrobe.Length; index++)
        {
            var slot = (WardrobeSlot)index;
            WardrobeOutfit outfit = document.Wardrobe[index];

            document.Wardrobe[index] = outfit with
            {
                SkirtPattern = default,
                UnderwearPattern = default,
                OnePieceFlag = gender == 1 && slot == WardrobeSlot.Swimsuit ? (byte)1 : (byte)0,
                UnderwearFlag = gender == 1 && slot != WardrobeSlot.Swimsuit ? (byte)1 : (byte)0,
                SkirtFlag = gender == 1 && slot == WardrobeSlot.Uniform ? (byte)1 : (byte)0,
                IndoorShoes = gender == 0 && slot == WardrobeSlot.Swimsuit ? MaleSwimsuitIndoorShoes : outfit.IndoorShoes
            };
        }

        return document;
    }
}