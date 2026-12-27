using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Materials;

internal sealed partial class CharacterMosaicAnimation : Node
{
    private const int FrameCount = 4;
    private ulong _playback;
    private ImageTexture? _texture;
    private string _textureStem = "";

    internal ImageTexture? Select(string stem, Func<int, Image?> readFrame)
    {
        if (_textureStem == stem)
            return _texture;

        var frames = new Image[FrameCount];

        for (var phase = 0; phase < frames.Length; phase++)
        {
            Image? image = readFrame(phase);

            if (image is null || image.IsEmpty() || (phase > 0 && !MatchesTextureFormat(image, frames[0])))
            {
                image?.Dispose();

                for (var loaded = 0; loaded < phase; loaded++)
                    frames[loaded].Dispose();

                return null;
            }

            frames[phase] = image;
        }

        _texture ??= ImageTexture.CreateFromImage(frames[0]);
        Span<ulong> ids = stackalloc ulong[FrameCount];

        for (var phase = 0; phase < frames.Length; phase++)
            ids[phase] = frames[phase].GetInstanceId();

        _playback = NativePlayback.BindMosaic(this, _playback, _texture, ids);

        foreach (Image frame in frames)
            frame.Dispose();

        _textureStem = stem;
        _texture.ResourceName = stem + "_00.bmp";

        return _texture;
    }

    private static bool MatchesTextureFormat(Image image, Image firstFrame) => image.GetSize() == firstFrame.GetSize() && image.GetFormat() == firstFrame.GetFormat() && image.HasMipmaps() == firstFrame.HasMipmaps();
}