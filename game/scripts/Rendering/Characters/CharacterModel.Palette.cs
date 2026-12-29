using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Cards;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const float PercentReciprocal = 0.01f;
    private const int RgbaBytes = 4;

    internal static Color ReadAppearanceColor(ReadOnlySpan<byte> card, int offset) => ReadAppearanceColor(OriginalCardFields.ReadColor(card, offset));

    internal static Color ReadAppearanceColor(uint packedColor) => new((packedColor << 8) | byte.MaxValue);

    internal static Color ReadWardrobeColor(uint packedColor) => new((packedColor << 8) | (packedColor >> 24));

    internal static void ComposeLowSkin(Image image, Color skin, Color tan, float tanStrength)
    {
        Appearance.ComposeLowSkin(image, skin, tan, tanStrength);
    }

    internal static Color LowPaletteShadow(Color tint) => Appearance.LowPaletteShadow(tint);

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

    private sealed partial class Appearance
    {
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

        [ThreadStatic] private static Dictionary<PaletteKey, byte[]>? _paletteLookups;

        [ThreadStatic] private static Queue<PaletteKey>? _paletteLookupOrder;

        private static Dictionary<PaletteKey, byte[]> PaletteLookups => _paletteLookups ??= [];
        private static Queue<PaletteKey> PaletteLookupOrder => _paletteLookupOrder ??= [];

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

        private static ImageTexture RecolorPattern(Image image, int hue, int lightness, bool ramp)
        {
            image.ClearMipmaps();
            image.Convert(Image.Format.Rgba8);

            using (var mapped = new NativeRendering.ImagePixels(image))
            {
                ApplyPattern(mapped.Pixels, hue, lightness, ramp);
            }

            return ImageTexture.CreateFromImage(image);
        }

        internal static byte[] PatternPixels(Image image, int hue, int lightness, bool ramp)
        {
            image.ClearMipmaps();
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
            byte[] skinLookup = PaletteLookup(Palette.Skin, skin, shadow);

            if (opacity == 0)
            {
                ApplyLookup(image, skinLookup);

                return;
            }

            int width = image.GetWidth();
            int height = image.GetHeight();

            if (mask is not null)
            {
                mask.ClearMipmaps();
                mask.Convert(Image.Format.Rgba8);

                Vector2I maskSize = mask.GetSize();

                // AAU supplies a single black pixel for absent components of a custom tan.
                if (maskSize == Vector2I.One && mask.GetPixel(0, 0).R == 0)
                {
                    ApplyLookup(image, skinLookup);

                    return;
                }

                if (maskSize.X != width || maskSize.Y != height)
                    mask.Resize(width, height);
            }

            var tanShadow = new Color(TanShadowRed, TanShadowGreen, 0);
            byte[] tanLookup = PaletteLookup(Palette.Skin, tan, tanShadow);
            using var mapped = new NativeRendering.ImagePixels(image, mask);
            Span<byte> pixels = mapped.Pixels;
            ReadOnlySpan<byte> masks = mapped.Mask;

            Span<uint> colors = MemoryMarshal.Cast<byte, uint>(pixels);
            byte[]? fullCoverage = colors.Length > skinLookup.Length && HasFlatMask(masks) ? ArrayPool<byte>.Shared.Rent(skinLookup.Length) : null;

            try
            {
                if (fullCoverage is not null)
                    for (var index = 0; index < skinLookup.Length; index++)
                        fullCoverage[index] = Blend(skinLookup[index], tanLookup[index], opacity);

                // High-resolution skins often repeat the same detail, shade and tan coverage across a row.
                const int colorBits = sizeof(uint) * 8;
                ulong previous = ulong.MaxValue;
                uint composed = 0;

                for (var index = 0; index < colors.Length; index++)
                {
                    int pixel = index * RgbaBytes;
                    byte coverage = masks.IsEmpty ? byte.MaxValue : masks[pixel];
                    ulong key = colors[index] | ((ulong)coverage << colorBits);

                    if (key == previous)
                    {
                        colors[index] = composed;

                        continue;
                    }

                    previous = key;
                    int alpha = pixels[pixel + RgbChannels] * AlphaLookupStride;
                    int red = alpha + pixels[pixel] * RgbChannels;
                    int green = alpha + pixels[pixel + 1] * RgbChannels + 1;
                    int blue = alpha + pixels[pixel + 2] * RgbChannels + 2;

                    byte[]? lookup = coverage switch
                    {
                        0 => skinLookup,
                        byte.MaxValue => fullCoverage,
                        _ => null
                    };

                    if (lookup is not null)
                    {
                        pixels[pixel] = lookup[red];
                        pixels[pixel + 1] = lookup[green];
                        pixels[pixel + 2] = lookup[blue];
                    }
                    else
                    {
                        float strength = coverage / (float)byte.MaxValue * opacity;
                        pixels[pixel] = Blend(skinLookup[red], tanLookup[red], strength);
                        pixels[pixel + 1] = Blend(skinLookup[green], tanLookup[green], strength);
                        pixels[pixel + 2] = Blend(skinLookup[blue], tanLookup[blue], strength);
                    }

                    pixels[pixel + RgbChannels] = byte.MaxValue;
                    composed = colors[index];
                }
            }
            finally
            {
                if (fullCoverage is not null)
                    ArrayPool<byte>.Shared.Return(fullCoverage);
            }

            static bool HasFlatMask(ReadOnlySpan<byte> maskPixels)
            {
                if (maskPixels.IsEmpty)
                    return true;

                // An odd stride samples different columns of power-of-two textures.
                const int sampleStride = 257 * RgbaBytes;
                var flat = 0;

                for (int pixel = maskPixels.Length - RgbaBytes; pixel >= 0; pixel -= sampleStride)
                {
                    if (maskPixels[pixel] is 0 or byte.MaxValue)
                        flat++;
                }

                return flat > maskPixels.Length / sampleStride / 2;
            }

            static byte Blend(int skinByte, int tanByte, float strength)
            {
                float blended = skinByte + (tanByte - skinByte) * strength;

                return (byte)Math.Clamp(MathF.Round(blended), 0, byte.MaxValue);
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

                using var mapped = new NativeRendering.ImagePixels(image);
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
            using var mapped = new NativeRendering.ImagePixels(image);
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

        private readonly record struct PaletteKey(Palette Palette, Color Color, Color Shadow);
    }
}