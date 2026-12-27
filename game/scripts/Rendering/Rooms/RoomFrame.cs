using AAReborn.AssetLoading;
using Godot;
using static AAReborn.Content.Original.OriginalCampusRooms;

namespace AAReborn.Rendering.Rooms;

internal readonly record struct RoomFrame(Rect2 Source, float Width, Rect2? OverlaySource = null)
{
    internal static readonly RoomFrame Original = new(new Rect2(-RoomArtwork.Frame / 2, RoomArtwork.Frame), RoomArtwork.Frame.X);

    internal float ViewportWidthFactor => RoomArtwork.Frame.Aspect() / Source.Size.Aspect();

    // Cover the canvas on both axes without resizing the GPU target between rooms.
    internal Vector2 ProjectionScale
    {
        get
        {
            Vector2 scale = Source.Size / RoomArtwork.Frame;

            return scale / Mathf.Min(scale.X, scale.Y);
        }
    }

    internal Vector2I PhotoSize => new(Mathf.RoundToInt(Width), FrameSize.Y);

    internal Rect2 Fit(Vector2 canvas)
    {
        RoomArtwork.ArtworkFit fit = RoomArtwork.FitRoom(canvas, Width);

        return new Rect2(Source.Position * fit.Zoom + fit.Offset, Source.Size * fit.Zoom);
    }

    internal static RoomFrame FromTexture(Texture2D texture)
    {
        Vector2 pixels = texture.GetSize();
        Vector2 artwork = RoomArtwork.ArtworkSize(pixels);

        Vector2 scale = artwork / pixels;
        Rect2 overlay = texture.HasMeta(Assets.ArtworkFrame) ? ToCanvas(texture.GetMeta(Assets.ArtworkFrame).AsRect2()) : Original.Source;
        Rect2 projection = texture.HasMeta(Assets.BundledBackground) ? BundledProjection(texture.ResourceName) : default;

        return projection == default ? new RoomFrame(overlay, artwork.X) : new RoomFrame(ToCanvas(projection), artwork.X, overlay);

        Rect2 ToCanvas(Rect2 bounds) => new(bounds.Position * scale - artwork / 2, bounds.Size * scale);
    }

    private static Rect2 BundledProjection(ReadOnlySpan<char> backgroundId)
    {
        if (backgroundId.StartsWith("U_"))
            backgroundId = backgroundId[2..];

        // Camera bounds in bundled pixels, weighted toward landmarks near walking anchors and shared across lighting variants.
        return backgroundId switch
        {
            "MP00_00" => new Rect2(320, -2.4f, 2421.4f, 1332.6f),
            "MP01_00" => new Rect2(354, 0, 2384, 1328),
            "MP02_00" => new Rect2(298.8f, -0.3f, 2403.7f, 1336.2f),
            "MP03_00" => new Rect2(383, 91, 2315, 1233),
            "MP04_00" => new Rect2(175.5f, 2.3f, 2433, 1348.2f),
            "MP05_00" => new Rect2(328.9f, -0.6f, 2338.4f, 1341.7f),
            "MP06_00" => new Rect2(335.9f, 0.7f, 2387.7f, 1343.8f),
            "MP08_00" => new Rect2(328.5f, -0.9f, 2442.1f, 1349),
            "MP09_00" => new Rect2(407, 80.6f, 2257.3f, 1255.1f),
            "MP10_00" => new Rect2(360.3f, 6.2f, 2447.1f, 1340.7f),
            "MP11_00" => new Rect2(363, -0.3f, 2401.7f, 1340.7f),
            "MP13_00" => new Rect2(266.1f, -5.9f, 2450, 1353.2f),
            "MP15_00" => new Rect2(292.9f, 7.9f, 2439.4f, 1339.8f),
            "MP16_00" => new Rect2(322.3f, 21.7f, 2382.2f, 1313),
            "MP21_00" => new Rect2(286, -6.4f, 2401.6f, 1345.8f),
            "MP23_00" => new Rect2(353.5f, 0.4f, 2362.9f, 1339.4f),
            "MP27_00" => new Rect2(286.9f, -1.6f, 2420.2f, 1348.8f),
            "MP28_00" => new Rect2(161.6f, 7, 2445.6f, 1346.5f),
            "MP30_00" => new Rect2(274.7f, -12.1f, 2346.5f, 1350.9f),
            "MP32_00" => new Rect2(290.7f, 13.2f, 2486, 1350.8f),
            "MP38_00" => new Rect2(372.9f, 0, 2355.8f, 1347.5f),
            "MP39_00" => new Rect2(383.4f, 13.7f, 2402.6f, 1334.6f),
            _ => default
        };
    }
}