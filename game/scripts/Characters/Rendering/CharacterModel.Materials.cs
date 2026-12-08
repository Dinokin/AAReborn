using AAReborn.Content.Original;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using AAReborn.Settings;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    internal const string OrderedUnlitShader = "res://game/shaders/character_ordered_unlit.gdshader";
    internal const string OrderedUnlitNoDepthShader = "res://game/shaders/character_ordered_unlit_no_depth.gdshader";
    internal const string OrderedUnlitAdditiveShader = "res://game/shaders/character_ordered_unlit_additive.gdshader";

    private readonly record struct MaterialSource(Dictionary<string, byte[]> Textures, XxSurface Surface);

    private readonly record struct MaterialOptions(bool Toon, XxOutline? Outline, Transform3D GlossFrame, CharacterDrawPass DrawPass)
    {
        internal bool Track { get; init; } = true;
        internal FaceThroughHair FaceHairFeature { get; init; }
    }

    internal static Color ReadAppearanceColor(ReadOnlySpan<byte> card, int offset)
    {
        return ReadAppearanceColor(OriginalCardFields.ReadColor(card, offset));
    }

    internal static Color ReadAppearanceColor(uint packedColor)
    {
        return new Color((packedColor << 8) | byte.MaxValue);
    }

    internal static Color ReadWardrobeColor(uint packedColor)
    {
        return new Color((packedColor << 8) | (packedColor >> 24));
    }

    internal static void ComposeLowSkin(Image image, Color skin, Color tan, float tanStrength)
    {
        Appearance.ComposeLowSkin(image, skin, tan, tanStrength);
    }

    internal static Color LowPaletteShadow(Color tint)
    {
        return Appearance.LowPaletteShadow(tint);
    }

    private sealed class Appearance
    {
        internal bool IncludeStrapOn { get; init; }
        internal HashSet<string>? CreatorTextureNames { get; init; }
        internal List<CreatorModelTargets>? RuleTargets { get; init; }
        private List<(FaceThroughHair Feature, ShaderMaterial Material)>? _faceHairMaterials;
        private List<(FaceThroughHair Feature, OrderedCharacterMesh Mesh)>? _faceHairMeshes;

        internal void TrackFaceHairMaterial(FaceThroughHair feature, ShaderMaterial material)
        {
            (_faceHairMaterials ??= []).Add((feature, material));
        }

        internal void TrackFaceHairMesh(FaceThroughHair feature, OrderedCharacterMesh mesh)
        {
            (_faceHairMeshes ??= []).Add((feature, mesh));
            mesh.Stencil = FaceHairStencil(feature);
        }

        private XxMeshStencil FaceHairStencil(FaceThroughHair feature)
        {
            return ((AppearanceSettings?.VisibleThroughHair ?? FaceThroughHair.None) & feature) != 0 ? XxMeshStencil.FaceHairWriter : default;
        }

        internal void RefreshFaceHairMask(FaceThroughHair changed)
        {
            if (_faceHairMaterials is not null)
            {
                foreach (var (feature, material) in _faceHairMaterials)
                {
                    if ((changed & feature) == 0)
                        continue;

                    var stencil = FaceHairStencil(feature);
                    CharacterStencil.SetFaceHairStencil(material, stencil);
                    if (OrderedCharacterMesh.Outline(material) is { } outline)
                        CharacterStencil.SetFaceHairStencil(outline, stencil);
                }
            }
            if (_faceHairMeshes is not null)
                foreach (var (feature, mesh) in _faceHairMeshes)
                    if ((changed & feature) != 0)
                        mesh.Stencil = FaceHairStencil(feature);
        }

        private static readonly string[] MoleNames = ["hokuroLU", "hokuroRU", "hokuroLS", "hokuroRS"];
        private static readonly string[] HairUniforms = ["hair_mask", "sharp_hair_mask", "use_sharp_hair_mask", "card_tint", "two_sided"];
        private static readonly string[] DecalUniforms = ["decal", "tint"];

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

        private readonly record struct UnlitOptions(UnlitDrawMode DrawMode, bool SharpDecal, bool TwoSided, float AlphaCutoff);

        private const int MaximumPatternId = 999;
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
        private const float ChromaticSaturationThreshold = 0.0001f;
        private const float SaturatedGarmentThreshold = 0.8999f;
        private const float NeutralGarmentShade = 45;
        private const float SaturatedGarmentShade = 80;
        private const float GarmentShadowInputMinimum = 30;
        private const float GarmentShadowRange = 150;
        private const float GarmentShadowInputRange = 120;
        private const float RampInputMinimum = 30;
        private const float RampInputMaximum = 235;
        private const float RampValueMinimum = 100;
        private const float RampValueRange = 135;
        private const float RampInputRange = 205;
        private const float NeutralRampByte = 230;
        private const float RampSaturationBase = 0.05f;
        private const float RampSaturationOffset = 0.01f;
        private const float RampSaturationScale = 3.448276f;
        private const float MinimumShadowByte = 20;
        private const int SkinMaximumHueDegrees = 359;
        private const float SkinMaximumSaturation = 0.3f;
        private const float SkinMinimumValueByte = 100;
        private const int DegreesPerRevolution = 360;
        private const int RgbChannels = 3;
        private const int ByteValues = 256;
        private const int AlphaLookupStride = ByteValues * RgbChannels;
        private const int PaletteLookupLimit = 16;
        private const float TanShadowRed = 140 / 255f;
        private const float TanShadowGreen = 47 / 255f;
        private const int LipShadeFirstColumn = 108;
        private const int LipShadeLastColumn = 148;
        private const float LipShadeBlend = 0.7f;
        private static readonly int[] SockRampSlots = [0, 1, 3, 2, 4];
        private enum Palette
        {
            None = 0,
            Skin = 1,
            Hair = 2,
            Garment = 3,
            Iris = 4,
            Ramp = 5,
            Tights = 6
        }
        private readonly record struct Pattern(ImageTexture Decal, ImageTexture? Ramp);
        private readonly record struct HairGlossProjection(ulong Material, ulong Skeleton, int Bone, XxHairGloss Settings);

        private readonly Dictionary<string, ImageTexture?> _textures = new(StringComparer.OrdinalIgnoreCase);
        internal Appearance? SharedSkin { get; init; }
        internal bool EditSkinDecals { get; init; }
        private SkinDecalPainter? _decalPainter;
        private readonly record struct GeneratedSkin(string Name, Color Tint, ImageTexture Texture);
        private Dictionary<string, GeneratedSkin>? _generatedSkin;
        private readonly Dictionary<string, (AssetFile? AssetSource, Color Tint, ImageTexture? Texture)> _garmentTextures =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, List<Action>>? _garmentUpdates;
        private readonly Color[] _outfit = new Color[WardrobeOutfit.PaletteColorCount];
        private Color _skin;
        private Color _hair;
        private Color _glasses;
        private Color _brows;
        private Color _leftEye;
        private Color _rightEye;
        private string _bodyHairTexture;
        private Color _bodyHairTint;
        private string _bodyDetailTexture;
        private float _bodyDetailOpacity;
        private byte _bodyTextureSlot;
        private readonly string _prefix;
        private readonly int _height;
        private readonly int _faceSlot;
        private readonly OriginalSkinTextures _skinTextures;
        private byte _tanSlot;
        private float _tanOpacity;
        private int _iris;
        private int _highlight;
        private readonly int _slot;
        private int _sock;
        private int _shoe;
        private WardrobePattern _skirt;
        private WardrobePattern _underwear;
        private readonly CardModelOverrides? _overrides;
        private CharacterExternalTextures _externalTextures;
        private readonly bool _outdoorShoes;
        private readonly Dictionary<int, (WardrobePattern Style, Pattern? Texture)> _patterns = new();
        private ImageTexture? _hairGloss;
        private bool _hairGlossRead;
        private Dictionary<ShaderMaterial, ImageTexture?>? _hairHighlightMaterials;
        private readonly List<HairGlossProjection> _hairGlossProjections = [];
        public bool Lipstick
        {
            get;
        }
        public bool KeepLip
        {
            get; set;
        }
        internal OriginalSkinTextures SkinTextures => _skinTextures;
        internal CharacterAppearanceSettings? AppearanceSettings => _overrides?.Appearance;
        internal int Style => _slot;
        internal EncounterOutfit? DisplayOutfit { get; init; }
        internal WardrobeSlot UseCase
        {
            get; set;
        }
        internal CharacterMosaicAnimation? MosaicAnimation
        {
            get; init;
        }
        internal bool KeepHiddenMeshes
        {
            get; init;
        }
        internal bool KeepMouthLiquid
        {
            get; init;
        }
        private sealed record EditableMesh(CharacterMeshPart Part, bool Original, IReadOnlyList<int> HiddenSurfaces);
        private readonly Dictionary<MeshInstance3D, EditableMesh> _editableMeshes = [];
        private StandardMaterial3D? _hiddenSurfaceMaterial;

        internal void RegisterMeshVisibility(
            MeshInstance3D mesh,
            CharacterMeshPart part,
            bool original,
            IReadOnlyList<int> hiddenSurfaces)
        {
            var binding = new EditableMesh(part, original, hiddenSurfaces);
            _editableMeshes.Add(mesh, binding);
            ApplyMeshVisibility(mesh, binding);
        }

        internal void SetOriginalMeshVisibility(MeshInstance3D mesh, bool original)
        {
            if (_editableMeshes.TryGetValue(mesh, out var binding))
            {
                _editableMeshes[mesh] = binding with
                {
                    Original = original
                };
            }
        }

        internal void RefreshMeshVisibility()
        {
            foreach (var (mesh, binding) in _editableMeshes)
            {
                ApplyMeshVisibility(mesh, binding);
            }
        }

        private void ApplyMeshVisibility(MeshInstance3D mesh, EditableMesh binding)
        {
            var rule = AppearanceSettings?.MeshOverride(UseCase, binding.Part);
            if (rule is { } visible)
            {
                CharacterMeshVisibility.SetOverride(mesh, visible);
            }
            else if (mesh.HasMeta("character_mesh_visibility_override"))
            {
                mesh.RemoveMeta("character_mesh_visibility_override");
            }
            mesh.Visible = rule ?? binding.Original;
            foreach (int surface in binding.HiddenSurfaces)
            {
                if (rule == true)
                {
                    mesh.SetSurfaceOverrideMaterial(surface, null);
                }
                else
                {
                    _hiddenSurfaceMaterial ??= new StandardMaterial3D
                    {
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        AlbedoColor = new Color(1, 1, 1, 0)
                    };
                    mesh.SetSurfaceOverrideMaterial(surface, _hiddenSurfaceMaterial);
                }
            }
        }
        internal CharacterSkinLiquidTextures? SkinLiquid
        {
            get; set;
        }
        private int _lipColor;
        private float _lipOpacity;
        public HashSet<string> FaceLayers
        {
            get;
        }

        public Appearance(
            ReadOnlySpan<byte> card,
            WardrobeOutfit outfit,
            bool male,
            int height,
            int slot,
            CardModelOverrides? overrides,
            bool outdoorShoes,
            bool editWardrobe)
        {
            _garmentUpdates = editWardrobe ? [] : null;
            _overrides = overrides;
            _externalTextures = CharacterExternalTextures.Resolve(RosterCard.ReadEyeTexturePaths(card), overrides);
            _outdoorShoes = outdoorShoes;
            _prefix = male ? "s00" : "a00";
            _height = male ? height : 0;
            _faceSlot = card[CardFaceSlotOffset];
            _skinTextures = OriginalSkinTextures.Read(male, overrides);
            _tanSlot = card[OriginalCardFields.TanType];
            _tanOpacity = card[OriginalCardFields.TanOpacity] * PercentReciprocal;
            _slot = slot;
            _sock = outfit.Socks;
            _shoe = outdoorShoes ? outfit.OutdoorShoes : outfit.IndoorShoes;
            _skirt = outfit.SkirtPattern;
            _underwear = outfit.UnderwearPattern;
            _iris = card[OriginalCardFields.EyeTexture];
            _highlight = card[OriginalCardFields.EyeHighlight];
            _skin = ReadAppearanceColor(card, OriginalCardFields.SkinColor);
            FormattableString bodyHairName = $"{_prefix}_02_00_00_{card[OriginalCardFields.PubicShape]:D2}.tga";
            _bodyHairTexture = FormattableString.Invariant(bodyHairName);
            _bodyHairTint = ReadAppearanceColor(card, OriginalCardFields.PubicColor) with
            {
                A = card[OriginalCardFields.PubicOpacity] * PercentReciprocal
            };
            _bodyDetailTexture = _skinTextures.Texture(
                "tikubi_00",
                _height,
                male ? 0 : card[OriginalCardFields.NippleType],
                card[OriginalCardFields.NippleColor]) ?? "";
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
            for (int garmentPartIndex = 0; garmentPartIndex < _outfit.Length; garmentPartIndex++)
            {
                _outfit[garmentPartIndex] = ReadWardrobeColor(outfit.Palette[garmentPartIndex]);
            }
        }

        internal void RefreshFaceLayers(ReadOnlySpan<byte> cardFields)
        {
            FaceLayers.Clear();
            int shape = cardFields[CardIrisShapeOffset];
            int eyelidStyleIndex = _prefix == "s00" ? 0 : cardFields[CardEyelidOffset];
            int upperLash = _prefix == "s00" ? 0 : cardFields[CardUpperLashOffset];
            int lowerLash = _prefix == "s00" ? 0 : cardFields[CardLowerLashOffset];
            FaceLayers.UnionWith([$"meL{shape}", $"meR{shape}", $"mehiL{shape}", $"mehiR{shape}", $"merefL{shape}", $"merefR{shape}", $"mabuta{eyelidStyleIndex}",
                $"matugeU{upperLash}", $"matugeU{upperLash}t", $"matugeS{lowerLash}"]);
            if (_prefix != "s00")
            {
                for (int moleIndex = 0; moleIndex < MoleNames.Length; moleIndex++)
                {
                    if (cardFields[CardMoleOffset + moleIndex] != 0)
                    {
                        FaceLayers.Add(MoleNames[moleIndex]);
                    }
                }
            }
        }

        internal void RefreshEyeTextures(ReadOnlySpan<byte> cardFields)
        {
            var external = CharacterExternalTextures.Resolve(RosterCard.ReadEyeTexturePaths(cardFields), _overrides);
            bool irisChanged = _iris != cardFields[OriginalCardFields.EyeTexture];
            bool highlightChanged = _highlight != cardFields[OriginalCardFields.EyeHighlight];
            bool leftChanged = EyeLayerChanged(_externalTextures.LeftEye, external.LeftEye, irisChanged);
            bool rightChanged = EyeLayerChanged(_externalTextures.RightEye, external.RightEye, irisChanged);
            highlightChanged = EyeLayerChanged(_externalTextures.Highlight, external.Highlight, highlightChanged);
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

        private Dictionary<ShaderMaterial, int>? _hairDyeMaterials;

        internal void RefreshHairDye(CharacterAppearanceSettings? previous)
        {
            if (_hairDyeMaterials is null)
                return;

            foreach (var (shader, part) in _hairDyeMaterials)
            {
                var before = previous?.HairDyes.GetValueOrDefault(part);
                var after = AppearanceSettings?.HairDyes.GetValueOrDefault(part);
                if (ReferenceEquals(before, after))
                    continue;

                if (before is { Stops.Length: > 1 } && after is { Stops.Length: > 1 })
                    shader.SetShaderParameter("hair_dye", HairDyeTexture(after));
                else
                    foreach (var update in _paletteMaterialUpdates[shader])
                        update();
            }
        }

        private void RefreshPaletteChannel(int offset)
        {
            if (_paletteUpdates.TryGetValue(offset, out var updates))
            {
                foreach (var update in updates)
                    update();
            }
        }

        internal static readonly int[] PaletteOffsets = [OriginalCardFields.SkinColor, OriginalCardFields.HairColor, OriginalCardFields.GlassesColor, OriginalCardFields.EyebrowColor, OriginalCardFields.LeftEyeColor, OriginalCardFields.RightEyeColor];
        private readonly Dictionary<int, List<Action>> _paletteUpdates = [];
        private readonly Dictionary<Material, List<Action>> _paletteMaterialUpdates = [];

        internal void ReleasePaletteMaterials(IEnumerable<MeshInstance3D> meshes)
        {
            var highlights = (SharedSkin ?? this)._hairHighlightMaterials;
            foreach (var mesh in meshes)
            {
                for (int surface = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
                {
                    var material = mesh.Mesh.SurfaceGetMaterial(surface);
                    if (material is ShaderMaterial shader)
                    {
                        _hairDyeMaterials?.Remove(shader);
                        highlights?.Remove(shader);
                    }
                    if (!_paletteMaterialUpdates.Remove(material, out var removed))
                    {
                        continue;
                    }
                    foreach (var updates in _paletteUpdates.Values)
                    {
                        updates.RemoveAll(
                            removed.Contains);
                    }
                }
            }
        }
        private readonly List<Action> _lipUpdates = [];
        private readonly List<Action> _mosaicUpdates = [];
        private readonly List<Action> _bodyDetailUpdates = [];

        internal void RefreshSkin()
        {
            _textures.Clear();
            _generatedSkin?.Clear();
            RefreshPaletteChannel(CardSkinColorOffset);
        }

        internal void RefreshSkinDecals(ImmutableArray<SkinDecal> previous, ImmutableArray<SkinDecal> current)
        {
            if (previous != current)
                _decalPainter?.Update(current);
        }

        private SkinDecalPainter? SkinDecals(SkinDecalRegion region)
        {
            if (SharedSkin is not null)
                return SharedSkin.SkinDecals(region);

            var layers = AppearanceSettings?.Decals ?? [];
            if (!EditSkinDecals && !ContainsRegion())
                return null;

            _decalPainter ??= new(_overrides);
            _decalPainter.Update(layers);

            return _decalPainter;

            bool ContainsRegion()
            {
                foreach (var layer in layers)
                    if (layer.Region == region)
                        return true;

                return false;
            }
        }

        public void RefreshPalette(ReadOnlySpan<byte> cardFields, bool tanChanged)
        {
            byte tanSlot = cardFields[OriginalCardFields.TanType];
            float tanOpacity = cardFields[OriginalCardFields.TanOpacity] * PercentReciprocal;
            if (tanChanged || _tanSlot != tanSlot || _tanOpacity != tanOpacity)
            {
                _tanSlot = tanSlot;
                _tanOpacity = tanOpacity;
                RefreshSkin();
            }
            byte mosaic = cardFields[CardMosaicOffset];
            if (_bodyTextureSlot != mosaic)
            {
                _bodyTextureSlot = mosaic;
                foreach (var update in _mosaicUpdates)
                {
                    update();
                }
            }
            string hairTexture = $"{_prefix}_02_00_00_{cardFields[OriginalCardFields.PubicShape]:D2}.tga";
            Color hairTint = ReadAppearanceColor(cardFields, OriginalCardFields.PubicColor) with
            {
                A = cardFields[OriginalCardFields.PubicOpacity] * PercentReciprocal
            };
            string detailTexture = _skinTextures.Texture(
                "tikubi_00",
                _height,
                _prefix == "s00" ? 0 : cardFields[OriginalCardFields.NippleType],
                cardFields[OriginalCardFields.NippleColor]) ?? "";
            float unclampedDetailOpacity = cardFields[OriginalCardFields.NippleOpacity] * PercentReciprocal;
            float detailOpacity = Mathf.Min(1, unclampedDetailOpacity);
            bool detailChanged = hairTexture != _bodyHairTexture || hairTint != _bodyHairTint || detailTexture != _bodyDetailTexture || detailOpacity != _bodyDetailOpacity;
            _bodyHairTexture = hairTexture;
            _bodyHairTint = hairTint;
            _bodyDetailTexture = detailTexture;
            _bodyDetailOpacity = detailOpacity;
            if (detailChanged)
            {
                foreach (var update in _bodyDetailUpdates)
                {
                    update();
                }
            }

            ReadOnlySpan<Color> previousColors = [_skin, _hair, _glasses, _brows, _leftEye, _rightEye];
            int lipColor = cardFields[OriginalCardFields.LipColor];
            float unclampedLipOpacity = cardFields[OriginalCardFields.LipOpacity] * PercentReciprocal;
            float opacity = Mathf.Clamp(unclampedLipOpacity, 0, 1);
            if (lipColor != _lipColor || opacity != _lipOpacity)
            {
                _lipColor = lipColor;
                _lipOpacity = opacity;
                foreach (var update in _lipUpdates)
                {
                    update();
                }
            }
            _skin = ReadAppearanceColor(cardFields, OriginalCardFields.SkinColor);
            _hair = ReadAppearanceColor(cardFields, OriginalCardFields.HairColor);
            _glasses = ReadAppearanceColor(cardFields, OriginalCardFields.GlassesColor);
            _brows = ReadAppearanceColor(cardFields, OriginalCardFields.EyebrowColor);
            _leftEye = ReadAppearanceColor(cardFields, OriginalCardFields.LeftEyeColor);
            _rightEye = ReadAppearanceColor(cardFields, OriginalCardFields.RightEyeColor);
            ReadOnlySpan<Color> currentColors = [_skin, _hair, _glasses, _brows, _leftEye, _rightEye];
            for (int paletteIndex = 0; paletteIndex < PaletteOffsets.Length; paletteIndex++)
                if (previousColors[paletteIndex] != currentColors[paletteIndex])
                    RefreshPaletteChannel(PaletteOffsets[paletteIndex]);
        }

        public void RefreshFootwearMaterials(WardrobeOutfit outfit)
        {
            if (_sock != outfit.Socks)
            {
                _sock = outfit.Socks;
                if (_garmentUpdates?.TryGetValue((int)GarmentPart.Socks, out var updates) == true)
                    foreach (var update in updates)
                        update();
            }
            int shoe = _outdoorShoes ? outfit.OutdoorShoes : outfit.IndoorShoes;
            if (_shoe != shoe)
            {
                _shoe = shoe;
                var part = _outdoorShoes ? GarmentPart.OutdoorShoes : GarmentPart.IndoorShoes;
                if (_garmentUpdates?.TryGetValue((int)part, out var updates) == true)
                    foreach (var update in updates)
                        update();
            }
        }

        public void RefreshPart(WardrobeOutfit outfit, int part)
        {
            if (_garmentUpdates is null || !_garmentUpdates.TryGetValue(part, out var updates))
            {
                return;
            }

            var tint = ReadWardrobeColor(outfit.Palette[part]);
            var skirt = (GarmentPart)part == GarmentPart.Skirt ? outfit.SkirtPattern : _skirt;
            var underwear = (GarmentPart)part == GarmentPart.Underwear ? outfit.UnderwearPattern : _underwear;
            if (tint == _outfit[part] && skirt == _skirt && underwear == _underwear)
            {
                return;
            }

            _outfit[part] = tint;
            _skirt = skirt;
            _underwear = underwear;
            foreach (var update in updates)
            {
                update();
            }
        }

        public Material Material(XxMaterial native, MaterialSource source, MaterialOptions options)
        {
            var (textures, surface) = source;
            var (toon, outline, glossFrame, drawPass) = options;
            var stencil = options.FaceHairFeature == FaceThroughHair.None ? surface.Stencil : FaceHairStencil(options.FaceHairFeature);
            bool track = options.Track;
            var dye = surface.DyePart < 0 ? null : AppearanceSettings?.HairDyes.GetValueOrDefault(surface.DyePart);
            if (CharacterFaceEffects.IsEffectMaterial(native.Name))
            {
                ImageTexture? effectTexture = null;
                if (textures.TryGetValue(native.Texture, out var effectBytes))
                {
                    var replacement = _overrides?.FindTexture(native.Texture);
                    string name = replacement?.Name ?? native.Texture;
                    byte[] effectTextureBytes = replacement?.Bytes ?? effectBytes;
                    effectTexture = Decode(name, effectTextureBytes);
                }

                var effect = CharacterFaceEffects.CreateMaterial(native, effectTexture, surface);
                CharacterStencil.ApplyCharacterPass(effect, stencil, drawPass);

                return effect;
            }
            int separator = native.Name.IndexOf("_M_", StringComparison.Ordinal);
            string part = separator >= 0 ? native.Name[(separator + 3)..] : native.Name;
            if (part is "tikubi_00" or "Kmoza_00")
            {
                bool hair = part == "Kmoza_00";
                string detailTextureName = hair ? _bodyHairTexture : _bodyDetailTexture;
                Color selectedDetailTint = hair ? _bodyHairTint : new Color(
                    1,
                    1,
                    1,
                    _bodyDetailOpacity);
                var detail = BodyDetailMaterial(
                    native,
                    textures,
                    surface,
                    detailTextureName,
                    selectedDetailTint,
                    hair);
                CharacterStencil.ApplyCharacterPass(detail, stencil, drawPass);
                if (track)
                {
                    var properties = surface with
                    {
                        Vertices = [],
                        Indices = []
                    };
                    _bodyDetailUpdates.Add(
                        () =>
                    {
                        string name = hair ? _bodyHairTexture : _bodyDetailTexture;
                        var detailTint = hair ? _bodyHairTint : new Color(
                            1,
                            1,
                            1,
                            _bodyDetailOpacity);
                        using var fresh = BodyDetailMaterial(
                            native,
                            textures,
                            properties,
                            name,
                            detailTint,
                            hair);
                        foreach (string uniform in hair ? HairUniforms : DecalUniforms)
                        {
                            using StringName parameter = uniform;
                            detail.SetShaderParameter(parameter, fresh.GetShaderParameter(parameter));
                        }
                    });
                }

                return detail;
            }
            string? skinTexture = _skinTextures.Texture(
                part,
                part == "kao" ? _faceSlot : _height,
                0,
                0);
            (string File, Color Tint, Palette Palette) layer = part switch
            {
                _ when skinTexture is not null => (skinTexture, _skin, Palette.Skin),
                // AAU archive rules match the original member name case-sensitively.
                "kami" => ("A00_20_00_00_00.tga", HairTint(dye), Palette.Hair),
                "kutibil" => ($"{_prefix}_14_00_00_{_lipColor:D2}.tga", Colors.White, Palette.None),
                "megane_00" when native.Name.StartsWith("AS00_", StringComparison.Ordinal) => ("", _glasses, Palette.None),
                "mayu" => ("", _brows, Palette.None),
                "meL" => ($"{_prefix}_12_00_00_{_iris:D2}.bmp", _leftEye, Palette.Iris),
                "meR" => ($"{_prefix}_12_00_00_{_iris:D2}.bmp", _rightEye, Palette.Iris),
                "mehi" => ($"{_prefix}_13_00_00_{_highlight:D2}.bmp", Colors.White, Palette.None),
                _ => ("", Colors.White, Palette.None),
            };
            AssetFile? external = part switch
            {
                "meL" => _externalTextures.LeftEye,
                "meR" => _externalTextures.RightEye,
                "mehi" => _externalTextures.Highlight,
                _ => null
            };
            // AA2 attaches the generated skin after loading the model's embedded textures.
            ImageTexture? texture = skinTexture is null ? null : SkinTexture(skinTexture, part);
            if (texture is null)
            {
                var meshReplacement = _overrides?.FindTexture(native.Texture);
                texture = meshReplacement is not null
                    ? Decode(meshReplacement.Name, meshReplacement.Bytes)
                    : external is not null
                    ? Decode(external.Name, external.Bytes, layer.Palette, layer.Tint)
                    : layer.File.Length != 0 && skinTexture is null
                    ? ArchiveTexture(MakerTextures, layer.File, layer.Palette, layer.Tint)
                    : null;
            }
            if (part == "Smoza_00" && native.Texture.StartsWith("AS00_03_00_", StringComparison.OrdinalIgnoreCase))
            {
                // AA2Play 0x52D180 uses card+0x469 for this texture family. AAU changes its extension.
                texture = MosaicTexture(_bodyTextureSlot);
                // DEVIATION: original AA2Edit clamps the mosaic value on load (0x4210C0); now missing textures render with slot 0. Reason: preserve saved selections across installations.
                if (texture is null && _bodyTextureSlot != OriginalCardFields.DefaultMosaicSlot)
                    texture = MosaicTexture(OriginalCardFields.DefaultMosaicSlot);
            }
            Color tint = texture is null || part == "mayu" ? layer.Tint : Colors.White;
            int garment = OutfitColor(part);
            bool tights = part == "kp_00" && _sock == OriginalLegSelection.IntegratedSockSelection;
            bool generatedGarmentDecal = false;
            float garmentOpacity = 1f;
            if ((GarmentPart)garment == GarmentPart.IndoorShoes && _outdoorShoes)
            {
                garment = (int)GarmentPart.OutdoorShoes;
            }

            if (garment >= 0)
            {
                tint = _outfit[garment];
                garmentOpacity = tint.A;
                string decal = GarmentDecal(garment);
                if (decal.Length > 0)
                {
                    string garmentDecalName = $"{_prefix}_{decal}.tga";
                    texture = ArchiveTexture(
                        "jg2p03_00_00",
                        garmentDecalName,
                        Palette.Garment,
                        tint);
                    generatedGarmentDecal = texture is not null;
                }

                if (texture is not null)
                {
                    tint = Colors.White;
                }
            }
            var pattern = _prefix == "a00" && part is "Lo_00" or "sitagi_00" ? ClothingPattern(garment) : null;
            if (pattern is { } patterned)
            {
                // The native HSV pattern pass emits an opaque decal.
                texture = patterned.Decal;
                tint = Colors.White;
                generatedGarmentDecal = true;
            }
            if (texture is null && part != "mayu" && textures.TryGetValue(native.Texture, out var raw))
            {
                bool useEmbedded = true;
                if (garment >= 0)
                {
                    string garmentPrefix = "d" + _prefix;
                    useEmbedded = !native.Texture.StartsWith(garmentPrefix, StringComparison.OrdinalIgnoreCase);
                }
                if (useEmbedded)
                {
                    var replacement = _overrides?.FindTexture(native.Texture);
                    string embeddedTextureName = replacement?.Name ?? native.Texture;
                    byte[] embeddedTextureBytes = replacement?.Bytes ?? raw;
                    texture = Decode(embeddedTextureName, embeddedTextureBytes);
                }
            }

            var region = layer.Palette == Palette.Skin ? SkinDecal.RegionForPart(part) : null;
            var skinDecals = texture is not null && region.HasValue ? SkinDecals(region.Value) : null;
            ImageTexture? skinLiquidOverlay = null;
            if (texture is not null && layer.Palette == Palette.Skin)
            {
                if (skinDecals is null)
                    texture = ApplySkinLiquid(part, texture);
                else if (SkinLiquid is not null)
                    skinLiquidOverlay = ApplySkinLiquid(part, texture, overlay: true);
            }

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
            var albedo = (tint == Colors.White && texture is null ? native.Color : tint) with
            {
                A = native.Color.A * garmentOpacity
            };
            Material material = layered ?? (toon && part != "kutibil" && (layer.Palette is Palette.Skin or Palette.Hair || garment >= 0 || cardShadowReceiver || native.ToonRamp is { Length: > 0 })
                ? ToonMaterial(
                    native,
                    texture,
                    tint,
                    tights ? Palette.Tights : layer.Palette,
                    garment,
                    surface,
                    textureCutoff,
                    pattern,
                    textures,
                    glossFrame,
                    track)
                : UnlitMaterial());

            CharacterStencil.ApplyCharacterPass(material, stencil, drawPass);
            if (skinDecals is not null && material is ShaderMaterial skinShader)
            {
                CharacterStencil.EnableSkinDecals(skinShader);
                skinDecals.Bind(skinShader, texture!, region!.Value);
                if (skinLiquidOverlay is not null)
                {
                    skinShader.SetShaderParameter("skin_decal_liquid", skinLiquidOverlay);
                    skinShader.SetShaderParameter("use_skin_decal_liquid", true);
                }
            }
            if (dye is { Stops.Length: > 1 } && material is ShaderMaterial dyed && layered is null)
            {
                dyed.SetShaderParameter("use_hair_dye", true);
                dyed.SetShaderParameter("hair_dye", HairDyeTexture(dye));
            }

            if (outline is { } edge && native.Color.A == 1f && (edge.Rate > 0 || edge.Limits.X > 0))
            {
                var pass = new ShaderMaterial
                {
                    Shader = GD.Load<Shader>("res://game/shaders/character_outline.gdshader")
                };
                if (texture is not null && textureCutoff > 0)
                {
                    pass.SetShaderParameter("decal", texture);
                }

                pass.SetShaderParameter("alpha_cutoff", textureCutoff);
                bool outlinesEnabled = GameSettings.Instance?.GetValue("system", "show_outlines").AsBool() ?? true;
                pass.SetShaderParameter("outline_enabled", outlinesEnabled);
                pass.SetShaderParameter("edge_color", new Vector4(edge.Color.R, edge.Color.G, edge.Color.B, edge.Color.A));
                pass.SetShaderParameter("edge_rate", edge.Rate);
                pass.SetShaderParameter("edge_limits", edge.Limits);
                CharacterStencil.ApplyCharacterPass(pass, stencil, drawPass, outline: true);
                OrderedCharacterMesh.SetOutline(material, pass);
            }
            if (track && garment >= 0 && _garmentUpdates is not null)
            {
                if (!_garmentUpdates.TryGetValue(garment, out var updates))
                {
                    List<Action> garmentMaterialUpdates = updates = [];
                    _garmentUpdates.Add(garment, garmentMaterialUpdates);
                }

                var properties = surface with
                {
                    Vertices = [],
                    Indices = []
                };
                updates.Add(
                    () => RefreshMaterial(
                        material,
                        native,
                        new(textures, properties),
                        options));
            }
            if (track && part == "Smoza_00" && _garmentUpdates is not null)
            {
                var properties = surface with
                {
                    Vertices = [],
                    Indices = []
                };
                _mosaicUpdates.Add(
                    () => RefreshMaterial(
                        material,
                        native,
                        new(textures, properties),
                        options));
            }
            if (track && part == "kutibil" && _garmentUpdates is not null)
            {
                var properties = surface with
                {
                    Vertices = [],
                    Indices = []
                };
                _lipUpdates.Add(
                    () => RefreshMaterial(
                        material,
                        native,
                        new(textures, properties),
                        options));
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
                    if (!_paletteUpdates.TryGetValue(colorOffset, out var updates))
                    {
                        List<Action> paletteMaterialUpdates = updates = [];
                        _paletteUpdates.Add(colorOffset, paletteMaterialUpdates);
                    }

                    var properties = surface with
                    {
                        Vertices = [],
                        Indices = []
                    };
                    Action update = () => RefreshMaterial(
                            material,
                            native,
                            new(textures, properties),
                            options);
                    updates.Add(update);
                    if (!_paletteMaterialUpdates.TryGetValue(material, out var materialUpdates))
                    {
                        materialUpdates = [];
                        _paletteMaterialUpdates.Add(material, materialUpdates);
                    }
                    materialUpdates.Add(update);
                    if (surface.DyePart >= 0 && layered is null && material is ShaderMaterial hairShader)
                        (_hairDyeMaterials ??= [])[hairShader] = surface.DyePart;
                }
            }

            return material;

            ShaderMaterial UnlitMaterial()
            {
                bool useAlpha = alphaBlend || part == "kutibil";
                bool disableDepth = materialAlpha || (surface.Flags & SurfaceDisableDepthWrites) != 0;
                var mode = (additive, useAlpha, disableDepth) switch
                {
                    (true, _, _) => UnlitDrawMode.Additive,
                    (_, true, false) when surfaceBlend == SurfaceAlphaBlend => UnlitDrawMode.AlphaWithDepth,
                    (_, true, _) => UnlitDrawMode.Alpha,
                    (_, _, true) => UnlitDrawMode.OpaqueWithoutDepth,
                    _ => UnlitDrawMode.Opaque
                };
                bool sharp = part is "meL" or "meR" or "mehi" or "meref" || (GarmentPart)garment == GarmentPart.Socks;
                var color = part == "kutibil" ? new Color(1, 1, 1, _lipOpacity) : albedo;

                return OrderedUnlitMaterial(native.Name, texture, color, new(mode, sharp, surface.TwoSided, cutoff));
            }
        }

        private static readonly string[] GarmentShaderParameters =
            ["toon_ramp", "base_color", "sharp_decal", "decal", "use_sharp_decal", "alpha_cutoff", "opacity", "tint"];

        private ImageTexture? MosaicTexture(int slot)
        {
            string stem = FormattableString.Invariant($"AS00_03_00_{slot:D2}");

            return ArchiveTexture(MakerTextures, stem + "_00.tga", Palette.None, Colors.White) ?? StockMosaicTexture(stem);
        }

        private ImageTexture? StockMosaicTexture(string stem)
        {
            return MosaicAnimation?.Select(stem, ReadFrame) ?? ArchiveTexture(MakerTextures, stem + "_00.bmp", Palette.None, Colors.White);

            Image? ReadFrame(int phase)
            {
                string member = FormattableString.Invariant($"{stem}_{phase:D2}.bmp");
                if (ReadTextureFile(MakerTextures, member) is not { } file)
                    return null;

                var image = CharacterTextureFormat.DecodeImage(file);
                image?.FixAlphaEdges();
                image?.GenerateMipmaps();

                return image;
            }
        }

        private static ShaderMaterial OrderedUnlitMaterial(string name, Texture2D? texture, Color tint, UnlitOptions options)
        {
            string shader = options.DrawMode switch
            {
                UnlitDrawMode.Opaque or UnlitDrawMode.AlphaWithDepth => OrderedUnlitShader,
                UnlitDrawMode.OpaqueWithoutDepth or UnlitDrawMode.Alpha => OrderedUnlitNoDepthShader,
                UnlitDrawMode.Additive => OrderedUnlitAdditiveShader,
                _ => throw new ArgumentOutOfRangeException(nameof(options))
            };
            var material = new ShaderMaterial
            {
                ResourceName = name,
                Shader = GD.Load<Shader>(shader)
            };
            material.SetShaderParameter("use_sharp_decal", options.SharpDecal);
            if (texture is not null)
                material.SetShaderParameter(options.SharpDecal ? "sharp_decal" : "decal", texture);

            material.SetShaderParameter("tint", new Vector4(tint.R, tint.G, tint.B, tint.A));
            material.SetShaderParameter("two_sided", options.TwoSided);
            material.SetShaderParameter("alpha_cutoff", options.AlphaCutoff);
            material.SetShaderParameter("alpha_blend", options.DrawMode is UnlitDrawMode.Alpha or UnlitDrawMode.AlphaWithDepth or UnlitDrawMode.Additive);

            return material;
        }

        private void RefreshMaterial(
            Material currentMaterial,
            XxMaterial native,
            MaterialSource source,
            MaterialOptions options)
        {
            using var updated = Material(native, source, options with
            {
                Track = false
            });
            if (currentMaterial is ShaderMaterial shader && updated is ShaderMaterial replacement)
            {
                foreach (StringName parameter in GarmentShaderParameters)
                    shader.SetShaderParameter(parameter, replacement.GetShaderParameter(parameter));
                if (source.Surface.DyePart >= 0)
                {
                    shader.SetShaderParameter("use_hair_dye", replacement.GetShaderParameter("use_hair_dye"));
                    shader.SetShaderParameter("hair_dye", replacement.GetShaderParameter("hair_dye"));
                }
            }
            OrderedCharacterMesh.SetOutline(currentMaterial, OrderedCharacterMesh.Outline(updated));
        }

        private ShaderMaterial BodyDetailMaterial(
            XxMaterial native,
            Dictionary<string, byte[]> textures,
            XxSurface surface,
            string name,
            Color tint,
            bool hair)
        {
            var texture = ArchiveTexture(
                MakerTextures,
                name,
                Palette.None,
                Colors.White);
            if (texture is null && textures.TryGetValue(native.Texture, out var raw))
            {
                var replacement = _overrides?.FindTexture(native.Texture);
                string embeddedDetailTextureName = replacement?.Name ?? native.Texture;
                byte[] embeddedDetailTextureBytes = replacement?.Bytes ?? raw;
                texture = Decode(embeddedDetailTextureName, embeddedDetailTextureBytes);
            }

            if (hair)
            {
                var material = new ShaderMaterial
                {
                    ResourceName = native.Name,
                    Shader = GD.Load<Shader>("res://game/shaders/character_body_hair.gdshader"),
                };
                if (texture is not null)
                {
                    material.SetShaderParameter("hair_mask", texture);
                    material.SetShaderParameter("sharp_hair_mask", texture);
                }
                material.SetShaderParameter("use_sharp_hair_mask", (surface.Flags & 0x02) != 0);
                var cardTint = new Vector4(
                    tint.R,
                    tint.G,
                    tint.B,
                    tint.A);
                material.SetShaderParameter("card_tint", cardTint);
                material.SetShaderParameter("two_sided", surface.TwoSided);

                return material;
            }

            int detailSize = _skinTextures.AtlasSize("tikubi_00");
            if (!hair && texture is not null && detailSize > 0 && (texture.GetWidth() != detailSize || texture.GetHeight() != detailSize))
            {
                using var detailImage = texture.GetImage();
                detailImage.ClearMipmaps();
                detailImage.Resize(detailSize, detailSize, Image.Interpolation.Bilinear);
                detailImage.GenerateMipmaps();
                texture = ImageTexture.CreateFromImage(detailImage);
            }

            if (!hair && texture is not null && SkinLiquid is not null)
            {
                texture = ApplySkinLiquid("tikubi_00", texture, tint.A);
                tint = tint with
                {
                    A = 1
                };
            }

            return OrderedUnlitMaterial(native.Name, texture, texture is null ? Colors.Transparent : tint, new(UnlitDrawMode.Alpha, false, surface.TwoSided, 0f));
        }

        private ImageTexture ApplySkinLiquid(string part, ImageTexture texture, float opacity = 1, bool overlay = false)
        {
            if (SkinLiquid is null)
            {
                return texture;
            }

            var skin = SkinColor(_skin);
            const float minimumShadow = MinimumShadowByte / byte.MaxValue;
            var shadow = skin.S > ChromaticSaturationThreshold ? Color.FromHsv(skin.H, 1, skin.V) : new Color(minimumShadow, minimumShadow, minimumShadow);

            return SkinLiquid.Texture(
                part,
                texture,
                new(skin, shadow, opacity, overlay));
        }

        private ShaderMaterial? ReflectionMaterial(XxMaterial native, XxSurface surface, ImageTexture? mask, Dictionary<string, byte[]> textures)
        {
            if (native.SecondaryLayer is not { Blend: XxTextureBlend.ReverseSubtract, Coordinates: XxTextureCoordinates.CameraNormal or XxTextureCoordinates.CameraReflection } reflection)
                return null;

            var texture = ModelTexture(reflection.Name, textures);
            // AA2 blend mode 2 uses ZERO / INVSRCCOLOR (0x60b27c, 0x5ddbc5).
            bool multiply = (surface.Flags & SurfaceBlendMask) == SurfaceMultiplyBlend;
            var material = new ShaderMaterial
            {
                ResourceName = native.Name,
                Shader = GD.Load<Shader>(multiply ? "res://game/shaders/character_reflection_multiply.gdshader" : "res://game/shaders/character_reflection.gdshader")
            };
            if (mask is not null)
                material.SetShaderParameter("reflection_mask", mask);
            if (texture is not null)
                material.SetShaderParameter("reflection_map", texture);

            if (reflection.Coordinates == XxTextureCoordinates.CameraNormal)
                material.SetShaderParameter("camera_normal_coordinates", true);

            material.SetShaderParameter("diffuse", Rgb(native.Color));
            material.SetShaderParameter("opacity", native.Color.A);
            material.SetShaderParameter("two_sided", surface.TwoSided);
            material.SetShaderParameter("alpha_cutoff", surface.AlphaCutoff / (float)byte.MaxValue);

            return material;
        }

        private ShaderMaterial? LayeredAdditiveMaterial(XxMaterial native, XxSurface surface, ImageTexture? texture, Dictionary<string, byte[]> textures)
        {
            if (texture is null || (surface.Flags & SurfaceBlendMask) != SurfaceAdditiveBlend ||
                native.SecondaryLayer is not { Blend: XxTextureBlend.Add, Coordinates: XxTextureCoordinates.CameraNormal } layer)
                return null;

            var secondary = ModelTexture(layer.Name, textures);

            return secondary is null ? null : EncounterPropMaterial.Create(surface, native, texture, secondary);
        }

        private ImageTexture? ModelTexture(string name, Dictionary<string, byte[]> textures)
        {
            if (_overrides?.FindTexture(name) is { } replacement && Decode(replacement.Name, replacement.Bytes) is { } custom)
                return custom;

            return textures.TryGetValue(name, out var embedded) ? Decode(name, embedded) : null;
        }

        private ShaderMaterial ToonMaterial(
            XxMaterial native,
            ImageTexture? texture,
            Color tint,
            Palette palette,
            int garment,
            XxSurface surface,
            float cutoff,
            Pattern? pattern,
            Dictionary<string, byte[]> textures,
            Transform3D glossFrame,
            bool applyGloss)
        {
            string shaderPath = (surface.Flags & SurfaceBlendMask) switch
            {
                _ when palette == Palette.Tights => CharacterLighting.ToonTransparentNoDepthShader,
                SurfaceAdditiveBlend => CharacterLighting.ToonAdditiveShader,
                SurfaceAlphaBlend when (surface.Flags & SurfaceDisableDepthWrites) == 0 => CharacterLighting.ToonTransparentShader,
                SurfaceAlphaBlend => CharacterLighting.ToonTransparentNoDepthShader,
                SurfaceDefaultBlend when native.Color.A != 1f => CharacterLighting.ToonTransparentNoDepthShader,
                _ => CharacterLighting.ToonShader
            };
            var material = new ShaderMaterial
            {
                ResourceName = native.Name,
                Shader = GD.Load<Shader>(shaderPath),
            };
            if (shaderPath != CharacterLighting.ToonShader)
                material.SetShaderParameter("opacity", garment >= 0 ? native.Color.A * tint.A : native.Color.A);

            if (native.SecondaryLayer is { Blend: XxTextureBlend.Add, Coordinates: XxTextureCoordinates.CameraNormal or XxTextureCoordinates.CameraReflection } layer &&
                ModelTexture(layer.Name, textures) is { } reflection)
            {
                material.SetShaderParameter("reflection_map", reflection);
                material.SetShaderParameter("use_reflection_map", true);
                if (layer.Coordinates == XxTextureCoordinates.CameraNormal)
                    material.SetShaderParameter("camera_normal_coordinates", true);
            }
            else if (native.SecondaryLayer is { Blend: XxTextureBlend.Multiply, Coordinates: XxTextureCoordinates.Uv } multiplier &&
                ModelTexture(multiplier.Name, textures) is { } multiplyTexture)
            {
                // The ordinary AA2 toon pass multiplies this layer into the decal.
                material.SetShaderParameter("multiply_map", multiplyTexture);
                material.SetShaderParameter("use_multiply_map", true);
            }

            var rampPrefix = _prefix == "s00" ? "ss00" : "aa00";
            ImageTexture? ramp;
            switch (palette)
            {
                case Palette.Skin:
                    ramp = SkinRamp(material, native.Name);
                    break;
                case Palette.Hair:
                    var dye = surface.DyePart < 0 ? null : AppearanceSettings?.HairDyes.GetValueOrDefault(surface.DyePart);
                    var hairTint = RampFloor(HairTint(dye));
                    ramp = ArchiveTexture(
                        MakerTextures,
                        "aa00_20_00_00.bmp",
                        Palette.Ramp,
                        hairTint);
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

            if (ramp is not null)
            {
                material.SetShaderParameter("toon_ramp", ramp);
            }

            StringName baseColorParameter = "base_color";
            Color baseColor = tint == Colors.White && texture is null ? native.Color : tint;
            Variant baseColorRgb = Rgb(baseColor);
            material.SetShaderParameter(baseColorParameter, baseColorRgb);
            bool sharpDecal = pattern is not null || (GarmentPart)garment == GarmentPart.Socks;
            if (texture is not null)
            {
                StringName decalParameter = sharpDecal ? "sharp_decal" : "decal";
                material.SetShaderParameter(decalParameter, texture);
            }

            material.SetShaderParameter("use_sharp_decal", sharpDecal);
            StringName diffuseParameter = "diffuse";
            Variant diffuseRgb = Rgb(native.Color);
            material.SetShaderParameter(diffuseParameter, diffuseRgb);
            StringName ambientParameter = "ambient";
            Variant ambientRgb = Rgb(native.Ambient);
            material.SetShaderParameter(ambientParameter, ambientRgb);
            StringName emissiveParameter = "emissive";
            Variant emissiveRgb = Rgb(native.Emissive);
            material.SetShaderParameter(emissiveParameter, emissiveRgb);
            material.SetShaderParameter("two_sided", surface.TwoSided);
            material.SetShaderParameter("alpha_cutoff", cutoff);
            var shadowTint = new Vector4(
                surface.ShadowColor.R,
                surface.ShadowColor.G,
                surface.ShadowColor.B,
                surface.ShadowColor.A);
            material.SetShaderParameter("native_shadow_tint", shadowTint);
            material.SetShaderParameter("native_shadow_facing", surface.ShadowFacing);
            material.SetShaderParameter("native_shadow_receiver", surface.ShadowReceiver);
            material.SetShaderParameter("has_card_shadow", surface.HasShadowOverride);
            // AA2Edit 0x605440 binds the submesh's filter radius for every receiver.
            material.SetShaderParameter("receive_filtered_shadow", surface.ShadowReceiver);
            material.SetShaderParameter("filtered_shadow_radius", surface.ShadowBlur);
            if (applyGloss)
            {
                ApplyGloss(
                    material,
                    native,
                    surface,
                    textures,
                    palette,
                    glossFrame);
            }

            return material;
        }

        private Color HairTint(HairDye? dye)
        {
            return dye is null ? _hair : dye.Stops.Length == 1 ? ReadAppearanceColor(dye.Stops[0].Color) : Colors.White;
        }

        private ImageTexture? SkinRamp(ShaderMaterial material, string materialName)
        {
            var tint = RampFloor(_skin, skin: true);
            var shadowTint = new Vector3(100f, 30f, 30f) / (float)byte.MaxValue;
            material.SetShaderParameter("shadow_tint", shadowTint);
            material.SetShaderParameter("skin_lighting", true);

            return _skinTextures.Ramp(materialName) is { } rampName ? ArchiveTexture(MakerTextures, rampName, Palette.Ramp, tint) : null;
        }

        private ImageTexture? GarmentOrPatternRamp(Pattern? pattern, int garment, string rampPrefix)
        {
            if (pattern?.Ramp is { } patternRamp)
            {
                return patternRamp;
            }
            if (GarmentRamp(garment) is { } name)
            {
                string rampName = $"{rampPrefix}_{name}.bmp";
                var tint = RampFloor(_outfit[garment], cloth: true);

                return ArchiveTexture(
                    "jg2p03_00_00",
                    rampName,
                    Palette.Ramp,
                    tint);
            }

            return null;
        }

        private void ApplyGloss(
            ShaderMaterial material,
            XxMaterial native,
            XxSurface surface,
            Dictionary<string, byte[]> textures,
            Palette palette,
            Transform3D glossFrame)
        {
            if (!surface.Gloss || string.IsNullOrEmpty(native.Gloss))
            {
                return;
            }

            var gloss = _overrides?.FindTexture(native.Gloss) is { } glossReplacement ? Decode(glossReplacement.Name, glossReplacement.Bytes) : null;
            bool useHairHighlight = gloss is null && native.Gloss.StartsWith("Asp00_20_00_00_00", StringComparison.OrdinalIgnoreCase);
            bool editable = useHairHighlight && _overrides?.HasLiveSliders == true;
            var shared = SharedSkin ?? this;
            if (useHairHighlight)
                gloss = shared.HairHighlight();

            if (gloss is null || editable)
            {
                var original = textures.TryGetValue(native.Gloss, out var embedded) ? Decode(native.Gloss, embedded) : null;
                if (editable)
                    (shared._hairHighlightMaterials ??= []).Add(material, original);
                gloss ??= original;
            }

            if (gloss is null && !editable)
                return;

            if (gloss is not null)
                material.SetShaderParameter("gloss_map", gloss);
            material.SetShaderParameter("gloss_mode", (int)ShaderGlossMode.Specular);
            material.SetShaderParameter("gloss_color", Rgb(native.Specular));
            material.SetShaderParameter("gloss_power", MathF.Max(native.Power, MinimumGlossPower));
            material.SetShaderParameter("gloss_opacity", native.Color.A);
            if (palette == Palette.Hair && surface.SphericalGloss is { DotLimit: not 0 } spherical)
            {
                SetHairGlossProjection(material, spherical, glossFrame);
                if (_overrides?.HasLiveSliders == true)
                    material.SetMeta(CreatorHairGlossMetadata, true);
            }
        }

        private ImageTexture? HairHighlight()
        {
            if (!_hairGlossRead)
            {
                _hairGloss = _overrides?.FindHairHighlight() is { } replacement ? Decode(replacement.Name, replacement.Bytes) : null;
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

            var highlight = HairHighlight();
            foreach (var (material, original) in _hairHighlightMaterials)
                material.SetShaderParameter("gloss_map", (highlight ?? original) is { } texture ? texture : default(Variant));
        }

        internal void BindHairGlossProjection(Material material, CharacterRig rig, XxHairGloss settings)
        {
            if (!material.HasMeta(CreatorHairGlossMetadata))
                return;

            int bone = rig.Find(settings.ReferenceFrame);
            if (bone >= 0)
                _hairGlossProjections.Add(new(material.GetInstanceId(), rig.Skeleton.GetInstanceId(), bone, settings));
        }

        internal void UpdateHairGlossProjections()
        {
            for (int index = _hairGlossProjections.Count - 1; index >= 0; index--)
            {
                var projection = _hairGlossProjections[index];
                if (GodotObject.InstanceFromId(projection.Material) is not ShaderMaterial material ||
                    GodotObject.InstanceFromId(projection.Skeleton) is not Skeleton3D skeleton)
                {
                    _hairGlossProjections.RemoveAt(index);
                    continue;
                }

                SetHairGlossProjection(material, projection.Settings, skeleton.GetBoneGlobalPose(projection.Bone));
            }
        }

        private static void SetHairGlossProjection(ShaderMaterial material, XxHairGloss settings, Transform3D frame)
        {
            if (!(MathF.Abs(frame.Basis.Determinant()) > MinimumGlossDeterminant))
            {
                material.SetShaderParameter("gloss_mode", (int)ShaderGlossMode.Specular);
                return;
            }

            // HairHighLight centers its projection on a named XX frame plus a local offset.
            var projection = frame.TranslatedLocal(settings.LocalOffset);
            material.SetShaderParameter("gloss_mode", (int)ShaderGlossMode.Reflection);
            material.SetShaderParameter("gloss_reference", projection.AffineInverse());
            material.SetShaderParameter("gloss_center", projection.Origin);
            material.SetShaderParameter("gloss_up", projection.Basis.Y.Normalized());
            material.SetShaderParameter("gloss_dot_max", settings.DotLimit);
        }

        private string? GarmentRamp(int channel)
        {
            FormattableString name;
            switch (channel)
            {
                case >= (int)GarmentPart.Primary and <= (int)GarmentPart.Quaternary:
                    name = $"40_{_slot:D2}_{channel:D2}";
                    break;
                case (int)GarmentPart.Skirt:
                case (int)GarmentPart.SecondarySkirt:
                    name = $"50_{_slot:D2}_{channel - (int)GarmentPart.Skirt:D2}";
                    break;
                case (int)GarmentPart.Underwear:
                    name = $"80_{_slot:D2}_00";
                    break;
                case (int)GarmentPart.Socks when _prefix == "s00":
                    return "60_00_00";
                case (int)GarmentPart.Socks when _sock is >= 1 and <= MaximumSockSelection:
                    int sockSlot = SockRampSlots[_sock - 1];
                    name = $"60_{sockSlot:D2}_00";
                    break;
                case (int)GarmentPart.IndoorShoes or (int)GarmentPart.OutdoorShoes when _shoe is >= 1 and < ShoeSelectionCount:
                    name = $"70_{_shoe - 1:D2}_{channel - (int)GarmentPart.IndoorShoes:D2}";
                    break;
                default:
                    return null;
            }

            return FormattableString.Invariant(name);
        }

        private static Vector3 Rgb(Color color)
        {
            return new(color.R, color.G, color.B);
        }

        private static Color RampFloor(Color color, bool skin = false, bool cloth = false)
        {
            if (cloth)
            {
                float clothHue = color.H;
                float clothSaturation = color.S;
                float valueByte = color.V * byte.MaxValue;
                float rampBrightness = (RampValueMinimum + (Mathf.Clamp(valueByte, RampInputMinimum, RampInputMaximum) - RampInputMinimum) * RampValueRange / RampInputRange) / byte.MaxValue;

                return Color.FromHsv(clothHue, clothSaturation, rampBrightness);
            }

            if (skin)
                color = SkinColor(color);

            if (color.S <= ChromaticSaturationThreshold)
            {
                const float neutral = NeutralRampByte / byte.MaxValue;

                return new Color(neutral, neutral, neutral);
            }
            float saturation = RampSaturationBase + (color.S - RampSaturationOffset) * RampSaturationScale * RampSaturationBase;

            return Color.FromHsv(color.H, saturation, color.V);
        }

        private string GarmentDecal(int channel)
        {
            FormattableString name;
            switch (channel)
            {
                case <= (int)GarmentPart.Quaternary:
                    name = $"40_00_{_slot:D2}_{channel:D2}";
                    break;
                case (int)GarmentPart.Skirt:
                case (int)GarmentPart.SecondarySkirt:
                    name = $"50_{_slot:D2}_00_{channel - (int)GarmentPart.Skirt:D2}";
                    break;
                case (int)GarmentPart.Underwear:
                    name = $"80_00_{_slot:D2}_00";
                    break;
                case (int)GarmentPart.Socks when _prefix == "s00":
                    return "60_00_00_00";
                case (int)GarmentPart.Socks when _sock is >= 1 and <= MaximumSockSelection:
                    int sockSlot = SockRampSlots[_sock - 1];
                    name = $"60_00_{sockSlot:D2}_00";
                    break;
                case (int)GarmentPart.IndoorShoes or (int)GarmentPart.OutdoorShoes when _shoe is >= 1 and < ShoeSelectionCount:
                    name = $"70_00_{_shoe - 1:D2}_{channel - (int)GarmentPart.IndoorShoes:D2}";
                    break;
                default:
                    return "";
            }

            return FormattableString.Invariant(name);
        }

        private Pattern? ClothingPattern(int garment)
        {
            bool skirt = (GarmentPart)garment == GarmentPart.Skirt;
            var style = skirt ? _skirt : _underwear;
            if (_patterns.TryGetValue(garment, out var cachedPattern) && cachedPattern.Style == style)
            {
                return cachedPattern.Texture;
            }

            Pattern? pattern = null;
            if (style.Id is > 0 and <= MaximumPatternId)
            {
                var decal = style.Id == cachedPattern.Style.Id && style.Hue == cachedPattern.Style.Hue &&
                    style.Lightness == cachedPattern.Style.Lightness ? cachedPattern.Texture?.Decal : null;
                if (decal is null && Assets.Instance.ReadClothingPattern(_slot, style.Id, skirt) is { } file)
                {
                    using var image = CharacterTextureFormat.DecodeImage(file);
                    if (image is not null)
                    {
                        decal = RecolorPattern(
                            image,
                            style.Hue,
                            style.Lightness,
                            ramp: false);
                        decal.ResourceName = $"{(skirt ? "skirt" : "sitagi")}{_slot:D2}/{style.Id:D3}";
                    }
                }
                if (decal is not null)
                {
                    var ramp = style.ShadowHue == cachedPattern.Style.ShadowHue && style.ShadowLightness == cachedPattern.Style.ShadowLightness
                        ? cachedPattern.Texture?.Ramp : null;
                    if (ramp is null && Assets.Instance.ReadMember("jg2p03_00_00", "aa01_01_01_01.tga") is { } template)
                    {
                        using var rampImage = new Image();
                        if (rampImage.LoadTgaFromBuffer(template) == Error.Ok)
                        {
                            ramp = RecolorPattern(
                                rampImage,
                                style.ShadowHue,
                                style.ShadowLightness,
                                ramp: true);
                        }
                    }
                    pattern = new Pattern(decal, ramp);
                }
            }
            _patterns[garment] = (style, pattern);

            return pattern;
        }

        private static ImageTexture RecolorPattern(
            Image image,
            int hue,
            int lightness,
            bool ramp)
        {
            image.Convert(Image.Format.Rgba8);
            var pixels = image.GetData();
            float normalizedLightness = lightness * PercentReciprocal;
            float lightnessOffset = Mathf.Clamp(normalizedLightness, -1, 1);
            // Reuse the hue/lightness transform for repeated colors in the pattern.
            var shades = new Dictionary<uint, uint>();
            for (int pixelByteOffset = 0; pixelByteOffset < pixels.Length; pixelByteOffset += RgbaBytes)
            {
                var pixel = pixels.AsSpan(pixelByteOffset, RgbaBytes);
                uint pixelColorKey = BinaryPrimitives.ReadUInt32LittleEndian(pixel);
                if (!ramp)
                {
                    pixelColorKey &= 0xffffff;
                }

                if (!shades.TryGetValue(pixelColorKey, out uint shade))
                {
                    var sourceColor = Color.Color8(pixel[0], pixel[1], pixel[2]);
                    float hueByte = sourceColor.H * DegreesPerRevolution + 0.5f;
                    float shiftedHueDegrees = MathF.Floor(hueByte) + hue;
                    float degrees = Mathf.PosMod(shiftedHueDegrees, DegreesPerRevolution);
                    float normalizedHue = degrees / DegreesPerRevolution;
                    var color = Color.FromHsv(normalizedHue, sourceColor.S, sourceColor.V);
                    float shift = ramp ? lightnessOffset * pixel[3] / 255f : lightnessOffset;
                    shade = 0xff000000 | ((uint)Lighten(color.B, shift) << 16) |
                        ((uint)Lighten(color.G, shift) << 8) | Lighten(color.R, shift);
                    shades.Add(pixelColorKey, shade);
                }
                BinaryPrimitives.WriteUInt32LittleEndian(pixel, shade);
            }
            int imageWidth = image.GetWidth();
            int imageHeight = image.GetHeight();
            image.SetData(
                imageWidth,
                imageHeight,
                false,
                Image.Format.Rgba8,
                pixels);

            return ImageTexture.CreateFromImage(image);

            static byte Lighten(float channel, float shift)
            {
                float roundableChannelByte = channel * 255 + 0.5f;
                float channelByte = MathF.Floor(roundableChannelByte);

                float shifted = channelByte + (shift >= 0 ? byte.MaxValue - channelByte : channelByte) * shift + 0.5f;
                float rounded = MathF.Floor(shifted);

                return (byte)Mathf.Clamp(rounded, 0, byte.MaxValue);
            }
        }

        private ImageTexture? ArchiveTexture(
            string pack,
            string name,
            Palette palette,
            Color tint)
        {
            if (_garmentUpdates is not null && palette != Palette.None)
            {
                string mutableKey = $"{pack}/{name}/{palette}";
                bool hasCachedTexture = _garmentTextures.TryGetValue(mutableKey, out var cached);
                if (hasCachedTexture && cached.Tint == tint)
                    return cached.Texture;

                var textureAsset = hasCachedTexture ? cached.AssetSource : ReadTextureFile(pack, name);
                var tintedTexture = textureAsset is null ? null : Decode(
                    textureAsset.Name,
                    textureAsset.Bytes,
                    palette,
                    tint);
                if (tintedTexture is not null)
                {
                    tintedTexture.ResourceName = name;
                }

                _garmentTextures[mutableKey] = (textureAsset, tint, tintedTexture);

                return tintedTexture;
            }
            string textureCacheKey = $"{pack}/{name}/{(int)palette}/{tint.ToHtml()}";
            if (!_textures.TryGetValue(textureCacheKey, out var texture))
            {
                var file = ReadTextureFile(pack, name);
                texture = file is null ? null : Decode(
                    file.Name,
                    file.Bytes,
                    palette,
                    tint);
                if (texture is not null)
                {
                    texture.ResourceName = name;
                }

                _textures.Add(textureCacheKey, texture);
            }

            return texture;
        }

        private AssetFile? ReadTextureFile(string pack, string name)
        {
            return _overrides?.FindTexture(name) ?? ReadArchiveTextureFile(pack, name);
        }

        private AssetFile? ReadArchiveTextureFile(string pack, string name)
        {
            byte[]? textureBytes;
            if (_overrides is not null)
            {
                var file = _overrides.ReadArchive(pack, name, optional: true);
                if (file is not null)
                    return file;

                var resolved = _overrides.ResolveArchive(pack, name);
                if (!resolved.Pack.Equals(pack, StringComparison.OrdinalIgnoreCase) || !resolved.Member.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    if (resolved.Pack.Length != 0 && resolved.Member.Length != 0)
                        Assets.Instance.ReportMissingAsset(resolved.Member, resolved.Pack);

                    return null;
                }

                textureBytes = null;
            }
            else
            {
                textureBytes = Assets.Instance.ReadGlobalTexture(name) ?? Assets.Instance.ReadMember(pack, name, optional: true);
            }
            textureBytes ??= pack == "jg2p03_00_00" ? Assets.Instance.ReadRegisteredMember("jg2p03_", name, optional: true) : null;
            if (textureBytes is null && pack == MakerTextures && (name.Contains("_14_00_00_", StringComparison.Ordinal) || name.Contains("_12_00_00_", StringComparison.Ordinal)))
                textureBytes = Assets.Instance.ReadRegisteredMember("jg2e03_", name, optional: true);

            if (textureBytes is null)
                Assets.Instance.ReportMissingAsset(name, pack);

            return textureBytes is null ? null : new AssetFile(name, textureBytes);
        }

        private ImageTexture? SkinTexture(string name, string part)
        {
            if (SharedSkin is not null)
                return SharedSkin.SkinTexture(name, part);

            _generatedSkin ??= new(StringComparer.OrdinalIgnoreCase);
            if (_generatedSkin.TryGetValue(part, out var cached) && cached.Tint == _skin && name.Equals(cached.Name, StringComparison.OrdinalIgnoreCase))
                return cached.Texture;

            var file = ReadArchiveTextureFile(MakerTextures, name);
            using var image = file is null ? null : CharacterTextureFormat.DecodeImage(file);
            if (image is null)
                return null;

            // AA2Unlimited hirestex.lua uses the source dimensions for the generated skin.
            image.ClearMipmaps();

            string? tanName = _skinTextures.Tan(part, _tanSlot);
            var tanFile = tanName is null ? null : ReadArchiveTextureFile(MakerTextures, tanName);
            using var mask = tanFile is null ? null : CharacterTextureFormat.DecodeImage(tanFile);
            if (mask is null)
            {
                ComposeUnmaskedSkin(image, _skin);
            }
            else if (_tanOpacity == 0)
            {
                Compose(image, Palette.Skin, _skin);
            }
            else
            {
                uint tanColor = _overrides?.CustomTanColor ?? CardModelOverrides.DefaultTanColor;
                var tan = ReadAppearanceColor(tanColor);
                ComposeTan(image, mask, tan);
            }
            if (name.Equals("s00_10_00_00_00.tga", StringComparison.OrdinalIgnoreCase) && Convert.ToHexString(MD5.HashData(file!.Bytes)) == "35DFF3399BA3995947206931D1D76053")
                SoftenLowerLipShade(image);

            image.FixAlphaEdges();
            image.GenerateMipmaps();
            var texture = ImageTexture.CreateFromImage(image);
            texture.ResourceName = name;
            _generatedSkin[part] = new(name, _skin, texture);

            return texture;
        }

        private static void ComposeUnmaskedSkin(Image image, Color skin)
        {
            image.Convert(Image.Format.Rgba8);
            skin = SkinColor(skin);
            var pixels = image.GetData();
            for (int pixel = 0; pixel < pixels.Length; pixel += RgbaBytes)
            {
                for (int channel = 0; channel < RgbChannels; channel++)
                {
                    float screenedChannel = 1 - (1 - pixels[pixel + channel] / (float)byte.MaxValue) * (1 - skin[channel]);
                    pixels[pixel + channel] = (byte)Mathf.RoundToInt(screenedChannel * byte.MaxValue);
                }
                pixels[pixel + 3] = byte.MaxValue;
            }
            int width = image.GetWidth();
            int height = image.GetHeight();
            image.SetData(
                width,
                height,
                false,
                Image.Format.Rgba8,
                pixels);
        }

        private void ComposeTan(Image image, Image mask, Color tan)
        {
            var skin = SkinColor(_skin);
            const float minimumShadow = MinimumShadowByte / byte.MaxValue;
            var shadow = skin.S > ChromaticSaturationThreshold ? Color.FromHsv(skin.H, 1, skin.V) : new Color(minimumShadow, minimumShadow, minimumShadow);
            ComposeSkin(
                image,
                mask,
                skin,
                shadow,
                tan,
                _tanOpacity);
        }

        internal static void ComposeLowSkin(Image image, Color skin, Color tan, float tanStrength)
        {
            ComposeSkin(image, null, skin, LowPaletteShadow(skin), tan, tanStrength);
        }

        internal static Color LowPaletteShadow(Color tint)
        {
            float shadowBrightnessByte;
            if (tint.S <= ChromaticSaturationThreshold)
            {
                shadowBrightnessByte = NeutralGarmentShade;
            }
            else if (tint.S >= SaturatedGarmentThreshold)
            {
                shadowBrightnessByte = SaturatedGarmentShade;
            }
            else
            {
                float shade = (tint.V * byte.MaxValue - GarmentShadowInputMinimum) / GarmentShadowInputRange * GarmentShadowRange;
                shadowBrightnessByte = Mathf.Clamp((int)shade, 0, GarmentShadowRange);
            }

            return Color.FromHsv(tint.H, tint.S, shadowBrightnessByte / byte.MaxValue);
        }

        private static void ComposeSkin(
            Image image,
            Image? mask,
            Color skin,
            Color shadow,
            Color tan,
            float opacity)
        {
            image.ClearMipmaps();
            image.Convert(Image.Format.Rgba8);
            int width = image.GetWidth();
            int height = image.GetHeight();
            if (mask is not null)
            {
                mask.ClearMipmaps();
                mask.Convert(Image.Format.Rgba8);
                if (mask.GetWidth() != width || mask.GetHeight() != height)
                    mask.Resize(width, height, Image.Interpolation.Bilinear);
            }

            var tanShadow = new Color(TanShadowRed, TanShadowGreen, 0);
            var skinLookup = PaletteLookup(Palette.Skin, skin, shadow);
            var tanLookup = PaletteLookup(Palette.Skin, tan, tanShadow);
            var pixels = image.GetData();
            var masks = mask?.GetData();
            for (int pixel = 0; pixel < pixels.Length; pixel += RgbaBytes)
            {
                int alpha = pixels[pixel + 3] * AlphaLookupStride;
                float strength = (masks is null ? 1 : masks[pixel] / (float)byte.MaxValue) * opacity;
                for (int channel = 0; channel < RgbChannels; channel++)
                {
                    int lookupIndex = alpha + pixels[pixel + channel] * RgbChannels + channel;
                    float blendedChannelByte = Mathf.Lerp(skinLookup[lookupIndex], tanLookup[lookupIndex], strength);
                    pixels[pixel + channel] = (byte)Mathf.Clamp(Mathf.RoundToInt(blendedChannelByte), 0, byte.MaxValue);
                }
                pixels[pixel + 3] = byte.MaxValue;
            }
            image.SetData(
                width,
                height,
                false,
                Image.Format.Rgba8,
                pixels);
        }

        internal PreparedTextures? PredecodedTextures { get; init; }

        private ImageTexture? Decode(
            string name,
            byte[] textureBytes,
            Palette palette = Palette.None,
            Color tint = default)
        {
            using var prepared = palette == Palette.None ? PredecodedTextures?.Open(name, textureBytes) : null;
            if (prepared is not null)
                return ImageTexture.CreateFromImage(prepared);

            var file = new AssetFile(name, textureBytes);
            using var image = CharacterTextureFormat.DecodeImage(file);
            if (image is null)
                return null;

            if (palette != Palette.None)
            {
                Compose(image, palette, tint);
            }

            if (palette == Palette.Skin && name == "s00_10_00_00_00.tga")
            {
                byte[] checksum = MD5.HashData(textureBytes);
                if (Convert.ToHexString(checksum) == "35DFF3399BA3995947206931D1D76053")
                {
                    SoftenLowerLipShade(image);
                }
            }

            image.FixAlphaEdges();
            image.GenerateMipmaps();

            return ImageTexture.CreateFromImage(image);
        }

        private static void SoftenLowerLipShade(Image image)
        {
            // The stock 256px male atlas has a dark band below the mouth seam at rows 206–213.
            // Blend toward the skin above and below it so the seam and card skin color stay intact.
            const int skinAbove = 205;
            const int skinBelow = 214;
            for (int pixelX = LipShadeFirstColumn; pixelX < LipShadeLastColumn; pixelX++)
            {
                var above = image.GetPixel(pixelX, skinAbove);
                var below = image.GetPixel(pixelX, skinBelow);
                for (int pixelY = skinAbove + 1; pixelY < skinBelow; pixelY++)
                {
                    float verticalBlendWeight = (pixelY - skinAbove) / (float)(skinBelow - skinAbove);
                    var skin = above.Lerp(below, verticalBlendWeight);
                    Color softenedPixelColor = image.GetPixel(pixelX, pixelY).Lerp(skin, LipShadeBlend);
                    image.SetPixel(pixelX, pixelY, softenedPixelColor);
                }
            }
        }

        private static void Compose(Image image, Palette palette, Color color)
        {
            // The native skin, hair and clothing maps encode details over a palette color.
            image.ClearMipmaps();
            image.Convert(Image.Format.Rgba8);
            var pixels = image.GetData();
            if (palette == Palette.Skin)
            {
                color = SkinColor(color);
            }

            const float minimumShadow = MinimumShadowByte / byte.MaxValue;
            var shadow = color.S > ChromaticSaturationThreshold ? Color.FromHsv(color.H, 1, color.V) : new Color(minimumShadow, minimumShadow, minimumShadow);
            if (palette == Palette.Garment)
            {
                float shadowBrightnessByte;
                if (color.S <= ChromaticSaturationThreshold)
                {
                    shadowBrightnessByte = NeutralGarmentShade;
                }
                else if (color.S >= SaturatedGarmentThreshold)
                {
                    shadowBrightnessByte = SaturatedGarmentShade;
                }
                else
                {
                    float shade = (color.V * byte.MaxValue - GarmentShadowInputMinimum) * GarmentShadowRange / GarmentShadowInputRange;
                    shadowBrightnessByte = Mathf.Clamp(shade, 0, GarmentShadowRange);
                }
                float shadowHue = color.H;
                float shadowSaturation = color.S;
                float shadowBrightness = shadowBrightnessByte / 255;
                shadow = Color.FromHsv(shadowHue, shadowSaturation, shadowBrightness);
                // Alpha encodes shade coverage. Calculate its palette contribution once per channel.
                Span<byte> tint = stackalloc byte[ByteValues * RgbChannels];
                for (int alpha = 0; alpha < ByteValues; alpha++)
                {
                    float coverage = 1 - alpha / 255f;
                    for (int channel = 0; channel < RgbChannels; channel++)
                    {
                        float shade = color[channel] - (1 - shadow[channel]) * coverage;
                        float tintByte = Mathf.Clamp(shade, 0, 1) * byte.MaxValue;
                        tint[alpha * RgbChannels + channel] = (byte)Mathf.RoundToInt(tintByte);
                    }
                }
                byte opacity = (byte)color.A8;
                for (int pixelByteOffset = 0; pixelByteOffset < pixels.Length; pixelByteOffset += RgbaBytes)
                {
                    int tintLookupOffset = pixels[pixelByteOffset + 3] * 3;
                    int red = pixels[pixelByteOffset] + tint[tintLookupOffset];
                    pixels[pixelByteOffset] = (byte)Math.Min(byte.MaxValue, red);
                    int green = pixels[pixelByteOffset + 1] + tint[tintLookupOffset + 1];
                    pixels[pixelByteOffset + 1] = (byte)Math.Min(byte.MaxValue, green);
                    int blue = pixels[pixelByteOffset + 2] + tint[tintLookupOffset + 2];
                    pixels[pixelByteOffset + 2] = (byte)Math.Min(byte.MaxValue, blue);
                    pixels[pixelByteOffset + 3] = opacity;
                }
                int garmentImageWidth = image.GetWidth();
                int garmentImageHeight = image.GetHeight();
                image.SetData(
                    garmentImageWidth,
                    garmentImageHeight,
                    false,
                    Image.Format.Rgba8,
                    pixels);

                return;
            }
            // The same detail/coverage bytes recur across large atlases. Evaluate the
            // exact native palette equation once for each byte pair, not for every pixel.
            var lookup = PaletteLookup(palette, color, shadow);
            for (int pixelByteOffset = 0; pixelByteOffset < pixels.Length; pixelByteOffset += RgbaBytes)
            {
                int alpha = pixels[pixelByteOffset + 3] * 768;
                pixels[pixelByteOffset] = lookup[alpha + pixels[pixelByteOffset] * 3];
                pixels[pixelByteOffset + 1] = lookup[alpha + pixels[pixelByteOffset + 1] * 3 + 1];
                pixels[pixelByteOffset + 2] = lookup[alpha + pixels[pixelByteOffset + 2] * 3 + 2];
                pixels[pixelByteOffset + 3] = 255;
            }
            int paletteImageWidth = image.GetWidth();
            int paletteImageHeight = image.GetHeight();
            image.SetData(
                paletteImageWidth,
                paletteImageHeight,
                false,
                Image.Format.Rgba8,
                pixels);
        }

        private readonly record struct PaletteKey(Palette Palette, Color Color, Color Shadow);
        [ThreadStatic]
        private static Dictionary<PaletteKey, byte[]>? _paletteLookups;
        [ThreadStatic]
        private static Queue<PaletteKey>? _paletteLookupOrder;
        private static Dictionary<PaletteKey, byte[]> PaletteLookups => _paletteLookups ??= [];
        private static Queue<PaletteKey> PaletteLookupOrder => _paletteLookupOrder ??= [];

        private static byte[] PaletteLookup(Palette palette, Color color, Color shadow)
        {
            var paletteCacheKey = new PaletteKey(palette, color, shadow);
            if (PaletteLookups.TryGetValue(paletteCacheKey, out var cached))
            {
                return cached;
            }

            var channelLookup = new byte[ByteValues * ByteValues * RgbChannels];
            for (int alpha = 0; alpha < ByteValues; alpha++)
            {
                for (int channel = 0; channel < RgbChannels; channel++)
                {
                    float baseChannel = color[channel];
                    float unclampedTintChannel = baseChannel - (1 - shadow[channel]) * (1 - alpha / 255f);
                    float tinted = Mathf.Clamp(unclampedTintChannel, 0, 1);
                    for (int detailByte = 0; detailByte < ByteValues; detailByte++)
                    {
                        float detail = detailByte / 255f;
                        float composedChannel = palette switch
                        {
                            Palette.Iris => detail * baseChannel,
                            Palette.Ramp => Mathf.Lerp(baseChannel, 1, detail),
                            Palette.Skin => Mathf.Lerp(detail, tinted, baseChannel),
                            Palette.None or Palette.Hair or Palette.Garment => detail + tinted,
                            _ => detail + tinted,
                        };
                        float valueByte = Mathf.Clamp(composedChannel, 0, 1) * byte.MaxValue;
                        channelLookup[alpha * AlphaLookupStride + detailByte * RgbChannels + channel] = (byte)Mathf.RoundToInt(valueByte);
                    }
                }
            }

            PaletteLookups[paletteCacheKey] = channelLookup;
            PaletteLookupOrder.Enqueue(paletteCacheKey);
            while (PaletteLookupOrder.Count > PaletteLookupLimit)
            {
                var oldest = PaletteLookupOrder.Dequeue();
                PaletteLookups.Remove(oldest);
            }

            return channelLookup;
        }

        private static Color SkinColor(Color color)
        {
            // AA2Unlimited unlocks.lua raises the AA2Edit and AA2Play skin hue limit to 359 degrees.
            int skinHueDegrees = Mathf.Min(Mathf.PosMod(Mathf.RoundToInt(color.H * DegreesPerRevolution), DegreesPerRevolution), SkinMaximumHueDegrees);
            float skinSaturation = Mathf.Min(color.S, SkinMaximumSaturation);
            float skinBrightness = Mathf.Max(color.V, SkinMinimumValueByte / byte.MaxValue);

            return Color.FromHsv(skinHueDegrees / (float)DegreesPerRevolution, skinSaturation, skinBrightness);
        }

    }

    internal static int OutfitColor(string name)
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
            _ => (int)GarmentPart.None,
        };
    }
}
