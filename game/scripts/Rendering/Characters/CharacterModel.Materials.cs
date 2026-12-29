using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Settings;
using Godot;
using CharacterMosaicAnimation = AAReborn.Rendering.Characters.Shared.Materials.CharacterMosaicAnimation;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;
using CharacterSkinLiquidTextures = AAReborn.Rendering.Characters.Shared.Materials.CharacterSkinLiquidTextures;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const int DefaultMosaicSlot = 0;
    private const int CardSkinColorOffset = OriginalCardFields.SkinColor;
    private const int CardMosaicOffset = OriginalCardFields.Mosaic;
    private const int CardIrisShapeOffset = OriginalCardFields.IrisShape;
    private const int CardEyelidOffset = OriginalCardFields.Eyelid;
    private const int CardUpperLashOffset = OriginalCardFields.UpperLash;
    private const int CardLowerLashOffset = OriginalCardFields.LowerLash;
    private const int CardMoleOffset = OriginalCardFields.Mole0;

    private static bool ShowOutlines => GameSettings.Instance?.GetValue("system", "show_outlines").AsBool() ?? true;

    internal static int OutfitColor(ReadOnlySpan<char> name)
    {
        return name switch
        {
            "huku_00" => (int)GarmentPart.Primary,
            "huku_01" => (int)GarmentPart.Secondary,
            "huku_02" => (int)GarmentPart.Tertiary,
            "huku_03" => (int)GarmentPart.Quaternary,
            "Lo_00" or "zubon_00" => (int)GarmentPart.Skirt,
            "Lo_01" => (int)GarmentPart.SecondarySkirt,
            "sitagi_00" => (int)GarmentPart.Underwear,
            "kh_00" or "ko_00" or "kr_00" or "kc_00" or "kp_00" or "kutusita_00" => (int)GarmentPart.Socks,
            "kutuU_00" or "kutuS_00" or "kutuK_00" or "kutuP_00" => (int)GarmentPart.IndoorShoes,
            _ => (int)GarmentPart.None
        };
    }

    private readonly record struct MaterialSource(Dictionary<string, byte[]> Textures, XxSurface Surface);

    private readonly record struct MaterialOptions(bool Toon, XxOutline? Outline, Transform3D GlossFrame, CharacterDrawPass DrawPass)
    {
        internal bool Track { get; init; } = true;
        internal ShaderMaterial? RefreshTarget { get; init; }
    }

    private sealed partial class Appearance
    {
        private const byte SurfaceBlendMask = 0x1c;
        private const byte SurfaceDefaultBlend = 0;
        private const byte SurfaceAdditiveBlend = 0x04;
        private const byte SurfaceMultiplyBlend = 0x08;
        private const byte SurfaceAlphaBlend = 0x0c;
        private const byte SurfaceDisableDepthWrites = 0x80;

        private const float MinimumGlossDeterminant = 0.00001f;
        private const float MinimumGlossPower = 0.001f;
        private const float MinimumVisibleTightsOpacity = 1f / byte.MaxValue;
        private const float FullyTransparentCutoff = 2f;
        private const string CreatorHairGlossMetadata = "creator_hair_gloss";

        private const string UnusedBitmapAlpha = "unused_bitmap_alpha";

        private static readonly string[] MoleNames =
        [
            "hokuroLU",
            "hokuroRU",
            "hokuroLS",
            "hokuroRS"
        ];

        internal static readonly int[] PaletteOffsets =
        [
            OriginalCardFields.SkinColor,
            OriginalCardFields.HairColor,
            OriginalCardFields.GlassesColor,
            OriginalCardFields.EyebrowColor,
            OriginalCardFields.LeftEyeColor,
            OriginalCardFields.RightEyeColor
        ];

        private static readonly StringName[] GarmentShaderParameters =
        [
            Uniforms.ToonRamp,
            Uniforms.BaseColor,
            Uniforms.SharpDecal,
            Uniforms.Decal,
            Uniforms.UseSharpDecal,
            Uniforms.AlphaCutoff,
            Uniforms.Opacity,
            Uniforms.Tint
        ];

        private static readonly Vector2 PoserEyes = new(0.75f, 0);
        private static readonly Vector2 PoserFace = new(0.45f, 0);
        private static readonly Vector2 PoserHair = new(0.4f, 0);
        private static readonly Vector2 PoserSkin = new(0.35f, 0);
        private static readonly Vector2 PoserFabric = new(0.2f, 0);
        private static readonly Vector2 PoserAccessory = new(0.2f, 0.5f);
        private readonly NativeEyeTexturePaths _eyeTexturePaths;
        private readonly int _faceSlot;

        private readonly Dictionary<string, (AssetFile? AssetSource, Color Tint, ImageTexture? Texture)> _garmentTextures = new(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<int, List<Action>>? _garmentUpdates;
        private readonly int _height;
        private readonly List<Action> _lipUpdates = [];
        private readonly List<Action> _mosaicUpdates = [];
        private readonly Color[] _outfit = new Color[WardrobeOutfit.PaletteColorCount];
        private readonly CardModelOverrides? _overrides;
        private readonly Dictionary<Material, List<Action<CharacterShadows?>>> _paletteMaterialUpdates = [];
        private readonly Dictionary<int, List<Action<CharacterShadows?>>> _paletteUpdates = [];
        private readonly string _prefix;
        private float _bodyDetailOpacity;
        private string _bodyDetailTexture;

        private List<Action>? _bodyDetailUpdates;
        private string _bodyHairTexture;
        private Color _bodyHairTint;
        private List<Action>? _bodyHairUpdates;
        private byte _bodyTextureSlot;
        private Color _brows;
        private CharacterEyeTextures? _externalTextures;
        private Dictionary<string, GeneratedSkin>? _generatedSkin;
        private Color _glasses;
        private Color _hair;
        private ImageTexture? _hairGloss;
        private List<NativeRendering.ProjectionTarget>? _hairGlossProjections;
        private bool _hairGlossRead;
        private Dictionary<ShaderMaterial, ImageTexture?>? _hairHighlightMaterials;
        private int _highlight;
        private int _iris;
        private Color _leftEye;
        private int _lipColor;
        private float _lipOpacity;
        private bool _outdoorShoes;
        private Color _rightEye;
        private int _shoe;
        private Color _skin;
        private WardrobePattern _skirt;
        private int _sock;
        private float _tanOpacity;
        private byte _tanSlot;

        private Dictionary<string, ImageTexture?>? _textures;
        private WardrobePattern _underwear;

        public Appearance(ReadOnlySpan<byte> card, WardrobeOutfit outfit, bool male, int height, int slot, CardModelOverrides? overrides, bool outdoorShoes, bool editWardrobe)
        {
            _garmentUpdates = editWardrobe ? [] : null;
            _overrides = overrides;
            _eyeTexturePaths = RosterCard.ReadEyeTexturePaths(card);
            _outdoorShoes = outdoorShoes;
            _prefix = male ? "s00" : "a00";
            _height = male ? height : 0;
            _faceSlot = card[CardFaceSlotOffset];
            SkinTextures = OriginalSkinTextures.Read(male, overrides);
            _tanSlot = card[OriginalCardFields.TanType];
            _tanOpacity = card[OriginalCardFields.TanOpacity] * PercentReciprocal;
            Style = slot;
            _sock = outfit.Socks;
            _shoe = outdoorShoes ? outfit.OutdoorShoes : outfit.IndoorShoes;
            _skirt = outfit.SkirtPattern;
            _underwear = outfit.UnderwearPattern;
            _iris = card[OriginalCardFields.EyeTexture];
            _highlight = card[OriginalCardFields.EyeHighlight];
            _skin = ReadAppearanceColor(card, OriginalCardFields.SkinColor);
            _bodyHairTexture = BodyHairName(_prefix, card[OriginalCardFields.PubicShape]);

            _bodyHairTint = ReadAppearanceColor(card, OriginalCardFields.PubicColor) with
            {
                A = card[OriginalCardFields.PubicOpacity] * PercentReciprocal
            };

            _bodyDetailTexture = SkinTextures.Texture("tikubi_00", _height, male ? 0 : card[OriginalCardFields.NippleType], card[OriginalCardFields.NippleColor]) ?? "";
            float bodyDetailOpacity = card[OriginalCardFields.NippleOpacity] * PercentReciprocal;
            _bodyDetailOpacity = Mathf.Min(1, bodyDetailOpacity);
            _bodyTextureSlot = card[CardMosaicOffset];
            _hair = ReadAppearanceColor(card, OriginalCardFields.HairColor);
            _glasses = ReadAppearanceColor(card, OriginalCardFields.GlassesColor);
            _brows = ReadAppearanceColor(card, OriginalCardFields.EyebrowColor);
            _leftEye = ReadAppearanceColor(card, OriginalCardFields.LeftEyeColor);
            _rightEye = ReadAppearanceColor(card, OriginalCardFields.RightEyeColor);
            Lipstick = !male && card[OriginalCardFields.LipOpacity] != 0;
            _lipColor = card[OriginalCardFields.LipColor];
            float lipOpacity = card[OriginalCardFields.LipOpacity] * PercentReciprocal;
            _lipOpacity = Mathf.Clamp(lipOpacity, 0, 1);
            FaceLayers = [];
            RefreshFaceLayers(card);

            for (var garmentPartIndex = 0; garmentPartIndex < _outfit.Length; garmentPartIndex++)
                _outfit[garmentPartIndex] = ReadWardrobeColor(outfit.Palette[garmentPartIndex]);
        }

        internal Dictionary<int, AppliedPattern>? Patterns { get; set; }

        internal bool IncludeStrapOn { get; init; }
        internal HashSet<string>? CreatorTextureNames { get; init; }
        internal List<CreatorModelTargets>? RuleTargets { get; init; }
        internal bool StageLighting { get; set; }
        internal EncounterTextures? EncounterTextures { get; init; }
        internal CampusResources? Campus { get; init; }

        public bool Lipstick { get; }

        public bool KeepLip { get; set; }

        internal OriginalSkinTextures SkinTextures { get; }

        private CharacterEyeTextures ExternalTextures => _externalTextures ??= CharacterEyeTextures.Resolve(_eyeTexturePaths, _overrides);

        internal int Style { get; }

        internal EncounterOutfit? DisplayOutfit { get; init; }

        internal WardrobeSlot UseCase { get; set; }

        internal CharacterMosaicAnimation? MosaicAnimation { get; init; }

        internal bool TrackPalette { get; init; }
        internal bool KeepHiddenMeshes { get; init; }

        internal bool KeepMouthLiquid { get; init; }

        internal CharacterSkinLiquidTextures? SkinLiquid { get; set; }
        internal CharacterSkinLiquidTextures? PreviousSkinLiquid { get; set; }

        public HashSet<string> FaceLayers { get; }

        internal PreparedTextures? PredecodedTextures { get; set; }

        internal void RefreshFaceLayers(ReadOnlySpan<byte> cardFields)
        {
            FaceLayers.Clear();
            int shape = cardFields[CardIrisShapeOffset];
            int eyelidStyleIndex = _prefix == "s00" ? 0 : cardFields[CardEyelidOffset];
            int upperLash = _prefix == "s00" ? 0 : cardFields[CardUpperLashOffset];
            int lowerLash = _prefix == "s00" ? 0 : cardFields[CardLowerLashOffset];

            FaceLayers.UnionWith([
                $"meL{shape}",
                $"meR{shape}",
                $"mehiL{shape}",
                $"mehiR{shape}",
                $"merefL{shape}",
                $"merefR{shape}",
                $"mabuta{eyelidStyleIndex}",
                $"matugeU{upperLash}",
                $"matugeU{upperLash}t",
                $"matugeS{lowerLash}"
            ]);

            if (_prefix != "s00")
                for (var moleIndex = 0; moleIndex < MoleNames.Length; moleIndex++)
                {
                    if (cardFields[CardMoleOffset + moleIndex] != 0)
                        FaceLayers.Add(MoleNames[moleIndex]);
                }
        }

        internal void RefreshEyeTextures(ReadOnlySpan<byte> cardFields)
        {
            var external = CharacterEyeTextures.Resolve(RosterCard.ReadEyeTexturePaths(cardFields), _overrides);
            bool irisChanged = _iris != cardFields[OriginalCardFields.EyeTexture];
            bool highlightChanged = _highlight != cardFields[OriginalCardFields.EyeHighlight];
            bool leftChanged = EyeLayerChanged(_externalTextures?.LeftEye, external.LeftEye, irisChanged);
            bool rightChanged = EyeLayerChanged(_externalTextures?.RightEye, external.RightEye, irisChanged);
            highlightChanged = EyeLayerChanged(_externalTextures?.Highlight, external.Highlight, highlightChanged);
            _iris = cardFields[OriginalCardFields.EyeTexture];
            _highlight = cardFields[OriginalCardFields.EyeHighlight];
            _externalTextures = external;

            if (leftChanged)
                RefreshPaletteChannel(OriginalCardFields.LeftEyeColor);

            if (rightChanged)
                RefreshPaletteChannel(OriginalCardFields.RightEyeColor);

            if (highlightChanged)
                RefreshPaletteChannel(OriginalCardFields.EyeHighlight);
        }

        private static bool EyeLayerChanged(AssetFile? previous, AssetFile? current, bool stockChanged)
        {
            if (previous is null && current is null)
                return stockChanged;

            return previous is null || current is null || previous.Name != current.Name || !previous.Bytes.AsSpan().SequenceEqual(current.Bytes);
        }


        private void RefreshPaletteChannel(int offset, CharacterShadows? shadows = null)
        {
            if (_paletteUpdates.TryGetValue(offset, out List<Action<CharacterShadows?>>? updates))
                foreach (Action<CharacterShadows?> update in updates)
                    update(shadows);
        }

        internal void ReleasePaletteMaterials(IEnumerable<MeshInstance3D> meshes)
        {
            foreach (MeshInstance3D mesh in meshes)
            {
                for (int surface = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
                {
                    Material material = mesh.Mesh.SurfaceGetMaterial(surface);

                    if (material is ShaderMaterial shader)
                        _hairHighlightMaterials?.Remove(shader);

                    if (!_paletteMaterialUpdates.Remove(material, out List<Action<CharacterShadows?>>? removed))
                        continue;

                    foreach (List<Action<CharacterShadows?>> updates in _paletteUpdates.Values)
                        updates.RemoveAll(removed.Contains);
                }
            }
        }

        public void RefreshPalette(ReadOnlySpan<byte> cardFields, bool tanChanged, Node model)
        {
            byte tanSlot = cardFields[OriginalCardFields.TanType];
            float tanOpacity = cardFields[OriginalCardFields.TanOpacity] * PercentReciprocal;

            tanChanged |= _tanSlot != tanSlot || _tanOpacity != tanOpacity;

            if (tanChanged)
            {
                _tanSlot = tanSlot;
                _tanOpacity = tanOpacity;
                _textures?.Clear();
                _generatedSkin?.Clear();
            }

            byte mosaic = cardFields[CardMosaicOffset];

            if (_bodyTextureSlot != mosaic)
            {
                _bodyTextureSlot = mosaic;

                foreach (Action update in _mosaicUpdates)
                    update();
            }

            string hairTexture = BodyHairName(_prefix, cardFields[OriginalCardFields.PubicShape]);

            Color hairTint = ReadAppearanceColor(cardFields, OriginalCardFields.PubicColor) with
            {
                A = cardFields[OriginalCardFields.PubicOpacity] * PercentReciprocal
            };

            string detailTexture = SkinTextures.Texture("tikubi_00", _height, _prefix == "s00" ? 0 : cardFields[OriginalCardFields.NippleType], cardFields[OriginalCardFields.NippleColor]) ?? "";
            float unclampedDetailOpacity = cardFields[OriginalCardFields.NippleOpacity] * PercentReciprocal;
            float detailOpacity = Mathf.Min(1, unclampedDetailOpacity);
            bool hairChanged = hairTexture != _bodyHairTexture || hairTint != _bodyHairTint;
            bool detailChanged = detailTexture != _bodyDetailTexture || detailOpacity != _bodyDetailOpacity;
            _bodyHairTexture = hairTexture;
            _bodyHairTint = hairTint;
            _bodyDetailTexture = detailTexture;
            _bodyDetailOpacity = detailOpacity;

            if (hairChanged && _bodyHairUpdates is not null)
                foreach (Action update in _bodyHairUpdates)
                    update();

            if (detailChanged && _bodyDetailUpdates is not null)
                foreach (Action update in _bodyDetailUpdates)
                    update();

            ReadOnlySpan<Color> previousColors =
            [
                _skin,
                _hair,
                _glasses,
                _brows,
                _leftEye,
                _rightEye
            ];

            int lipColor = cardFields[OriginalCardFields.LipColor];
            float unclampedLipOpacity = cardFields[OriginalCardFields.LipOpacity] * PercentReciprocal;
            float opacity = Mathf.Clamp(unclampedLipOpacity, 0, 1);

            if (lipColor != _lipColor || opacity != _lipOpacity)
            {
                _lipColor = lipColor;
                _lipOpacity = opacity;

                foreach (Action update in _lipUpdates)
                    update();
            }

            _skin = ReadAppearanceColor(cardFields, OriginalCardFields.SkinColor);
            _hair = ReadAppearanceColor(cardFields, OriginalCardFields.HairColor);
            _glasses = ReadAppearanceColor(cardFields, OriginalCardFields.GlassesColor);
            _brows = ReadAppearanceColor(cardFields, OriginalCardFields.EyebrowColor);
            _leftEye = ReadAppearanceColor(cardFields, OriginalCardFields.LeftEyeColor);
            _rightEye = ReadAppearanceColor(cardFields, OriginalCardFields.RightEyeColor);

            ReadOnlySpan<Color> currentColors =
            [
                _skin,
                _hair,
                _glasses,
                _brows,
                _leftEye,
                _rightEye
            ];

            for (var paletteIndex = 0; paletteIndex < PaletteOffsets.Length; paletteIndex++)
            {
                int offset = PaletteOffsets[paletteIndex];

                if (previousColors[paletteIndex] != currentColors[paletteIndex] || (tanChanged && offset == CardSkinColorOffset))
                    RefreshPaletteChannel(offset, offset == CardSkinColorOffset ? model.GetNodeOrNull<CharacterShadows>("CharacterShadows") : null);
            }
        }

        internal Appearance ForCampusLegs(WardrobeOutfit outfit, bool outdoor)
        {
            // Campus palettes are read-only. Keep the body texture caches and the leg materials' original lighting.
            var legs = (Appearance)MemberwiseClone();
            legs._outdoorShoes = outdoor;
            legs._shoe = outdoor ? outfit.OutdoorShoes : outfit.IndoorShoes;
            legs.StageLighting = false;

            return legs;
        }

        public bool RefreshFootwearMaterials(WardrobeOutfit outfit)
        {
            var changed = false;

            if (_sock != outfit.Socks)
            {
                _sock = outfit.Socks;

                if (_garmentUpdates?.TryGetValue((int)GarmentPart.Socks, out List<Action>? updates) == true)
                {
                    changed = true;

                    foreach (Action update in updates)
                        update();
                }
            }

            int shoe = _outdoorShoes ? outfit.OutdoorShoes : outfit.IndoorShoes;

            if (_shoe != shoe)
            {
                _shoe = shoe;
                GarmentPart part = _outdoorShoes ? GarmentPart.OutdoorShoes : GarmentPart.IndoorShoes;

                if (_garmentUpdates?.TryGetValue((int)part, out List<Action>? updates) == true)
                {
                    changed = true;

                    foreach (Action update in updates)
                        update();
                }
            }

            return changed;
        }

        public void RefreshPart(WardrobeOutfit outfit, int part)
        {
            if (_garmentUpdates is null || !_garmentUpdates.TryGetValue(part, out List<Action>? updates))
                return;

            Color tint = ReadWardrobeColor(outfit.Palette[part]);
            WardrobePattern skirt = (GarmentPart)part == GarmentPart.Skirt ? outfit.SkirtPattern : _skirt;
            WardrobePattern underwear = (GarmentPart)part == GarmentPart.Underwear ? outfit.UnderwearPattern : _underwear;

            if (tint == _outfit[part] && skirt == _skirt && underwear == _underwear)
                return;

            _outfit[part] = tint;
            _skirt = skirt;
            _underwear = underwear;

            foreach (Action update in updates)
                update();
        }

        public Material Material(XxMaterial native, MaterialSource source, MaterialOptions options, bool? initialOutlines = null)
        {
            (Dictionary<string, byte[]> textures, XxSurface surface) = source;
            (bool toon, XxOutline? outline, _, CharacterDrawPass drawPass) = options;
            XxMeshStencil stencil = surface.Stencil;
            bool track = options.Track;

            if (CharacterFaceEffects.IsEffectMaterial(native.Name))
            {
                ImageTexture? effectTexture = null;

                if (textures.TryGetValue(native.Texture, out byte[]? effectBytes))
                {
                    AssetFile? replacement = _overrides?.FindTexture(native.Texture);
                    string name = replacement?.Name ?? native.Texture;
                    byte[] effectTextureBytes = replacement?.Bytes ?? effectBytes;
                    effectTexture = Decode(name, effectTextureBytes);
                }

                Material effect = CharacterFaceEffects.CreateMaterial(native, effectTexture, surface);
                CharacterMaterialPasses.ApplyCharacterPass(effect, stencil, drawPass);

                return effect;
            }

            int separator = native.Name.IndexOf("_M_", StringComparison.Ordinal);
            string part = separator >= 0 ? native.Name[(separator + 3)..] : native.Name;

            if (part is "tikubi_00" or "Kmoza_00")
            {
                bool hair = part == "Kmoza_00";
                string detailTextureName = hair ? _bodyHairTexture : _bodyDetailTexture;
                Color selectedDetailTint = hair ? _bodyHairTint : new Color(1, 1, 1, _bodyDetailOpacity);
                ShaderMaterial detail = BodyDetailMaterial(native, textures, surface, detailTextureName, selectedDetailTint, hair);
                CharacterMaterialPasses.ApplyCharacterPass(detail, stencil, drawPass);

                if (track && TrackPalette)
                {
                    XxSurface properties = surface with
                    {
                        Vertices = [],
                        Indices = []
                    };

                    if (hair)
                        (_bodyHairUpdates ??= []).Add(RefreshBodyDetail);
                    else
                        (_bodyDetailUpdates ??= []).Add(RefreshBodyDetail);

                    void RefreshBodyDetail()
                    {
                        string name = hair ? _bodyHairTexture : _bodyDetailTexture;
                        Color detailTint = hair ? _bodyHairTint : new Color(1, 1, 1, _bodyDetailOpacity);
                        BodyDetailMaterial(native, textures, properties, name, detailTint, hair, detail);

                        OrderedCharacterMesh.InvalidatePasses(detail);
                    }
                }

                return detail;
            }

            string? skinTexture = SkinTextures.Texture(part, part == "kao" ? _faceSlot : _height, 0, 0);

            (string File, Color Tint, Palette Palette) layer = part switch
            {
                _ when skinTexture is not null => (skinTexture, _skin, Palette.Skin),
                // AAU archive rules match the original member name case-sensitively.
                "kami" => ("A00_20_00_00_00.tga", _hair, Palette.Hair),
                "kutibil" => ($"{_prefix}_14_00_00_{_lipColor:D2}.tga", Colors.White, Palette.None),
                "megane_00" when native.Name.StartsWith("AS00_", StringComparison.Ordinal) => ("", _glasses, Palette.None),
                "mayu" => ("", _brows, Palette.None),
                "meL" => ($"{_prefix}_12_00_00_{_iris:D2}.bmp", _leftEye, Palette.Iris),
                "meR" => ($"{_prefix}_12_00_00_{_iris:D2}.bmp", _rightEye, Palette.Iris),
                "mehi" => ($"{_prefix}_13_00_00_{_highlight:D2}.bmp", Colors.White, Palette.None),
                _ => ("", Colors.White, Palette.None)
            };

            AssetFile? external = part switch
            {
                "meL" => ExternalTextures.LeftEye,
                "meR" => ExternalTextures.RightEye,
                "mehi" => ExternalTextures.Highlight,
                _ => null
            };

            // AA2 attaches the generated skin after loading the model's embedded textures.
            using CharacterSkinLiquidTextures.Source? generatedSkin = skinTexture is null ? null : SkinTexture(skinTexture, part);
            ImageTexture? texture = generatedSkin?.Texture;

            if (texture is null)
            {
                AssetFile? meshReplacement = _overrides?.FindTexture(native.Texture);
                texture = meshReplacement is not null ? Decode(meshReplacement.Name, meshReplacement.Bytes) : external is not null ? DecodeResolved(external, layer.Palette, layer.Tint) : layer.File.Length != 0 && skinTexture is null ? ArchiveTexture(MakerTextures, layer.File, layer.Palette, layer.Tint) : null;
            }

            if (part == "Smoza_00" && native.Texture.StartsWith("AS00_03_00_", StringComparison.OrdinalIgnoreCase))
            {
                // AA2Play 0x52D180 uses card+0x469 for this texture family. AAU changes its extension.
                texture = MosaicTexture(_bodyTextureSlot);

                // DEVIATION: original AA2Edit clamps the mosaic value on load (0x4210C0); now missing textures render with slot 0. Reason: preserve saved selections across installations.
                if (texture is null && _bodyTextureSlot != DefaultMosaicSlot)
                    texture = MosaicTexture(DefaultMosaicSlot);
            }

            Color tint = texture is null || part == "mayu" ? layer.Tint : Colors.White;
            int garment = OutfitColor(part);
            bool tights = part == "kp_00" && _sock == OriginalLegSelection.IntegratedSockSelection;
            var generatedGarmentDecal = false;
            var garmentOpacity = 1f;

            if ((GarmentPart)garment == GarmentPart.IndoorShoes && _outdoorShoes)
                garment = (int)GarmentPart.OutdoorShoes;

            Pattern? pattern = _prefix == "a00" && part is "Lo_00" or "sitagi_00" ? ClothingPattern(garment) : null;

            if (pattern is { } patterned)
            {
                // The native HSV pattern pass replaces the entire garment decal.
                texture = patterned.Decal;
                tint = Colors.White;
                generatedGarmentDecal = true;
            }
            else if (garment >= 0)
            {
                tint = _outfit[garment];
                garmentOpacity = tint.A;
                string decal = GarmentDecal(garment, Style, _prefix == "s00" ? null : _sock, _shoe);

                if (decal.Length > 0)
                {
                    var garmentDecalName = $"{_prefix}_{decal}.tga";
                    texture = ArchiveTexture(ClothingTextures, garmentDecalName, Palette.Garment, tint);
                    generatedGarmentDecal = texture is not null;
                }

                if (texture is not null)
                    tint = Colors.White;
            }

            if (texture is null && part != "mayu" && textures.TryGetValue(native.Texture, out byte[]? raw))
            {
                var useEmbedded = true;

                if (garment >= 0)
                {
                    string garmentPrefix = "d" + _prefix;
                    useEmbedded = !native.Texture.StartsWith(garmentPrefix, StringComparison.OrdinalIgnoreCase);
                }

                if (useEmbedded)
                {
                    AssetFile? replacement = _overrides?.FindTexture(native.Texture);
                    string embeddedTextureName = replacement?.Name ?? native.Texture;
                    byte[] embeddedTextureBytes = replacement?.Bytes ?? raw;
                    texture = Decode(embeddedTextureName, embeddedTextureBytes);
                }
            }

            if (texture is not null && layer.Palette == Palette.Skin)
                texture = ApplySkinLiquid(part, generatedSkin is { } generated && generated.Texture == texture ? generated : new CharacterSkinLiquidTextures.Source(texture));

            int surfaceBlend = surface.Flags & SurfaceBlendMask;
            bool materialAlpha = surfaceBlend == SurfaceDefaultBlend && native.Color.A != 1f;
            bool alphaBlend = tights || materialAlpha || surfaceBlend == SurfaceAlphaBlend;
            // AA2 selects alpha testing per submesh, including when opaque and blended draws share a decal.
            float cutoff = surface.AlphaCutoff / (float)byte.MaxValue;

            if (tights && cutoff == 0)
                cutoff = MinimumVisibleTightsOpacity;

            if (generatedGarmentDecal)
                garmentOpacity = 1f;

            if (garment >= 0)
                tint.A = garmentOpacity;

            float textureCutoff = cutoff;

            if (cutoff > 0 && garmentOpacity != 1f)
                textureCutoff = garmentOpacity == 0 ? FullyTransparentCutoff : cutoff / garmentOpacity;

            bool cardShadowReceiver = surface.HasShadowOverride && surface.ShadowReceiver;
            bool additive = part == "mehi" || surfaceBlend == SurfaceAdditiveBlend;
            Material? layered = surfaceBlend is SurfaceAdditiveBlend or SurfaceMultiplyBlend ? ReflectionMaterial(native, surface, texture, textures) : null;
            layered ??= LayeredAdditiveMaterial(native, surface, texture, textures);

            Color albedo = (tint == Colors.White && texture is null ? native.Color : tint) with
            {
                A = native.Color.A * garmentOpacity
            };

            bool useToon = layered is null && toon && part != "kutibil" && (layer.Palette is Palette.Skin or Palette.Hair || garment >= 0 || cardShadowReceiver || native.ToonRamp is { Length: > 0 });
            Material material = layered ?? (useToon ? ToonMaterial(native, source, options, new ToonLayer(texture, tint, tights ? Palette.Tights : layer.Palette, garment, textureCutoff, pattern)) : UnlitMaterial());

            if (!useToon && options.RefreshTarget is null)
                CharacterMaterialPasses.ApplyCharacterPass(material, stencil, drawPass);

            if (options.RefreshTarget is null && StageLighting && material is ShaderMaterial stageMaterial)
                stageMaterial.SetShaderParameter(Uniforms.PoserResponse, PoserResponse(part, layer.Palette, garment));

            if (outline is { } edge && native.Color.A == 1f && (edge.Rate > 0 || edge.Limits.X > 0))
            {
                bool outlinesEnabled = initialOutlines ?? ShowOutlines;
                ShaderMaterial? existing = options.RefreshTarget is null ? null : OrderedCharacterMesh.Outline(material);
                float previousCutoff = existing?.GetShaderParameter(Uniforms.AlphaCutoff).AsSingle() ?? 0;

                // A palette refresh preserves edge geometry and stencil settings. Only solid and masked outlines use different shaders.
                if (existing is not null && previousCutoff == 0 == (textureCutoff == 0))
                {
                    if (textureCutoff > 0)
                        existing.SetShaderParameter(Uniforms.Decal, texture is null ? default(Variant) : texture);

                    if (previousCutoff != textureCutoff)
                        existing.SetShaderParameter(Uniforms.AlphaCutoff, textureCutoff);

                    if (existing.GetShaderParameter(Uniforms.OutlineEnabled).AsBool() != outlinesEnabled)
                        existing.SetShaderParameter(Uniforms.OutlineEnabled, outlinesEnabled);
                }
                else
                {
                    ShaderMaterial pass = CharacterMaterialPasses.CreateToonPass(Shaders.Outline, surface, drawPass, textureCutoff);

                    if (texture is not null && textureCutoff > 0)
                        pass.SetShaderParameter(Uniforms.Decal, texture);

                    pass.SetShaderParameter(Uniforms.AlphaCutoff, textureCutoff);
                    pass.SetShaderParameter(Uniforms.OutlineEnabled, outlinesEnabled);
                    pass.SetShaderParameter(Uniforms.EdgeColor, new Vector4(edge.Color.R, edge.Color.G, edge.Color.B, edge.Color.A));
                    pass.SetShaderParameter(Uniforms.EdgeRate, edge.Rate);
                    pass.SetShaderParameter(Uniforms.EdgeLimits, edge.Limits);
                    OrderedCharacterMesh.SetOutline(material, pass);
                }
            }

            if (track && garment >= 0 && _garmentUpdates is not null)
            {
                if (!_garmentUpdates.TryGetValue(garment, out List<Action>? updates))
                {
                    List<Action> garmentMaterialUpdates = updates = [];
                    _garmentUpdates.Add(garment, garmentMaterialUpdates);
                }

                XxSurface properties = surface with
                {
                    Vertices = [],
                    Indices = []
                };

                updates.Add(() => RefreshMaterial(material, native, new MaterialSource(textures, properties), options));
            }

            if (track && part == "Smoza_00" && _garmentUpdates is not null)
            {
                XxSurface properties = surface with
                {
                    Vertices = [],
                    Indices = []
                };

                _mosaicUpdates.Add(() => RefreshMaterial(material, native, new MaterialSource(textures, properties), options));
            }

            if (track && part == "kutibil" && _garmentUpdates is not null)
            {
                XxSurface properties = surface with
                {
                    Vertices = [],
                    Indices = []
                };

                _lipUpdates.Add(() => RefreshMaterial(material, native, new MaterialSource(textures, properties), options));
            }

            if (track && _garmentUpdates is not null)
            {
                int colorOffset = part switch
                {
                    "body_00" or "ude_00" or "ana_00" or "tume_00" or "kao" => OriginalCardFields.SkinColor,
                    "kami" => OriginalCardFields.HairColor,
                    "megane_00" => OriginalCardFields.GlassesColor,
                    "mayu" => OriginalCardFields.EyebrowColor,
                    "meL" => OriginalCardFields.LeftEyeColor,
                    "meR" => OriginalCardFields.RightEyeColor,
                    "mehi" => OriginalCardFields.EyeHighlight,
                    _ => -1
                };

                if (colorOffset >= 0)
                {
                    if (!_paletteUpdates.TryGetValue(colorOffset, out List<Action<CharacterShadows?>>? updates))
                    {
                        List<Action<CharacterShadows?>> paletteMaterialUpdates = updates = [];
                        _paletteUpdates.Add(colorOffset, paletteMaterialUpdates);
                    }

                    XxSurface properties = surface with
                    {
                        Vertices = [],
                        Indices = []
                    };

                    Action<CharacterShadows?> update = RefreshPaletteMaterial;
                    updates.Add(update);

                    if (!_paletteMaterialUpdates.TryGetValue(material, out List<Action<CharacterShadows?>>? materialUpdates))
                    {
                        materialUpdates = [];
                        _paletteMaterialUpdates.Add(material, materialUpdates);
                    }

                    materialUpdates.Add(update);

                    void RefreshPaletteMaterial(CharacterShadows? shadows)
                    {
                        RefreshMaterial(material, native, new MaterialSource(textures, properties), options);
                        shadows?.RefreshAppearance(material);
                    }
                }
            }

            return material;

            ShaderMaterial UnlitMaterial()
            {
                bool useAlpha = alphaBlend || part == "kutibil";
                bool disableDepth = materialAlpha || (surface.Flags & SurfaceDisableDepthWrites) != 0;

                UnlitDrawMode mode = (additive, useAlpha, disableDepth) switch
                {
                    (true, _, _) => UnlitDrawMode.Additive,
                    (_, true, false) when surfaceBlend == SurfaceAlphaBlend => UnlitDrawMode.AlphaWithDepth,
                    (_, true, _) => UnlitDrawMode.Alpha,
                    (_, _, true) => UnlitDrawMode.OpaqueWithoutDepth,
                    _ => UnlitDrawMode.Opaque
                };

                bool sharp = part is "meL" or "meR" or "mehi" or "meref" || (GarmentPart)garment == GarmentPart.Socks;
                Color color = part == "kutibil" ? new Color(1, 1, 1, _lipOpacity) : albedo;

                if (options.RefreshTarget is { } refreshTarget)
                {
                    refreshTarget.SetShaderParameter(sharp ? Uniforms.SharpDecal : Uniforms.Decal, texture is null ? default(Variant) : texture);
                    refreshTarget.SetShaderParameter(Uniforms.Tint, new Vector4(color.R, color.G, color.B, color.A));

                    return refreshTarget;
                }

                return OrderedUnlitMaterial(native.Name, texture, color, new UnlitOptions(mode, sharp, surface.TwoSided, cutoff));
            }
        }

        private static Vector2 PoserResponse(string part, Palette palette, int garment)
        {
            return part switch
            {
                "mehi" or "meref" or "sirome" => PoserEyes,
                "kao" or "kutibil" or "kuti" or "sita" or "ha" or "mayu" or "Brow" or "mege" or "matugeU" or "matugeS" or "mabuta" => PoserFace,
                "megane_00" => PoserAccessory,
                _ when palette == Palette.Iris => PoserEyes,
                _ when palette == Palette.Hair => PoserHair,
                _ when palette == Palette.Skin => PoserSkin,
                _ when garment >= 0 => PoserFabric,
                _ => PoserAccessory
            };
        }

        private static ShaderMaterial OrderedUnlitMaterial(string name, Texture2D? texture, Color tint, UnlitOptions options)
        {
            Shader shader = options.DrawMode switch
            {
                UnlitDrawMode.Opaque or UnlitDrawMode.AlphaWithDepth => Shaders.Opaque,
                UnlitDrawMode.OpaqueWithoutDepth or UnlitDrawMode.Alpha => Shaders.Alpha,
                UnlitDrawMode.Additive => Shaders.Additive,
                _ => throw new ArgumentOutOfRangeException(nameof(options))
            };

            var material = new ShaderMaterial
            {
                ResourceName = name,
                Shader = shader
            };

            material.SetShaderParameter(Uniforms.UseSharpDecal, options.SharpDecal);

            if (texture is not null)
                material.SetShaderParameter(options.SharpDecal ? Uniforms.SharpDecal : Uniforms.Decal, texture);

            material.SetShaderParameter(Uniforms.Tint, new Vector4(tint.R, tint.G, tint.B, tint.A));
            material.SetShaderParameter(Uniforms.TwoSided, options.TwoSided);
            material.SetShaderParameter(Uniforms.AlphaCutoff, options.AlphaCutoff);
            material.SetShaderParameter(Uniforms.AlphaBlend, options.DrawMode is UnlitDrawMode.Alpha or UnlitDrawMode.AlphaWithDepth or UnlitDrawMode.Additive);

            return material;
        }

        private void RefreshMaterial(Material currentMaterial, XxMaterial native, MaterialSource source, MaterialOptions options)
        {
            Material updated = Material(native, source, options with
            {
                Track = false,
                RefreshTarget = native.SecondaryLayer is null ? currentMaterial as ShaderMaterial : null
            });

            OrderedCharacterMesh.InvalidatePasses(currentMaterial);

            if (ReferenceEquals(updated, currentMaterial))
                return;

            using (updated)
            {
                if (currentMaterial is ShaderMaterial shader && updated is ShaderMaterial replacement)
                    foreach (StringName parameter in GarmentShaderParameters)
                        shader.SetShaderParameter(parameter, replacement.GetShaderParameter(parameter));

                OrderedCharacterMesh.SetOutline(currentMaterial, OrderedCharacterMesh.Outline(updated));
            }
        }

        private ShaderMaterial BodyDetailMaterial(XxMaterial native, Dictionary<string, byte[]> textures, XxSurface surface, string name, Color tint, bool hair, ShaderMaterial? existing = null)
        {
            ImageTexture? texture = ArchiveTexture(MakerTextures, name, Palette.None, Colors.White);

            if (texture is null && textures.TryGetValue(native.Texture, out byte[]? raw))
            {
                AssetFile? replacement = _overrides?.FindTexture(native.Texture);
                string embeddedDetailTextureName = replacement?.Name ?? native.Texture;
                byte[] embeddedDetailTextureBytes = replacement?.Bytes ?? raw;
                texture = Decode(embeddedDetailTextureName, embeddedDetailTextureBytes);
            }

            if (hair)
            {
                ShaderMaterial material = existing ??
                    new ShaderMaterial
                    {
                        ResourceName = native.Name,
                        Shader = Shaders.BodyHair
                    };

                using Variant hairMask = texture is null ? default(Variant) : texture;
                material.SetShaderParameter(Uniforms.HairMask, hairMask);
                material.SetShaderParameter(Uniforms.SharpHairMask, hairMask);

                if (existing is null)
                {
                    material.SetShaderParameter(Uniforms.UseSharpHairMask, (surface.Flags & 0x02) != 0);
                    material.SetShaderParameter(Uniforms.TwoSided, surface.TwoSided);
                }

                var cardTint = new Vector4(tint.R, tint.G, tint.B, tint.A);
                material.SetShaderParameter(Uniforms.CardTint, cardTint);

                return material;
            }

            int detailSize = SkinTextures.AtlasSize("tikubi_00");

            bool resize = texture is not null && detailSize > 0 && (texture.GetWidth() != detailSize || texture.GetHeight() != detailSize);
            // A name alone can also match a fallback. Only use the pixels for this exact archive upload.
            using Image? detailImage = texture is not null && (resize || SkinLiquid is not null) && PredecodedTextures?.BodyTexture(name) is { Format: Image.Format.Rgba8 } decoded && ReferenceEquals(decoded.UploadKey(name)?.Find(), texture) ? decoded.Open() : resize ? texture!.GetImage() : null;

            if (resize && detailImage is not null)
            {
                detailImage.ClearMipmaps();
                detailImage.Resize(detailSize, detailSize);
                detailImage.GenerateMipmaps();
                texture = ImageTexture.CreateFromImage(detailImage);
            }

            if (texture is not null && SkinLiquid is not null)
            {
                texture = ApplySkinLiquid("tikubi_00", new CharacterSkinLiquidTextures.Source(texture, detailImage), tint.A);

                tint = tint with
                {
                    A = 1
                };
            }

            if (existing is not null)
            {
                Color decalTint = texture is null ? Colors.Transparent : tint;
                existing.SetShaderParameter(Uniforms.Decal, texture is null ? default(Variant) : texture);
                existing.SetShaderParameter(Uniforms.Tint, new Vector4(decalTint.R, decalTint.G, decalTint.B, decalTint.A));

                return existing;
            }

            return OrderedUnlitMaterial(native.Name, texture, texture is null ? Colors.Transparent : tint, new UnlitOptions(UnlitDrawMode.Alpha, false, surface.TwoSided, 0f));
        }

        private ImageTexture ApplySkinLiquid(string part, CharacterSkinLiquidTextures.Source source, float opacity = 1)
        {
            if (SkinLiquid is null)
                return source.Texture;

            Color skin = SkinColor(_skin);
            const float minimumShadow = MinimumShadowByte / byte.MaxValue;
            Color shadow = skin.S > ChromaticSaturationThreshold ? Color.FromHsv(skin.H, 1, skin.V) : new Color(minimumShadow, minimumShadow, minimumShadow);

            return SkinLiquid.Texture(part, source, new CharacterSkinLiquidTextures.Treatment(skin, shadow, opacity), PreviousSkinLiquid);
        }

        private ShaderMaterial? ReflectionMaterial(XxMaterial native, XxSurface surface, ImageTexture? mask, Dictionary<string, byte[]> textures)
        {
            if (native.SecondaryLayer is not { Blend: XxTextureBlend.ReverseSubtract, Coordinates: XxTextureCoordinates.CameraNormal or XxTextureCoordinates.CameraReflection } reflection)
                return null;

            ImageTexture? texture = ModelTexture(reflection.Name, textures);
            // AA2 blend mode 2 uses ZERO / INVSRCCOLOR (0x60b27c, 0x5ddbc5).
            bool multiply = (surface.Flags & SurfaceBlendMask) == SurfaceMultiplyBlend;

            var material = new ShaderMaterial
            {
                ResourceName = native.Name,
                Shader = multiply ? Shaders.ReflectionMultiply : Shaders.Reflection
            };

            if (mask is not null)
                material.SetShaderParameter(Uniforms.ReflectionMask, mask);

            if (texture is not null)
                material.SetShaderParameter(Uniforms.ReflectionMap, texture);

            if (reflection.Coordinates == XxTextureCoordinates.CameraNormal)
                material.SetShaderParameter(Uniforms.CameraNormalCoordinates, true);

            material.SetShaderParameter(Uniforms.Diffuse, Rgb(native.Color));
            material.SetShaderParameter(Uniforms.Opacity, native.Color.A);
            material.SetShaderParameter(Uniforms.TwoSided, surface.TwoSided);
            material.SetShaderParameter(Uniforms.AlphaCutoff, surface.AlphaCutoff / (float)byte.MaxValue);

            return material;
        }

        private ShaderMaterial? LayeredAdditiveMaterial(XxMaterial native, XxSurface surface, ImageTexture? texture, Dictionary<string, byte[]> textures)
        {
            if (texture is null || (surface.Flags & SurfaceBlendMask) != SurfaceAdditiveBlend || native.SecondaryLayer is not { Blend: XxTextureBlend.Add, Coordinates: XxTextureCoordinates.CameraNormal } layer)
                return null;

            ImageTexture? secondary = ModelTexture(layer.Name, textures);

            return secondary is null ? null : CharacterPropMaterial.Create(surface, native, texture, secondary);
        }

        private ShaderMaterial ToonMaterial(XxMaterial native, MaterialSource source, in MaterialOptions options, in ToonLayer decal)
        {
            (Dictionary<string, byte[]> textures, XxSurface surface) = source;
            (ImageTexture? texture, Color tint, Palette palette, int garment, float cutoff, Pattern? pattern) = decal;

            Shader shader = (surface.Flags & SurfaceBlendMask) switch
            {
                _ when palette == Palette.Tights => Shaders.TransparentNoDepth,
                SurfaceAdditiveBlend => Shaders.ToonAdditive,
                SurfaceAlphaBlend when (surface.Flags & SurfaceDisableDepthWrites) == 0 => Shaders.Transparent,
                SurfaceAlphaBlend => Shaders.TransparentNoDepth,
                SurfaceDefaultBlend when native.Color.A != 1f => Shaders.TransparentNoDepth,
                _ => Shaders.Toon
            };

            ShaderMaterial material = options.RefreshTarget ?? CharacterMaterialPasses.CreateToonPass(shader, surface, options.DrawPass);

            if (options.RefreshTarget is null)
                material.ResourceName = native.Name;

            if (shader != Shaders.Toon)
                material.SetShaderParameter(Uniforms.Opacity, garment >= 0 ? native.Color.A * tint.A : native.Color.A);

            if (native.SecondaryLayer is { Blend: XxTextureBlend.Add, Coordinates: XxTextureCoordinates.CameraNormal or XxTextureCoordinates.CameraReflection } layer && ModelTexture(layer.Name, textures) is { } reflection)
            {
                material.SetShaderParameter(Uniforms.ReflectionMap, reflection);
                material.SetShaderParameter(Uniforms.UseReflectionMap, true);

                if (layer.Coordinates == XxTextureCoordinates.CameraNormal)
                    material.SetShaderParameter(Uniforms.CameraNormalCoordinates, true);
            }
            else if (native.SecondaryLayer is { Blend: XxTextureBlend.Multiply, Coordinates: XxTextureCoordinates.Uv } multiplier && ModelTexture(multiplier.Name, textures) is { } multiplyTexture)
            {
                // The ordinary AA2 toon pass multiplies this layer into the decal.
                material.SetShaderParameter(Uniforms.MultiplyMap, multiplyTexture);
                material.SetShaderParameter(Uniforms.UseMultiplyMap, true);
            }

            string rampPrefix = _prefix == "s00" ? "ss00" : "aa00";
            ImageTexture? ramp;

            switch (palette)
            {
                case Palette.Skin:
                    if (options.RefreshTarget is null)
                    {
                        material.SetShaderParameter(Uniforms.ShadowTint, new Vector3(100f, 30f, 30f) / byte.MaxValue);
                        material.SetShaderParameter(Uniforms.SkinLighting, true);
                    }

                    ramp = SkinTextures.Ramp(native.Name) is { } rampName ? ArchiveTexture(MakerTextures, rampName, Palette.Ramp, RampFloor(_skin, true)) : null;

                    break;
                case Palette.Hair:
                    Color hairTint = RampFloor(_hair);
                    ramp = ArchiveTexture(MakerTextures, "aa00_20_00_00.bmp", Palette.Ramp, hairTint);

                    break;
                case Palette.None:
                case Palette.Garment:
                case Palette.Iris:
                case Palette.Ramp:
                case Palette.Tights:
                default:
                    ramp = GarmentOrPatternRamp(pattern, garment, rampPrefix);

                    break;
            }

            if (ramp is null && native.ToonRamp is { Length: > 0 } authoredRamp)
                ramp = ModelTexture(authoredRamp, textures);

            if (ramp is not null || options.RefreshTarget is not null)
                material.SetShaderParameter(Uniforms.ToonRamp, ramp is null ? default(Variant) : ramp);

            Color baseColor = tint == Colors.White && texture is null ? native.Color : tint;
            material.SetShaderParameter(Uniforms.BaseColor, Rgb(baseColor));
            bool sharpDecal = pattern is not null || (GarmentPart)garment == GarmentPart.Socks;

            if (texture is not null || options.RefreshTarget is not null)
                material.SetShaderParameter(sharpDecal ? Uniforms.SharpDecal : Uniforms.Decal, texture is null ? default(Variant) : texture);

            material.SetShaderParameter(Uniforms.UseSharpDecal, sharpDecal);

            if (options.RefreshTarget is not null)
            {
                material.SetShaderParameter(sharpDecal ? Uniforms.Decal : Uniforms.SharpDecal, default);
                material.SetShaderParameter(Uniforms.AlphaCutoff, cutoff);

                return material;
            }

            material.SetShaderParameter(Uniforms.Diffuse, Rgb(native.Color));
            material.SetShaderParameter(Uniforms.Ambient, Rgb(native.Ambient));
            material.SetShaderParameter(Uniforms.Emissive, Rgb(native.Emissive));
            material.SetShaderParameter(Uniforms.TwoSided, surface.TwoSided);
            material.SetShaderParameter(Uniforms.AlphaCutoff, cutoff);
            var shadowTint = new Vector4(surface.ShadowColor.R, surface.ShadowColor.G, surface.ShadowColor.B, surface.ShadowColor.A);
            material.SetShaderParameter(Uniforms.NativeShadowTint, shadowTint);
            material.SetShaderParameter(Uniforms.NativeShadowFacing, surface.ShadowFacing);
            material.SetShaderParameter(Uniforms.NativeShadowReceiver, surface.ShadowReceiver);
            material.SetShaderParameter(Uniforms.HasCardShadow, surface.HasShadowOverride);
            // AA2Edit 0x605440 binds the submesh's filter radius for every receiver.
            material.SetShaderParameter(Uniforms.ReceiveFilteredShadow, surface.ShadowReceiver);
            material.SetShaderParameter(Uniforms.FilteredShadowRadius, surface.ShadowBlur);

            if (options.Track)
                ApplyGloss(material, native, surface, textures, palette, options.GlossFrame);

            return material;
        }

        private ImageTexture? GarmentOrPatternRamp(Pattern? pattern, int garment, string rampPrefix)
        {
            if (pattern?.Ramp is { } patternRamp)
                return patternRamp;

            if (GarmentRamp(garment) is { } name)
            {
                var rampName = $"{rampPrefix}_{name}.bmp";
                Color tint = RampFloor(_outfit[garment], cloth: true);

                return ArchiveTexture("jg2p03_00_00", rampName, Palette.Ramp, tint);
            }

            return null;
        }

        private unsafe void ApplyGloss(ShaderMaterial material, XxMaterial native, XxSurface surface, Dictionary<string, byte[]> textures, Palette palette, Transform3D glossFrame)
        {
            if (!surface.Gloss || string.IsNullOrEmpty(native.Gloss))
                return;

            ImageTexture? gloss = _overrides?.FindTexture(native.Gloss) is { } glossReplacement ? DecodeGloss(glossReplacement.Name, glossReplacement.Bytes) : null;
            bool useHairHighlight = gloss is null && native.Gloss.StartsWith("Asp00_20_00_00_00", StringComparison.OrdinalIgnoreCase);
            bool editable = useHairHighlight && _overrides?.HasLiveSliders == true;

            if (useHairHighlight)
                gloss = HairHighlight();

            if (gloss is null || editable)
            {
                ImageTexture? original = textures.TryGetValue(native.Gloss, out byte[]? embedded) ? DecodeGloss(native.Gloss, embedded) : null;

                if (editable)
                    (_hairHighlightMaterials ??= []).Add(material, original);

                gloss ??= original;
            }

            if (gloss is null && !editable)
                return;

            if (gloss is not null)
                BindGlossMap(material, gloss);

            material.SetShaderParameter(Uniforms.GlossColor, Rgb(native.Specular) * native.Color.A);
            material.SetShaderParameter(Uniforms.GlossPower, MathF.Max(native.Power, MinimumGlossPower));

            if (palette == Palette.Hair && surface.SphericalGloss is { DotLimit: not 0 } spherical)
            {
                material.SetShaderParameter(Uniforms.GlossDotMax, spherical.DotLimit);
                var target = new NativeRendering.ProjectionTarget(material.GetInstanceId(), 0, -1, spherical.LocalOffset);
                SubmitHairProjections(new Span<NativeRendering.ProjectionTarget>(ref target), &glossFrame);

                if (_overrides?.HasLiveSliders == true)
                    material.SetMeta(CreatorHairGlossMetadata, true);
            }
            else
            {
                material.SetShaderParameter(Uniforms.GlossMode, (int)ShaderGlossMode.Specular);
            }
        }

        private ImageTexture? DecodeGloss(string name, byte[] pixels)
        {
            ImageTexture? texture = Decode(name, pixels);

            if (StageLighting && texture is not null && BitmapFormat.HasUnusedAlpha(pixels))
                texture.SetMeta(UnusedBitmapAlpha, true);

            return texture;
        }

        private void BindGlossMap(ShaderMaterial material, ImageTexture? texture)
        {
            material.SetShaderParameter(Uniforms.GlossMap, texture is null ? default(Variant) : texture);

            if (StageLighting)
                material.SetShaderParameter(Uniforms.PoserOpaqueGloss, texture?.HasMeta(UnusedBitmapAlpha) == true);
        }

        private ImageTexture? HairHighlight()
        {
            if (!_hairGlossRead)
            {
                _hairGloss = _overrides?.FindHairHighlight() is { } replacement ? DecodeGloss(replacement.Name, replacement.Bytes) : null;
                _hairGlossRead = true;
            }

            return _hairGloss;
        }

        internal void UpdateHairHighlight(string? edited)
        {
            _overrides!.ApplyHairHighlight(edited);
            _hairGlossRead = false;
            _hairGloss = null;

            if (_hairHighlightMaterials is not { Count: > 0 })
                return;

            ImageTexture? highlight = HairHighlight();

            foreach ((ShaderMaterial material, ImageTexture? original) in _hairHighlightMaterials)
                BindGlossMap(material, highlight ?? original);
        }

        internal void BindHairGlossProjection(Material material, CharacterRig rig, XxHairGloss settings)
        {
            if (_overrides?.HasLiveSliders != true || !material.HasMeta(CreatorHairGlossMetadata))
                return;

            int bone = rig.Find(settings.ReferenceFrame);

            if (bone >= 0)
                (_hairGlossProjections ??= []).Add(new NativeRendering.ProjectionTarget(material.GetInstanceId(), rig.Skeleton.Handle, bone, settings.LocalOffset));
        }

        internal unsafe void UpdateHairGlossProjections()
        {
            if (_hairGlossProjections is not { Count: > 0 })
                return;

            int active = SubmitHairProjections(CollectionsMarshal.AsSpan(_hairGlossProjections), null);

            if (active < _hairGlossProjections.Count)
                _hairGlossProjections.RemoveRange(active, _hairGlossProjections.Count - active);
        }

        private static unsafe int SubmitHairProjections(Span<NativeRendering.ProjectionTarget> targets, Transform3D* initial)
        {
            fixed (NativeRendering.ProjectionTarget* first = targets)
            {
                fixed (byte* mode = "gloss_mode"u8, reference = "gloss_reference"u8, center = "gloss_center"u8, up = "gloss_up"u8)
                {
                    var names = new NativeRendering.ProjectionParameters((nint)mode, (nint)reference, (nint)center, (nint)up, MinimumGlossDeterminant, (int)ShaderGlossMode.Specular, (int)ShaderGlossMode.Reflection);

                    return NativeRendering.Runtime->SubmitProjections(first, targets.Length, names, initial);
                }
            }
        }

        private static Vector3 Rgb(Color color) => new(color.R, color.G, color.B);

        private enum ShaderGlossMode
        {
            None = 0,
            Specular = 1,
            Reflection = 2
        }

        private enum UnlitDrawMode
        {
            Opaque,
            OpaqueWithoutDepth,
            Alpha,
            AlphaWithDepth,
            Additive
        }

        private readonly record struct ToonLayer(ImageTexture? Texture, Color Tint, Palette Palette, int Garment, float Cutoff, Pattern? Pattern);

        private readonly record struct UnlitOptions(UnlitDrawMode DrawMode, bool SharpDecal, bool TwoSided, float AlphaCutoff);
    }
}