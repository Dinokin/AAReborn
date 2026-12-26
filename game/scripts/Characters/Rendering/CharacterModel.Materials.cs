using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    internal const string OrderedUnlitShader = "res://game/shaders/characters/character_ordered_unlit.gdshader";
    internal const string OrderedUnlitNoDepthShader = "res://game/shaders/characters/character_ordered_unlit_no_depth.gdshader";
    internal const string OrderedUnlitAdditiveShader = "res://game/shaders/characters/character_ordered_unlit_additive.gdshader";

    internal static Color ReadAppearanceColor(ReadOnlySpan<byte> card, int offset) => ReadAppearanceColor(OriginalCardFields.ReadColor(card, offset));

    internal static Color ReadAppearanceColor(uint packedColor) => new((packedColor << 8) | byte.MaxValue);

    internal static Color ReadWardrobeColor(uint packedColor) => new((packedColor << 8) | (packedColor >> 24));

    internal static void ComposeLowSkin(Image image, Color skin, Color tan, float tanStrength)
    {
        Appearance.ComposeLowSkin(image, skin, tan, tanStrength);
    }

    internal static Color LowPaletteShadow(Color tint) => Appearance.LowPaletteShadow(tint);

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

    private static string BodyHairName(string prefix, byte shape) => FormattableString.Invariant($"{prefix}_02_00_00_{shape:D2}.tga");

    private static string MosaicStem(int slot) => FormattableString.Invariant($"AS00_03_00_{slot:D2}");

    internal static class Shaders
    {
        internal static readonly Shader Opaque = GD.Load<Shader>(OrderedUnlitShader);
        internal static readonly Shader Alpha = GD.Load<Shader>(OrderedUnlitNoDepthShader);
        internal static readonly Shader Additive = GD.Load<Shader>(OrderedUnlitAdditiveShader);
        internal static readonly Shader Toon = GD.Load<Shader>(CharacterLighting.ToonShader);
        internal static readonly Shader Transparent = GD.Load<Shader>(CharacterLighting.ToonTransparentShader);
        internal static readonly Shader TransparentNoDepth = GD.Load<Shader>(CharacterLighting.ToonTransparentNoDepthShader);
        internal static readonly Shader ToonAdditive = GD.Load<Shader>(CharacterLighting.ToonAdditiveShader);
        internal static readonly Shader Outline = GD.Load<Shader>("res://game/shaders/characters/character_outline.gdshader");
        internal static readonly Shader BodyHair = GD.Load<Shader>("res://game/shaders/characters/character_body_hair.gdshader");
        internal static readonly Shader Reflection = GD.Load<Shader>("res://game/shaders/characters/character_reflection.gdshader");
        internal static readonly Shader ReflectionMultiply = GD.Load<Shader>("res://game/shaders/characters/character_reflection_multiply.gdshader");
        internal static readonly Shader FaceTears = GD.Load<Shader>("res://game/shaders/characters/character_face_tears.gdshader");
        internal static readonly Shader FaceOverlay = GD.Load<Shader>("res://game/shaders/characters/character_face_overlay.gdshader");
        internal static readonly Shader Prop = GD.Load<Shader>("res://game/shaders/characters/encounter_prop.gdshader");
        internal static readonly Shader PropAdditive = GD.Load<Shader>("res://game/shaders/characters/encounter_prop_additive.gdshader");
        internal static readonly Shader PropTransparent = GD.Load<Shader>("res://game/shaders/characters/encounter_prop_transparent.gdshader");
        internal static readonly Shader PropTransparentNoDepth = GD.Load<Shader>("res://game/shaders/characters/encounter_prop_transparent_no_depth.gdshader");
        internal static readonly Shader ShadowDepth = GD.Load<Shader>("res://game/shaders/characters/character_shadow_depth.gdshader");
    }

    internal static class Uniforms
    {
        internal static readonly StringName AlphaBlend = "alpha_blend";
        internal static readonly StringName AlphaCutoff = "alpha_cutoff";
        internal static readonly StringName Ambient = "ambient";
        internal static readonly StringName BaseColor = "base_color";
        internal static readonly StringName CameraNormalCoordinates = "camera_normal_coordinates";
        internal static readonly StringName CardTint = "card_tint";
        internal static readonly StringName CasterRegion = "caster_region";
        internal static readonly StringName CharacterShadowDirection = "character_shadow_direction";
        internal static readonly StringName CharacterShadowJitter = "character_shadow_jitter";
        internal static readonly StringName CharacterShadowJoints = "character_shadow_joints";
        internal static readonly StringName CharacterShadowMap = "character_shadow_map";
        internal static readonly StringName CharacterShadowRight = "character_shadow_right";
        internal static readonly StringName CharacterShadowUp = "character_shadow_up";
        internal static readonly StringName Decal = "decal";
        internal static readonly StringName Diffuse = "diffuse";
        internal static readonly StringName EdgeColor = "edge_color";
        internal static readonly StringName EdgeLimits = "edge_limits";
        internal static readonly StringName EdgeRate = "edge_rate";
        internal static readonly StringName Emissive = "emissive";
        internal static readonly StringName FilteredShadowRadius = "filtered_shadow_radius";
        internal static readonly StringName GlossCenter = "gloss_center";
        internal static readonly StringName GlossColor = "gloss_color";
        internal static readonly StringName GlossDotMax = "gloss_dot_max";
        internal static readonly StringName GlossMap = "gloss_map";
        internal static readonly StringName GlossMode = "gloss_mode";
        internal static readonly StringName GlossOpacity = "gloss_opacity";
        internal static readonly StringName GlossPower = "gloss_power";
        internal static readonly StringName GlossReference = "gloss_reference";
        internal static readonly StringName GlossUp = "gloss_up";
        internal static readonly StringName HairMask = "hair_mask";
        internal static readonly StringName HasCardShadow = "has_card_shadow";
        internal static readonly StringName MultiplyMap = "multiply_map";
        internal static readonly StringName NativeShadowFacing = "native_shadow_facing";
        internal static readonly StringName NativeShadowReceiver = "native_shadow_receiver";
        internal static readonly StringName NativeShadowTint = "native_shadow_tint";
        internal static readonly StringName Opacity = "opacity";
        internal static readonly StringName OutlineEnabled = "outline_enabled";
        internal static readonly StringName PoserOpaqueGloss = "poser_opaque_gloss";
        internal static readonly StringName PoserResponse = "poser_response";
        internal static readonly StringName ReceiveFilteredShadow = "receive_filtered_shadow";
        internal static readonly StringName ReflectionMap = "reflection_map";
        internal static readonly StringName ReflectionMask = "reflection_mask";
        internal static readonly StringName ShadowTint = "shadow_tint";
        internal static readonly StringName SharpDecal = "sharp_decal";
        internal static readonly StringName SharpHairMask = "sharp_hair_mask";
        internal static readonly StringName SkinLighting = "skin_lighting";
        internal static readonly StringName SkipSurface = "skip_surface";
        internal static readonly StringName Tint = "tint";
        internal static readonly StringName ToonRamp = "toon_ramp";
        internal static readonly StringName TwoSided = "two_sided";
        internal static readonly StringName UseCharacterContactShadow = "use_character_contact_shadow";
        internal static readonly StringName UseMultiplyMap = "use_multiply_map";
        internal static readonly StringName UseReflectionMap = "use_reflection_map";
        internal static readonly StringName UseSharpDecal = "use_sharp_decal";
        internal static readonly StringName UseSharpHairMask = "use_sharp_hair_mask";
    }

    private readonly record struct MaterialSource(Dictionary<string, byte[]> Textures, XxSurface Surface);

    private readonly record struct MaterialOptions(bool Toon, XxOutline? Outline, Transform3D GlossFrame, CharacterDrawPass DrawPass)
    {
        internal bool Track { get; init; } = true;
        internal ShaderMaterial? RefreshTarget { get; init; }
    }

    internal readonly record struct EmbeddedTexture(string Name, Vector256<byte> Digest, bool NormalizeDds)
    {
        private const int Limit = 4096;

        private static readonly Lock TextureGate = new();
        private static readonly Dictionary<EmbeddedTexture, WeakReference<ImageTexture>> Textures = [];

        internal static EmbeddedTexture Identify(string name, byte[] bytes, bool normalizeDds)
        {
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(bytes, digest);

            return new EmbeddedTexture(name.Replace('\\', '/').ToUpperInvariant(), MemoryMarshal.Read<Vector256<byte>>(digest), normalizeDds);
        }

        internal ImageTexture? Find()
        {
            lock (TextureGate)
            {
                if (Textures.TryGetValue(this, out WeakReference<ImageTexture>? entry) && entry.TryGetTarget(out ImageTexture? texture) && GodotObject.IsInstanceValid(texture))
                    return texture;
            }

            return null;
        }

        internal ImageTexture Store(ImageTexture texture)
        {
            lock (TextureGate)
            {
                if (Textures.Count >= Limit)
                    Textures.Clear();

                Textures[this] = new WeakReference<ImageTexture>(texture);
            }

            return texture;
        }
    }

    internal enum Palette
    {
        None = 0,
        Skin = 1,
        Hair = 2,
        Garment = 3,
        Iris = 4,
        Ramp = 5,
        Tights = 6
    }

    internal readonly record struct ArchiveTextureKey(string Pack, string Name, Palette Palette, Color Tint);
    internal readonly record struct GeneratedSkin(string Name, Color Tint, ImageTexture Texture);

    internal sealed class EncounterTextures
    {
        private byte[]? _card;
        private int _generation;
        private AauMemberAppearance? _style;

        internal EncounterTextures()
        {
            Archive = [];
            Skin = new Dictionary<string, GeneratedSkin>(StringComparer.OrdinalIgnoreCase);
        }

        internal EncounterTextures(EncounterTextures source, bool skinOnly)
        {
            _card = source._card;
            _style = source._style;
            _generation = source._generation;
            Archive = skinOnly ? [] : new Dictionary<ArchiveTextureKey, ImageTexture>(source.Archive);
            Skin = new Dictionary<string, GeneratedSkin>(source.Skin, source.Skin.Comparer);
        }

        internal RenderedMeshes? Building { get; set; }
        internal Dictionary<ArchiveTextureKey, ImageTexture> Archive { get; }
        internal Dictionary<string, GeneratedSkin> Skin { get; }

        internal bool Matches(byte[]? card, AauMemberAppearance? style) => ReferenceEquals(_card, card) && ReferenceEquals(_style, style) && _generation == Assets.Instance.ClassCacheGeneration;

        internal void Bind(byte[] card, AauMemberAppearance? style)
        {
            if (Matches(card, style))
                return;

            Archive.Clear();
            Skin.Clear();
            _card = card;
            _style = style;
            _generation = Assets.Instance.ClassCacheGeneration;
        }
    }

    internal readonly record struct SkinSource(Color Tint, byte TanSlot, float TanOpacity, OriginalSkinTextures Table, CardModelOverrides? Overrides);

    internal readonly record struct Pattern(ImageTexture Decal, ImageTexture? Ramp);
    internal readonly record struct AppliedPattern(int Generation, PatternKey Key, Pattern? Texture);

    private sealed class Appearance
    {
        internal const int MaximumPatternId = 999;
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
        private const int PatternCacheBits = 12;
        private const int PatternCacheSize = 1 << PatternCacheBits;
        private const float TanShadowRed = 140 / 255f;
        private const float TanShadowGreen = 47 / 255f;
        private const int LipShadeFirstColumn = 108;
        private const int LipShadeLastColumn = 148;
        private const float LipShadeBlend = 0.7f;

        private const string UnusedBitmapAlpha = "unused_bitmap_alpha";
        private static readonly string[] MoleNames = ["hokuroLU", "hokuroRU", "hokuroLS", "hokuroRS"];
        private static readonly int[] SockRampSlots = [0, 1, 3, 2, 4];

        internal static readonly int[] PaletteOffsets = [OriginalCardFields.SkinColor, OriginalCardFields.HairColor, OriginalCardFields.GlassesColor, OriginalCardFields.EyebrowColor, OriginalCardFields.LeftEyeColor, OriginalCardFields.RightEyeColor];

        private static readonly StringName[] GarmentShaderParameters = [Uniforms.ToonRamp, Uniforms.BaseColor, Uniforms.SharpDecal, Uniforms.Decal, Uniforms.UseSharpDecal, Uniforms.AlphaCutoff, Uniforms.Opacity, Uniforms.Tint];

        private static readonly Vector2 PoserEyes = new(0.75f, 0);
        private static readonly Vector2 PoserFace = new(0.45f, 0);
        private static readonly Vector2 PoserHair = new(0.4f, 0);
        private static readonly Vector2 PoserSkin = new(0.35f, 0);
        private static readonly Vector2 PoserFabric = new(0.2f, 0);
        private static readonly Vector2 PoserAccessory = new(0.2f, 0.5f);

        [ThreadStatic] private static Dictionary<PaletteKey, byte[]>? _paletteLookups;

        [ThreadStatic] private static Queue<PaletteKey>? _paletteLookupOrder;

        private readonly List<Action> _bodyDetailUpdates = [];
        private readonly int _faceSlot;

        private readonly Dictionary<string, (AssetFile? AssetSource, Color Tint, ImageTexture? Texture)> _garmentTextures = new(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<int, List<Action>>? _garmentUpdates;
        private readonly List<HairGlossProjection> _hairGlossProjections = [];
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
        private string _bodyHairTexture;
        private Color _bodyHairTint;
        private byte _bodyTextureSlot;
        private Color _brows;
        private CharacterExternalTextures _externalTextures;
        private Dictionary<string, GeneratedSkin>? _generatedSkin;
        private Color _glasses;
        private Color _hair;
        private ImageTexture? _hairGloss;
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
            _externalTextures = CharacterExternalTextures.Resolve(RosterCard.ReadEyeTexturePaths(card), overrides);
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
        internal Appearance? SharedSkin { get; init; }
        internal EncounterTextures? EncounterTextures { get; init; }
        internal CampusResources? Campus { get; init; }

        public bool Lipstick { get; }

        public bool KeepLip { get; set; }

        internal OriginalSkinTextures SkinTextures { get; }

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
        private static Dictionary<PaletteKey, byte[]> PaletteLookups => _paletteLookups ??= [];
        private static Queue<PaletteKey> PaletteLookupOrder => _paletteLookupOrder ??= [];

        internal void RefreshFaceLayers(ReadOnlySpan<byte> cardFields)
        {
            FaceLayers.Clear();
            int shape = cardFields[CardIrisShapeOffset];
            int eyelidStyleIndex = _prefix == "s00" ? 0 : cardFields[CardEyelidOffset];
            int upperLash = _prefix == "s00" ? 0 : cardFields[CardUpperLashOffset];
            int lowerLash = _prefix == "s00" ? 0 : cardFields[CardLowerLashOffset];
            FaceLayers.UnionWith([$"meL{shape}", $"meR{shape}", $"mehiL{shape}", $"mehiR{shape}", $"merefL{shape}", $"merefR{shape}", $"mabuta{eyelidStyleIndex}", $"matugeU{upperLash}", $"matugeU{upperLash}t", $"matugeS{lowerLash}"]);

            if (_prefix != "s00")
                for (var moleIndex = 0; moleIndex < MoleNames.Length; moleIndex++)
                {
                    if (cardFields[CardMoleOffset + moleIndex] != 0)
                        FaceLayers.Add(MoleNames[moleIndex]);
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


        private void RefreshPaletteChannel(int offset, CharacterShadows? shadows = null)
        {
            if (_paletteUpdates.TryGetValue(offset, out List<Action<CharacterShadows?>>? updates))
                foreach (Action<CharacterShadows?> update in updates)
                    update(shadows);
        }

        internal void ReleasePaletteMaterials(IEnumerable<MeshInstance3D> meshes)
        {
            Dictionary<ShaderMaterial, ImageTexture?>? highlights = (SharedSkin ?? this)._hairHighlightMaterials;

            foreach (MeshInstance3D mesh in meshes)
            {
                for (int surface = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
                {
                    Material material = mesh.Mesh.SurfaceGetMaterial(surface);

                    if (material is ShaderMaterial shader)
                        highlights?.Remove(shader);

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

            var hairTexture = $"{_prefix}_02_00_00_{cardFields[OriginalCardFields.PubicShape]:D2}.tga";

            Color hairTint = ReadAppearanceColor(cardFields, OriginalCardFields.PubicColor) with
            {
                A = cardFields[OriginalCardFields.PubicOpacity] * PercentReciprocal
            };

            string detailTexture = SkinTextures.Texture("tikubi_00", _height, _prefix == "s00" ? 0 : cardFields[OriginalCardFields.NippleType], cardFields[OriginalCardFields.NippleColor]) ?? "";
            float unclampedDetailOpacity = cardFields[OriginalCardFields.NippleOpacity] * PercentReciprocal;
            float detailOpacity = Mathf.Min(1, unclampedDetailOpacity);
            bool detailChanged = hairTexture != _bodyHairTexture || hairTint != _bodyHairTint || detailTexture != _bodyDetailTexture || detailOpacity != _bodyDetailOpacity;
            _bodyHairTexture = hairTexture;
            _bodyHairTint = hairTint;
            _bodyDetailTexture = detailTexture;
            _bodyDetailOpacity = detailOpacity;

            if (detailChanged)
                foreach (Action update in _bodyDetailUpdates)
                    update();

            ReadOnlySpan<Color> previousColors = [_skin, _hair, _glasses, _brows, _leftEye, _rightEye];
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
            ReadOnlySpan<Color> currentColors = [_skin, _hair, _glasses, _brows, _leftEye, _rightEye];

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

        public Material Material(XxMaterial native, MaterialSource source, MaterialOptions options)
        {
            (Dictionary<string, byte[]> textures, XxSurface surface) = source;
            (bool toon, XxOutline? outline, Transform3D glossFrame, CharacterDrawPass drawPass) = options;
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
                CharacterStencil.ApplyCharacterPass(effect, stencil, drawPass);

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
                CharacterStencil.ApplyCharacterPass(detail, stencil, drawPass);

                if (track && TrackPalette)
                {
                    XxSurface properties = surface with
                    {
                        Vertices = [],
                        Indices = []
                    };

                    _bodyDetailUpdates.Add(RefreshBodyDetail);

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
                "meL" => _externalTextures.LeftEye,
                "meR" => _externalTextures.RightEye,
                "mehi" => _externalTextures.Highlight,
                _ => null
            };

            // AA2 attaches the generated skin after loading the model's embedded textures.
            using CharacterSkinLiquidTextures.Source? generatedSkin = skinTexture is null ? null : SkinTexture(skinTexture, part);
            ImageTexture? texture = generatedSkin?.Texture;

            if (texture is null)
            {
                AssetFile? meshReplacement = _overrides?.FindTexture(native.Texture);
                texture = meshReplacement is not null ? Decode(meshReplacement.Name, meshReplacement.Bytes) : external is not null ? Decode(external.Name, external.Bytes, layer.Palette, layer.Tint) : layer.File.Length != 0 && skinTexture is null ? ArchiveTexture(MakerTextures, layer.File, layer.Palette, layer.Tint) : null;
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

            ShaderMaterial? refreshTarget = native.SecondaryLayer is null ? options.RefreshTarget : null;
            Material material = layered ?? (toon && part != "kutibil" && (layer.Palette is Palette.Skin or Palette.Hair || garment >= 0 || cardShadowReceiver || native.ToonRamp is { Length: > 0 }) ? ToonMaterial(native, texture, tint, tights ? Palette.Tights : layer.Palette, garment, surface, textureCutoff, pattern, textures, glossFrame, track, refreshTarget) : UnlitMaterial());

            if (refreshTarget is null)
                CharacterStencil.ApplyCharacterPass(material, stencil, drawPass);

            if (refreshTarget is null && StageLighting && material is ShaderMaterial stageMaterial)
                stageMaterial.SetShaderParameter(Uniforms.PoserResponse, PoserResponse(part, layer.Palette, garment));

            if (outline is { } edge && native.Color.A == 1f && (edge.Rate > 0 || edge.Limits.X > 0))
            {
                var pass = new ShaderMaterial
                {
                    Shader = Shaders.Outline
                };

                if (texture is not null && textureCutoff > 0)
                    pass.SetShaderParameter(Uniforms.Decal, texture);

                pass.SetShaderParameter(Uniforms.AlphaCutoff, textureCutoff);
                bool outlinesEnabled = GameSettings.Instance?.GetValue("system", "show_outlines").AsBool() ?? true;
                pass.SetShaderParameter(Uniforms.OutlineEnabled, outlinesEnabled);
                pass.SetShaderParameter(Uniforms.EdgeColor, new Vector4(edge.Color.R, edge.Color.G, edge.Color.B, edge.Color.A));
                pass.SetShaderParameter(Uniforms.EdgeRate, edge.Rate);
                pass.SetShaderParameter(Uniforms.EdgeLimits, edge.Limits);
                CharacterStencil.ApplyCharacterPass(pass, stencil, drawPass, true);
                OrderedCharacterMesh.SetOutline(material, pass);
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

                if (refreshTarget is not null)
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

        private ImageTexture? MosaicTexture(int slot)
        {
            string stem = MosaicStem(slot);

            return ArchiveTexture(MakerTextures, stem + "_00.tga", Palette.None, Colors.White) ?? StockMosaicTexture(stem);
        }

        private ImageTexture? StockMosaicTexture(string stem)
        {
            return MosaicAnimation?.Select(stem, ReadFrame) ?? ArchiveTexture(MakerTextures, stem + "_00.bmp", Palette.None, Colors.White);

            Image? ReadFrame(int phase)
            {
                string member = FormattableString.Invariant($"{stem}_{phase:D2}.bmp");

                if (ReadTextureFile(MakerTextures, member, _overrides) is not { } file)
                    return null;

                Image? image = CharacterTextureFormat.DecodeImage(file);
                image?.FixAlphaEdges();
                image?.GenerateMipmaps();

                return image;
            }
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
                RefreshTarget = currentMaterial as ShaderMaterial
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

                material.SetShaderParameter(Uniforms.UseSharpHairMask, (surface.Flags & 0x02) != 0);
                var cardTint = new Vector4(tint.R, tint.G, tint.B, tint.A);
                material.SetShaderParameter(Uniforms.CardTint, cardTint);
                material.SetShaderParameter(Uniforms.TwoSided, surface.TwoSided);

                return material;
            }

            int detailSize = SkinTextures.AtlasSize("tikubi_00");

            using Image? detailImage = texture is not null && detailSize > 0 && (texture.GetWidth() != detailSize || texture.GetHeight() != detailSize) ? texture.GetImage() : null;

            if (detailImage is not null)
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

            return secondary is null ? null : EncounterPropMaterial.Create(surface, native, texture, secondary);
        }

        private ImageTexture? ModelTexture(string name, Dictionary<string, byte[]> textures)
        {
            if (_overrides?.FindTexture(name) is { } replacement && Decode(replacement.Name, replacement.Bytes) is { } custom)
                return custom;

            return textures.TryGetValue(name, out byte[]? embedded) ? Decode(name, embedded) : null;
        }

        private ShaderMaterial ToonMaterial(XxMaterial native, ImageTexture? texture, Color tint, Palette palette, int garment, XxSurface surface, float cutoff, Pattern? pattern, Dictionary<string, byte[]> textures, Transform3D glossFrame, bool applyGloss, ShaderMaterial? refreshTarget)
        {
            Shader shader = (surface.Flags & SurfaceBlendMask) switch
            {
                _ when palette == Palette.Tights => Shaders.TransparentNoDepth,
                SurfaceAdditiveBlend => Shaders.ToonAdditive,
                SurfaceAlphaBlend when (surface.Flags & SurfaceDisableDepthWrites) == 0 => Shaders.Transparent,
                SurfaceAlphaBlend => Shaders.TransparentNoDepth,
                SurfaceDefaultBlend when native.Color.A != 1f => Shaders.TransparentNoDepth,
                _ => Shaders.Toon
            };

            ShaderMaterial material = refreshTarget ??
                new ShaderMaterial
                {
                    ResourceName = native.Name,
                    Shader = shader
                };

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
                    ramp = SkinRamp(material, native.Name);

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

            if (ramp is not null || refreshTarget is not null)
                material.SetShaderParameter(Uniforms.ToonRamp, ramp is null ? default(Variant) : ramp);

            Color baseColor = tint == Colors.White && texture is null ? native.Color : tint;
            material.SetShaderParameter(Uniforms.BaseColor, Rgb(baseColor));
            bool sharpDecal = pattern is not null || (GarmentPart)garment == GarmentPart.Socks;

            if (texture is not null || refreshTarget is not null)
                material.SetShaderParameter(sharpDecal ? Uniforms.SharpDecal : Uniforms.Decal, texture is null ? default(Variant) : texture);

            material.SetShaderParameter(Uniforms.UseSharpDecal, sharpDecal);

            if (refreshTarget is not null)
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

            if (applyGloss)
                ApplyGloss(material, native, surface, textures, palette, glossFrame);

            return material;
        }

        private ImageTexture? SkinRamp(ShaderMaterial material, string materialName)
        {
            Color tint = RampFloor(_skin, true);
            Vector3 shadowTint = new Vector3(100f, 30f, 30f) / byte.MaxValue;
            material.SetShaderParameter(Uniforms.ShadowTint, shadowTint);
            material.SetShaderParameter(Uniforms.SkinLighting, true);

            return SkinTextures.Ramp(materialName) is { } rampName ? ArchiveTexture(MakerTextures, rampName, Palette.Ramp, tint) : null;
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

        private void ApplyGloss(ShaderMaterial material, XxMaterial native, XxSurface surface, Dictionary<string, byte[]> textures, Palette palette, Transform3D glossFrame)
        {
            if (!surface.Gloss || string.IsNullOrEmpty(native.Gloss))
                return;

            ImageTexture? gloss = _overrides?.FindTexture(native.Gloss) is { } glossReplacement ? DecodeGloss(glossReplacement.Name, glossReplacement.Bytes) : null;
            bool useHairHighlight = gloss is null && native.Gloss.StartsWith("Asp00_20_00_00_00", StringComparison.OrdinalIgnoreCase);
            bool editable = useHairHighlight && _overrides?.HasLiveSliders == true;
            Appearance shared = SharedSkin ?? this;

            if (useHairHighlight)
                gloss = shared.HairHighlight();

            if (gloss is null || editable)
            {
                ImageTexture? original = textures.TryGetValue(native.Gloss, out byte[]? embedded) ? DecodeGloss(native.Gloss, embedded) : null;

                if (editable)
                    (shared._hairHighlightMaterials ??= []).Add(material, original);

                gloss ??= original;
            }

            if (gloss is null && !editable)
                return;

            if (gloss is not null)
                BindGlossMap(material, gloss);

            material.SetShaderParameter(Uniforms.GlossMode, (int)ShaderGlossMode.Specular);
            material.SetShaderParameter(Uniforms.GlossColor, Rgb(native.Specular));
            material.SetShaderParameter(Uniforms.GlossPower, MathF.Max(native.Power, MinimumGlossPower));
            material.SetShaderParameter(Uniforms.GlossOpacity, native.Color.A);

            if (palette == Palette.Hair && surface.SphericalGloss is { DotLimit: not 0 } spherical)
            {
                SetHairGlossProjection(material, spherical, glossFrame);

                if (_overrides?.HasLiveSliders == true)
                    material.SetMeta(CreatorHairGlossMetadata, true);
            }
        }

        private ImageTexture? DecodeGloss(string name, byte[] pixels)
        {
            ImageTexture? texture = Decode(name, pixels);

            if (StageLighting && texture is not null && CharacterBitmap.HasUnusedAlpha(pixels))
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
            if (!material.HasMeta(CreatorHairGlossMetadata))
                return;

            int bone = rig.Find(settings.ReferenceFrame);

            if (bone >= 0)
                _hairGlossProjections.Add(new HairGlossProjection(material.GetInstanceId(), rig.Skeleton.GetInstanceId(), bone, settings));
        }

        internal void UpdateHairGlossProjections()
        {
            CharacterSkeleton? previousRig = null;
            int previousBone = -1;
            Transform3D frame = default;

            for (int index = _hairGlossProjections.Count - 1; index >= 0; index--)
            {
                HairGlossProjection projection = _hairGlossProjections[index];

                if (GodotObject.InstanceFromId(projection.Material) is not ShaderMaterial material || GodotObject.InstanceFromId(projection.Skeleton) is not CharacterSkeleton skeleton)
                {
                    _hairGlossProjections.RemoveAt(index);

                    continue;
                }

                if (skeleton != previousRig || projection.Bone != previousBone)
                {
                    previousRig = skeleton;
                    previousBone = projection.Bone;
                    frame = skeleton.GetBoneGlobalPose(projection.Bone);
                }

                SetHairGlossProjection(material, projection.Settings, frame);
            }
        }

        private static void SetHairGlossProjection(ShaderMaterial material, XxHairGloss settings, Transform3D frame)
        {
            if (!(MathF.Abs(frame.Basis.Determinant()) > MinimumGlossDeterminant))
            {
                material.SetShaderParameter(Uniforms.GlossMode, (int)ShaderGlossMode.Specular);

                return;
            }

            // HairHighLight centers its projection on a named XX frame plus a local offset.
            Transform3D projection = frame.TranslatedLocal(settings.LocalOffset);
            material.SetShaderParameter(Uniforms.GlossMode, (int)ShaderGlossMode.Reflection);
            material.SetShaderParameter(Uniforms.GlossReference, projection.AffineInverse());
            material.SetShaderParameter(Uniforms.GlossCenter, projection.Origin);
            material.SetShaderParameter(Uniforms.GlossUp, projection.Basis.Y.Normalized());
            material.SetShaderParameter(Uniforms.GlossDotMax, settings.DotLimit);
        }

        private string? GarmentRamp(int channel)
        {
            FormattableString name;

            switch (channel)
            {
                case >= (int)GarmentPart.Primary and <= (int)GarmentPart.Quaternary:
                    name = $"40_{Style:D2}_{channel:D2}";

                    break;
                case (int)GarmentPart.Skirt:
                case (int)GarmentPart.SecondarySkirt:
                    name = $"50_{Style:D2}_{channel - (int)GarmentPart.Skirt:D2}";

                    break;
                case (int)GarmentPart.Underwear:
                    name = $"80_{Style:D2}_00";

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

        private static Vector3 Rgb(Color color) => new(color.R, color.G, color.B);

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

        internal static string GarmentDecal(int channel, int style, int? socks, int shoes)
        {
            FormattableString name;

            switch (channel)
            {
                case <= (int)GarmentPart.Quaternary:
                    name = $"40_00_{style:D2}_{channel:D2}";

                    break;
                case (int)GarmentPart.Skirt:
                case (int)GarmentPart.SecondarySkirt:
                    name = $"50_{style:D2}_00_{channel - (int)GarmentPart.Skirt:D2}";

                    break;
                case (int)GarmentPart.Underwear:
                    name = $"80_00_{style:D2}_00";

                    break;
                case (int)GarmentPart.Socks when socks is null:
                    return "60_00_00_00";
                case (int)GarmentPart.Socks when socks is >= 1 and <= MaximumSockSelection:
                    int sockSlot = SockRampSlots[socks.Value - 1];
                    name = $"60_00_{sockSlot:D2}_00";

                    break;
                case (int)GarmentPart.IndoorShoes or (int)GarmentPart.OutdoorShoes when shoes is >= 1 and < ShoeSelectionCount:
                    name = $"70_00_{shoes - 1:D2}_{channel - (int)GarmentPart.IndoorShoes:D2}";

                    break;
                default:
                    return "";
            }

            return FormattableString.Invariant(name);
        }

        private Pattern? ClothingPattern(int garment)
        {
            bool skirt = (GarmentPart)garment == GarmentPart.Skirt;
            WardrobePattern style = skirt ? _skirt : _underwear;

            var key = new PatternKey(Style, skirt, style);
            int generation = Assets.Instance.ClassCacheGeneration;
            Patterns ??= [];

            if (Patterns.TryGetValue(garment, out AppliedPattern cachedPattern))
            {
                if (cachedPattern.Generation != generation || cachedPattern.Key.Slot != Style)
                    cachedPattern = default;
                else if (cachedPattern.Key.Style == style)
                    return cachedPattern.Texture;
            }

            Pattern? pattern = null;

            if (style.Id is > 0 and <= MaximumPatternId)
            {
                ImageTexture? decal = style.Id == cachedPattern.Key.Style.Id && style.Hue == cachedPattern.Key.Style.Hue && style.Lightness == cachedPattern.Key.Style.Lightness ? cachedPattern.Texture?.Decal : null;

                if (decal is null)
                {
                    using Image? prepared = PredecodedTextures?.OpenPattern(key);

                    if (prepared is not null)
                    {
                        decal = ImageTexture.CreateFromImage(prepared);
                    }
                    else if (Assets.Instance.ReadClothingPattern(Style, style.Id, skirt) is { } file)
                    {
                        using Image? image = CharacterTextureFormat.DecodeImage(file);

                        if (image is not null)
                            decal = RecolorPattern(image, style.Hue, style.Lightness, false);
                    }

                    if (decal is not null)
                        decal.ResourceName = $"{(skirt ? "skirt" : "sitagi")}{Style:D2}/{style.Id:D3}";
                }

                if (decal is not null)
                {
                    ImageTexture? ramp = style.ShadowHue == cachedPattern.Key.Style.ShadowHue && style.ShadowLightness == cachedPattern.Key.Style.ShadowLightness ? cachedPattern.Texture?.Ramp : null;

                    if (ramp is null && Assets.Instance.ReadSharedMember("jg2p03_00_00", "aa01_01_01_01.tga") is { } template)
                    {
                        using var rampImage = new Image();

                        if (rampImage.LoadTgaFromBuffer(template) == Error.Ok)
                            ramp = RecolorPattern(rampImage, style.ShadowHue, style.ShadowLightness, true);
                    }

                    pattern = new Pattern(decal, ramp);
                }
            }

            Patterns[garment] = new AppliedPattern(generation, key, pattern);

            return pattern;
        }

        private static ImageTexture RecolorPattern(Image image, int hue, int lightness, bool ramp)
        {
            image.ClearMipmaps();
            image.Convert(Image.Format.Rgba8);

            using (var mapped = new NativeFace.ImagePixels(image))
            {
                ApplyPattern(mapped.Pixels, hue, lightness, ramp);
            }

            return ImageTexture.CreateFromImage(image);
        }

        internal static byte[] PatternPixels(Image image, int hue, int lightness, bool ramp)
        {
            image.Convert(Image.Format.Rgba8);
            byte[] pixels = image.GetData();
            ApplyPattern(pixels, hue, lightness, ramp);

            return pixels;
        }

        private static void ApplyPattern(Span<byte> pixels, int hue, int lightness, bool ramp)
        {
            float normalizedLightness = lightness * PercentReciprocal;
            float lightnessOffset = Mathf.Clamp(normalizedLightness, -1, 1);

            // Bound temporary storage even for photographic patterns. A collision just recomputes the exact color.
            const uint goldenRatio = 0x9e3779b9;
            const int keyBits = sizeof(uint) * 8;
            ulong[] shades = ArrayPool<ulong>.Shared.Rent(PatternCacheSize);

            try
            {
                shades.AsSpan(0, PatternCacheSize).Clear();

                for (var pixelByteOffset = 0; pixelByteOffset < pixels.Length; pixelByteOffset += RgbaBytes)
                {
                    Span<byte> pixel = pixels.Slice(pixelByteOffset, RgbaBytes);
                    uint pixelColorKey = BinaryPrimitives.ReadUInt32LittleEndian(pixel);

                    if (!ramp)
                        pixelColorKey &= 0xffffff;

                    uint index = unchecked(pixelColorKey * goldenRatio) >> (keyBits - PatternCacheBits);
                    ulong cached = shades[index];
                    var shade = (uint)cached;

                    if (cached == 0 || cached >> keyBits != pixelColorKey)
                    {
                        var sourceColor = Color.Color8(pixel[0], pixel[1], pixel[2]);
                        float hueByte = sourceColor.H * DegreesPerRevolution + 0.5f;
                        float shiftedHueDegrees = MathF.Floor(hueByte) + hue;
                        float degrees = Mathf.PosMod(shiftedHueDegrees, DegreesPerRevolution);
                        float normalizedHue = degrees / DegreesPerRevolution;
                        var color = Color.FromHsv(normalizedHue, sourceColor.S, sourceColor.V);
                        float shift = ramp ? lightnessOffset * pixel[3] / 255f : lightnessOffset;
                        shade = 0xff000000 | ((uint)Lighten(color.B, shift) << 16) | ((uint)Lighten(color.G, shift) << 8) | Lighten(color.R, shift);
                        shades[index] = ((ulong)pixelColorKey << keyBits) | shade;
                    }

                    BinaryPrimitives.WriteUInt32LittleEndian(pixel, shade);
                }
            }
            finally
            {
                ArrayPool<ulong>.Shared.Return(shades);
            }

            static byte Lighten(float channel, float shift)
            {
                float roundableChannelByte = channel * 255 + 0.5f;
                float channelByte = MathF.Floor(roundableChannelByte);

                float shifted = channelByte + (shift >= 0 ? byte.MaxValue - channelByte : channelByte) * shift + 0.5f;
                float rounded = MathF.Floor(shifted);

                return (byte)Mathf.Clamp(rounded, 0, byte.MaxValue);
            }
        }

        private ImageTexture? ArchiveTexture(string pack, string name, Palette palette, Color tint)
        {
            if (_garmentUpdates is not null && palette != Palette.None)
            {
                var mutableKey = $"{pack}/{name}/{palette}";
                bool hasCachedTexture = _garmentTextures.TryGetValue(mutableKey, out (AssetFile? AssetSource, Color Tint, ImageTexture? Texture) cached);

                if (hasCachedTexture && cached.Tint == tint)
                    return cached.Texture;

                AssetFile? textureAsset = hasCachedTexture ? cached.AssetSource : ReadTextureFile(pack, name, _overrides);
                ImageTexture? tintedTexture = textureAsset is null ? null : DecodeArchiveTexture(name, textureAsset, palette, tint);

                _garmentTextures[mutableKey] = (textureAsset, tint, tintedTexture);

                return tintedTexture;
            }

            if (EncounterTextures is { } shared)
            {
                var key = new ArchiveTextureKey(pack, name, palette, tint);

                if (!shared.Archive.TryGetValue(key, out ImageTexture? reused))
                {
                    reused = LoadArchiveTexture(pack, name, palette, tint);

                    if (reused is not null)
                        shared.Archive.Add(key, reused);
                }

                return reused;
            }

            _textures ??= new Dictionary<string, ImageTexture?>(StringComparer.OrdinalIgnoreCase);
            var textureCacheKey = $"{pack}/{name}/{(int)palette}/{tint.ToHtml()}";

            if (!_textures.TryGetValue(textureCacheKey, out ImageTexture? texture))
            {
                texture = LoadArchiveTexture(pack, name, palette, tint);
                _textures.Add(textureCacheKey, texture);
            }

            return texture;
        }

        private ImageTexture? LoadArchiveTexture(string pack, string name, Palette palette, Color tint)
        {
            PreparedTextures.TextureData? prepared = palette switch
            {
                Palette.None when pack == MakerTextures => PredecodedTextures?.BodyTexture(name),
                Palette.Garment when pack == ClothingTextures => PredecodedTextures?.Garment(name, tint),
                _ => null
            };

            if (prepared is not null)
            {
                CampusResources.TextureSource key = default;

                if (Campus is not null)
                {
                    key = prepared.CampusKey(palette, tint);

                    if (Campus.Find(key) is { } shared)
                        return shared;
                }

                using Image pixels = prepared.Open();
                var texture = ImageTexture.CreateFromImage(pixels);
                texture.ResourceName = name;

                return Campus?.Store(key, texture) ?? texture;
            }

            AssetFile? file = ReadTextureFile(pack, name, _overrides);

            return file is null ? null : DecodeArchiveTexture(name, file, palette, tint);
        }

        private ImageTexture? DecodeArchiveTexture(string name, AssetFile file, Palette palette, Color tint)
        {
            CampusResources.TextureSource key = default;

            if (Campus is not null)
            {
                key = new CampusResources.TextureSource(name, EmbeddedTexture.Identify(file.Name, file.Bytes, true), palette, tint);

                if (Campus.Find(key) is { } shared)
                    return shared;
            }

            ImageTexture? texture = Decode(file.Name, file.Bytes, palette, tint);

            if (texture is null)
                return null;

            texture.ResourceName = name;

            return Campus?.Store(key, texture) ?? texture;
        }

        internal static AssetFile? ReadTextureFile(string pack, string name, CardModelOverrides? overrides) => overrides?.FindTexture(name) ?? ReadArchiveTextureFile(pack, name, overrides);

        private static AssetFile? ReadArchiveTextureFile(string pack, string name, CardModelOverrides? overrides)
        {
            byte[]? textureBytes;

            if (overrides is not null)
            {
                AssetFile? file = overrides.ReadArchive(pack, name, true);

                if (file is not null)
                    return file;

                if (ReportedMissingRedirect(overrides, pack, name))
                    return null;

                textureBytes = null;
            }
            else
            {
                textureBytes = Assets.Instance.ReadGlobalTexture(name) ?? Assets.Instance.ReadSharedMember(pack, name, true);
            }

            textureBytes ??= pack == "jg2p03_00_00" ? Assets.Instance.ReadSharedRegisteredMember("jg2p03_", name, true) : null;

            if (textureBytes is null && pack == MakerTextures && (name.Contains("_14_00_00_", StringComparison.Ordinal) || name.Contains("_12_00_00_", StringComparison.Ordinal)))
                textureBytes = Assets.Instance.ReadSharedRegisteredMember("jg2e03_", name, true);

            if (textureBytes is null)
                Assets.Instance.ReportMissingAsset(name, pack);

            return textureBytes is null ? null : new AssetFile(name, textureBytes);
        }

        private CharacterSkinLiquidTextures.Source? SkinTexture(string name, string part)
        {
            if (SharedSkin is not null)
                return SharedSkin.SkinTexture(name, part);

            _generatedSkin ??= EncounterTextures?.Skin ?? new Dictionary<string, GeneratedSkin>(StringComparer.OrdinalIgnoreCase);

            if (_generatedSkin.TryGetValue(part, out GeneratedSkin cached) && cached.Tint == _skin && name.Equals(cached.Name, StringComparison.OrdinalIgnoreCase))
                return new CharacterSkinLiquidTextures.Source(cached.Texture);

            var source = new SkinSource(_skin, _tanSlot, _tanOpacity, SkinTextures, _overrides);
            CharacterSkinLiquidTextures.Source? generated = BuildSkinTexture(name, part, source);

            if (generated is { } skin)
                _generatedSkin[part] = new GeneratedSkin(name, _skin, skin.Texture);

            return generated;
        }

        private CharacterSkinLiquidTextures.Source? BuildSkinTexture(string name, string part, SkinSource source)
        {
            CampusResources.TextureSource key = default;

            if (PredecodedTextures?.CachedSkin(part, name) is { } cached)
            {
                if (Campus is not null)
                {
                    key = cached.CampusKey(Palette.Skin, source.Tint);

                    if (Campus.Find(key) is { } shared)
                        return new CharacterSkinLiquidTextures.Source(shared);
                }

                return Upload(PredecodedTextures.OpenSkin(part, name) ?? cached.Open(), Campus);
            }

            if (PredecodedTextures?.OpenSkin(part, name) is { } prepared)
                return Upload(prepared, null);

            SkinLayers layers = ReadSkinLayers(name, part, source);

            if (layers.Base is null)
                return null;

            if (Campus is not null)
            {
                key = new CampusResources.TextureSource(name, EmbeddedTexture.Identify(layers.Base.Name, layers.Base.Bytes, true), Palette.Skin, source.Tint)
                {
                    ComposedSkin = true,
                    TanMask = layers.Tan is null ? null : EmbeddedTexture.Identify(layers.Tan.Name, layers.Tan.Bytes, true),
                    TanColor = source.Overrides?.CustomTanColor ?? CardModelOverrides.DefaultTanColor,
                    Opacity = source.TanOpacity
                };

                if (Campus.Find(key) is { } shared)
                    return new CharacterSkinLiquidTextures.Source(shared);
            }

            return ComposeSkinTexture(name, layers, source) is { } image ? Upload(image, Campus) : null;

            CharacterSkinLiquidTextures.Source Upload(Image pixels, CampusResources? campus)
            {
                try
                {
                    var texture = ImageTexture.CreateFromImage(pixels);
                    texture.ResourceName = name;
                    ImageTexture stored = campus?.Store(key, texture) ?? texture;

                    if (stored == texture)
                        return new CharacterSkinLiquidTextures.Source(texture, pixels);

                    pixels.Dispose();

                    return new CharacterSkinLiquidTextures.Source(stored);
                }
                catch
                {
                    pixels.Dispose();

                    throw;
                }
            }
        }

        private static SkinLayers ReadSkinLayers(string name, string part, SkinSource source)
        {
            AssetFile? file = ReadArchiveTextureFile(MakerTextures, name, source.Overrides);

            if (file is null)
                return default;

            string? tanName = source.Table.Tan(part, source.TanSlot);

            return new SkinLayers(file, tanName is null ? null : ReadArchiveTextureFile(MakerTextures, tanName, source.Overrides));
        }

        internal static Image? ComposeSkinTexture(string name, string part, SkinSource source) => ComposeSkinTexture(name, ReadSkinLayers(name, part, source), source);

        private static Image? ComposeSkinTexture(string name, SkinLayers layers, SkinSource source)
        {
            Image? image = layers.Base is null ? null : CharacterTextureFormat.DecodeImage(layers.Base);

            if (image is null)
                return null;

            try
            {
                // AA2Unlimited hirestex.lua uses the source dimensions for the generated skin.
                image.ClearMipmaps();

                using Image? mask = layers.Tan is null ? null : CharacterTextureFormat.DecodeImage(layers.Tan);

                if (mask is null)
                {
                    ComposeUnmaskedSkin(image, source.Tint);
                }
                else if (source.TanOpacity == 0)
                {
                    Compose(image, Palette.Skin, source.Tint);
                }
                else
                {
                    uint tanColor = source.Overrides?.CustomTanColor ?? CardModelOverrides.DefaultTanColor;
                    Color tan = ReadAppearanceColor(tanColor);
                    ComposeTan(image, mask, tan, source);
                }

                if (name.Equals("s00_10_00_00_00.tga", StringComparison.OrdinalIgnoreCase) && Convert.ToHexString(MD5.HashData(layers.Base!.Bytes)) == "35DFF3399BA3995947206931D1D76053")
                    SoftenLowerLipShade(image);

                image.GenerateMipmaps();

                return image;
            }
            catch
            {
                image.Dispose();

                throw;
            }
        }

        private static void ComposeUnmaskedSkin(Image image, Color skin)
        {
            image.Convert(Image.Format.Rgba8);
            skin = SkinColor(skin);
            Span<byte> lookup = stackalloc byte[AlphaLookupStride];

            for (var detail = 0; detail < ByteValues; detail++)
            {
                for (var channel = 0; channel < RgbChannels; channel++)
                {
                    float screenedChannel = 1 - (1 - detail / (float)byte.MaxValue) * (1 - skin[channel]);
                    lookup[detail * RgbChannels + channel] = (byte)Mathf.RoundToInt(screenedChannel * byte.MaxValue);
                }
            }

            ApplyLookup(image, lookup);
        }

        private static void ComposeTan(Image image, Image mask, Color tan, SkinSource source)
        {
            Color skin = SkinColor(source.Tint);
            const float minimumShadow = MinimumShadowByte / byte.MaxValue;
            Color shadow = skin.S > ChromaticSaturationThreshold ? Color.FromHsv(skin.H, 1, skin.V) : new Color(minimumShadow, minimumShadow, minimumShadow);
            ComposeSkin(image, mask, skin, shadow, tan, source.TanOpacity);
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

        private static void ComposeSkin(Image image, Image? mask, Color skin, Color shadow, Color tan, float opacity)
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
                    mask.Resize(width, height);
            }

            var tanShadow = new Color(TanShadowRed, TanShadowGreen, 0);
            byte[] skinLookup = PaletteLookup(Palette.Skin, skin, shadow);
            byte[] tanLookup = PaletteLookup(Palette.Skin, tan, tanShadow);
            using var mapped = new NativeFace.ImagePixels(image, mask);
            Span<byte> pixels = mapped.Pixels;
            ReadOnlySpan<byte> masks = mapped.Mask;

            for (var pixel = 0; pixel < pixels.Length; pixel += RgbaBytes)
            {
                int alpha = pixels[pixel + RgbChannels] * AlphaLookupStride;
                float strength = masks.IsEmpty ? opacity : masks[pixel] / (float)byte.MaxValue * opacity;

                for (var channel = 0; channel < RgbChannels; channel++)
                {
                    int index = alpha + pixels[pixel + channel] * RgbChannels + channel;
                    int skinByte = skinLookup[index];
                    float blended = skinByte + (tanLookup[index] - skinByte) * strength;
                    pixels[pixel + channel] = (byte)Math.Clamp(MathF.Round(blended), 0, byte.MaxValue);
                }

                pixels[pixel + RgbChannels] = byte.MaxValue;
            }
        }

        private ImageTexture? Decode(string name, byte[] textureBytes)
        {
            EmbeddedTexture key = PredecodedTextures?.Identity(name, textureBytes) ?? EmbeddedTexture.Identify(name, textureBytes, false);

            if (key.Find() is { } shared)
                return shared;

            ImageTexture? texture = Decode(name, textureBytes, Palette.None, default);

            return texture is null ? null : key.Store(texture);
        }

        private ImageTexture? Decode(string name, byte[] textureBytes, Palette palette, Color tint)
        {
            using Image? prepared = palette == Palette.None ? PredecodedTextures?.Open(name, textureBytes) : null;

            if (prepared is not null)
                return ImageTexture.CreateFromImage(prepared);

            var file = new AssetFile(name, textureBytes);
            using Image? image = CharacterTextureFormat.DecodeImage(file);

            if (image is null)
                return null;

            if (palette != Palette.None)
                Compose(image, palette, tint);

            if (palette == Palette.Skin && name == "s00_10_00_00_00.tga")
            {
                byte[] checksum = MD5.HashData(textureBytes);

                if (Convert.ToHexString(checksum) == "35DFF3399BA3995947206931D1D76053")
                    SoftenLowerLipShade(image);
            }

            // Composed palettes have uniform alpha, so there are no edges to repair.
            if (palette == Palette.None)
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
            const int firstByte = LipShadeFirstColumn * RgbaBytes;
            const int rowBytes = (LipShadeLastColumn - LipShadeFirstColumn) * RgbaBytes;
            int stride = image.GetWidth() * RgbaBytes;
            using var mapped = new NativeFace.ImagePixels(image);
            ReadOnlySpan<byte> above = mapped.Pixels.Slice(skinAbove * stride + firstByte, rowBytes);
            ReadOnlySpan<byte> below = mapped.Pixels.Slice(skinBelow * stride + firstByte, rowBytes);

            for (int pixelY = skinAbove + 1; pixelY < skinBelow; pixelY++)
            {
                float verticalBlendWeight = (pixelY - skinAbove) / (float)(skinBelow - skinAbove);
                Span<byte> row = mapped.Pixels.Slice(pixelY * stride + firstByte, rowBytes);

                for (var channel = 0; channel < row.Length; channel++)
                {
                    float skin = Mathf.Lerp(above[channel] / (float)byte.MaxValue, below[channel] / (float)byte.MaxValue, verticalBlendWeight);
                    float softened = Mathf.Lerp(row[channel] / (float)byte.MaxValue, skin, LipShadeBlend);
                    row[channel] = (byte)(softened * byte.MaxValue + 0.5f);
                }
            }
        }

        internal static void Compose(Image image, Palette palette, Color color)
        {
            // The native skin, hair and clothing maps encode details over a palette color.
            image.ClearMipmaps();
            image.Convert(Image.Format.Rgba8);

            if (palette == Palette.Skin)
                color = SkinColor(color);

            const float minimumShadow = MinimumShadowByte / byte.MaxValue;
            Color shadow = color.S > ChromaticSaturationThreshold ? Color.FromHsv(color.H, 1, color.V) : new Color(minimumShadow, minimumShadow, minimumShadow);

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

                for (var alpha = 0; alpha < ByteValues; alpha++)
                {
                    float coverage = 1 - alpha / 255f;

                    for (var channel = 0; channel < RgbChannels; channel++)
                    {
                        float shade = color[channel] - (1 - shadow[channel]) * coverage;
                        float tintByte = Mathf.Clamp(shade, 0, 1) * byte.MaxValue;
                        tint[alpha * RgbChannels + channel] = (byte)Mathf.RoundToInt(tintByte);
                    }
                }

                using var mapped = new NativeFace.ImagePixels(image);
                Span<byte> pixels = mapped.Pixels;
                var opacity = (byte)color.A8;

                for (var pixel = 0; pixel < pixels.Length; pixel += RgbaBytes)
                {
                    int offset = pixels[pixel + RgbChannels] * RgbChannels;

                    for (var channel = 0; channel < RgbChannels; channel++)
                        pixels[pixel + channel] = (byte)Math.Min(byte.MaxValue, pixels[pixel + channel] + tint[offset + channel]);

                    pixels[pixel + RgbChannels] = opacity;
                }

                return;
            }

            ApplyLookup(image, PaletteLookup(palette, color, shadow));
        }

        private static void ApplyLookup(Image image, ReadOnlySpan<byte> lookup)
        {
            using var mapped = new NativeFace.ImagePixels(image);
            Span<byte> pixels = mapped.Pixels;
            int alphaStride = lookup.Length == AlphaLookupStride ? 0 : AlphaLookupStride;

            for (var pixel = 0; pixel < pixels.Length; pixel += RgbaBytes)
            {
                int alpha = pixels[pixel + RgbChannels] * alphaStride;

                for (var channel = 0; channel < RgbChannels; channel++)
                    pixels[pixel + channel] = lookup[alpha + pixels[pixel + channel] * RgbChannels + channel];

                pixels[pixel + RgbChannels] = byte.MaxValue;
            }
        }

        private static byte[] PaletteLookup(Palette palette, Color color, Color shadow)
        {
            var paletteCacheKey = new PaletteKey(palette, color, shadow);

            if (PaletteLookups.TryGetValue(paletteCacheKey, out byte[]? cached))
                return cached;

            int rows = palette is Palette.Iris or Palette.Ramp ? 1 : ByteValues;
            var channelLookup = new byte[rows * AlphaLookupStride];

            for (var alpha = 0; alpha < rows; alpha++)
            {
                for (var channel = 0; channel < RgbChannels; channel++)
                {
                    float baseChannel = color[channel];
                    float unclampedTintChannel = baseChannel - (1 - shadow[channel]) * (1 - alpha / 255f);
                    float tinted = Mathf.Clamp(unclampedTintChannel, 0, 1);

                    for (var detailByte = 0; detailByte < ByteValues; detailByte++)
                    {
                        float detail = detailByte / 255f;

                        float composedChannel = palette switch
                        {
                            Palette.Iris => detail * baseChannel,
                            Palette.Ramp => Mathf.Lerp(baseChannel, 1, detail),
                            Palette.Skin => Mathf.Lerp(detail, tinted, baseChannel),
                            Palette.None or Palette.Hair or Palette.Garment => detail + tinted,
                            _ => detail + tinted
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
                PaletteKey oldest = PaletteLookupOrder.Dequeue();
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

        private readonly record struct SkinLayers(AssetFile? Base, AssetFile? Tan);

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

        private readonly record struct HairGlossProjection(ulong Material, ulong Skeleton, int Bone, XxHairGloss Settings);

        private readonly record struct PaletteKey(Palette Palette, Color Color, Color Shadow);
    }
}