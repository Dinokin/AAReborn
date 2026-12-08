using System.Collections.Immutable;
using System.Runtime.InteropServices;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Formats.Original.Textures;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed class SkinDecalPainter(CardModelOverrides? overrides)
{
    private const int MaximumAtlasSide = 4096;
    private const int Gutter = 4;
    private const int LayersPerRow = 256;
    private const int TexelsPerLayer = 4;
    private const int BytesPerTexel = sizeof(float) * 4;
    private readonly ImageTexture _ink = new();
    private readonly record struct Ink(Rect2I Rect, float Aspect);
    private readonly record struct SourceImage(string Name, Image Image, float Aspect);
    private sealed class Placements
    {
        internal readonly ImageTexture Texture = new();
        internal byte[] Bytes = [];
    }
    private readonly Dictionary<string, Ink> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<SkinDecalRegion, Placements> _regions = [];
    private ImmutableArray<SkinDecal> _layers;

    internal void Bind(ShaderMaterial material, ImageTexture skin, SkinDecalRegion region)
    {
        if (!_regions.TryGetValue(region, out var placements))
        {
            placements = new();
            _regions.Add(region, placements);
            WritePlacements(region, placements);
        }
        material.SetShaderParameter("skin_decal_ink", _ink);
        material.SetShaderParameter("skin_decal_placements", placements.Texture);
        material.SetShaderParameter("skin_decal_aspect", skin.GetHeight() / (float)skin.GetWidth());
    }

    internal void Update(ImmutableArray<SkinDecal> layers)
    {
        if (_layers == layers)
            return;

        bool sourcesChanged = _layers.IsDefault || _layers.Length != layers.Length;
        for (int index = 0; !sourcesChanged && index < layers.Length; index++)
            sourcesChanged = !StringComparer.OrdinalIgnoreCase.Equals(layers[index].Source, _layers[index].Source);
        var previous = _layers;
        _layers = layers;
        if (sourcesChanged)
            sourcesChanged = UpdateSources(layers);
        foreach (var (region, placements) in _regions)
            if (sourcesChanged || RegionChanged(region, previous, layers))
                WritePlacements(region, placements);
    }

    private static bool RegionChanged(SkinDecalRegion region, ImmutableArray<SkinDecal> previous, ImmutableArray<SkinDecal> current)
    {
        int before = 0;
        int after = 0;
        while (true)
        {
            while (before < previous.Length && previous[before].Region != region)
                before++;
            while (after < current.Length && current[after].Region != region)
                after++;
            if (before == previous.Length || after == current.Length)
                return before != previous.Length || after != current.Length;
            if (previous[before++] != current[after++])
                return true;
        }
    }

    private void WritePlacements(SkinDecalRegion region, Placements placements)
    {
        int count = 0;
        foreach (var layer in _layers)
            if (layer.Region == region)
                count++;
        int width = 1 + Math.Min(count, LayersPerRow) * TexelsPerLayer;
        int height = Math.Max(1, (count + LayersPerRow - 1) / LayersPerRow);
        int bytes = width * height * BytesPerTexel;
        if (placements.Bytes.Length != bytes)
            placements.Bytes = new byte[bytes];
        var texels = MemoryMarshal.Cast<byte, Vector4>(placements.Bytes.AsSpan());
        int placed = 0;
        foreach (var layer in _layers)
        {
            if (layer.Region != region || layer.Size <= 0 || layer.Tint.A <= 0 || _sources[layer.Source] is not { Aspect: > 0 } ink)
                continue;

            int start = placed / LayersPerRow * width + 1 + placed % LayersPerRow * TexelsPerLayer;
            var (sin, cos) = MathF.SinCos(Mathf.DegToRad(layer.Rotation));
            texels[start] = new(layer.Center.X, layer.Center.Y, cos / layer.Size, sin / layer.Size);
            texels[start + 1] = new(ink.Rect.Position.X, ink.Rect.Position.Y, ink.Rect.Size.X, ink.Rect.Size.Y);
            texels[start + 2] = new(layer.Tint.R, layer.Tint.G, layer.Tint.B, layer.UseTint ? layer.Tint.A : -layer.Tint.A);
            texels[start + 3] = new(ink.Aspect, 0, 0, 0);
            placed++;
        }
        texels[0] = new(placed, 0, 0, 0);
        using var image = Image.CreateFromData(width, height, false, Image.Format.Rgbaf, placements.Bytes);
        if (placements.Texture.GetWidth() == width && placements.Texture.GetHeight() == height)
            placements.Texture.Update(image);
        else
            placements.Texture.SetImage(image);
    }

    private bool UpdateSources(ImmutableArray<SkinDecal> layers)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var layer in layers)
            names.Add(layer.Source);
        if (_ink.GetWidth() > 0 && names.SetEquals(_sources.Keys))
            return false;

        _sources.Clear();
        List<SourceImage> images = new(names.Count);
        int columns = Math.Max(1, Mathf.CeilToInt(MathF.Sqrt(names.Count)));
        int rows = Math.Max(1, (names.Count + columns - 1) / columns);
        int padding = names.Count > 1 ? Gutter : 0;
        int maxWidth = MaximumAtlasSide / columns - padding * 2;
        int maxHeight = MaximumAtlasSide / rows - padding * 2;
        int widest = 1;
        int tallest = 1;
        foreach (string name in names)
        {
            _sources.Add(name, default);
            if (SkinDecalCatalog.Read(name, overrides) is not { } bytes || CharacterTextureFormat.DecodeImage(name, bytes, normalizeDds: true) is not { } source)
                continue;

            var size = source.GetSize();
            float aspect = size.X / (float)size.Y;
            source.ClearMipmaps();
            source.Convert(Image.Format.Rgba8);
            source.PremultiplyAlpha();
            float scale = Math.Min(maxWidth / (float)size.X, maxHeight / (float)size.Y);
            if (scale < 1)
            {
                size = new(Math.Max(1, Mathf.RoundToInt(size.X * scale)), Math.Max(1, Mathf.RoundToInt(size.Y * scale)));
                source.Resize(size.X, size.Y, Image.Interpolation.Lanczos);
            }
            images.Add(new(name, source, aspect));
            widest = Math.Max(widest, size.X);
            tallest = Math.Max(tallest, size.Y);
        }
        if (images.Count == 1)
        {
            var entry = images[0];
            using var source = entry.Image;
            _sources[entry.Name] = new(new(Vector2I.Zero, source.GetSize()), entry.Aspect);
            source.GenerateMipmaps();
            _ink.SetImage(source);

            return true;
        }

        columns = Math.Min(columns, Math.Max(1, images.Count));
        rows = Math.Max(1, (images.Count + columns - 1) / columns);
        int cellWidth = widest + padding * 2;
        int cellHeight = tallest + padding * 2;
        using var atlas = Image.CreateEmpty(cellWidth * columns, cellHeight * rows, false, Image.Format.Rgba8);
        for (int index = 0; index < images.Count; index++)
        {
            var entry = images[index];
            using var source = entry.Image;
            var size = source.GetSize();
            Vector2I position = new(index % columns * cellWidth + padding, index / columns * cellHeight + padding);
            atlas.BlitRect(source, new(Vector2I.Zero, size), position);
            _sources[entry.Name] = new(new(position, size), entry.Aspect);
        }
        atlas.GenerateMipmaps();
        _ink.SetImage(atlas);

        return true;
    }
}
