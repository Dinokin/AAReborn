using System.Runtime.InteropServices;
using Godot;
using Environment = Godot.Environment;

namespace AAReborn.Rendering.Characters.Shared.Materials;

internal static class CharacterDisplayEnvironment
{
    private const int DisplayColorSamples = 4096;
    private static readonly Lazy<ImageTexture> DisplayColorCorrection = new(CreateDisplayColorCorrection);

    internal static Environment Create() => new()
    {
        AdjustmentEnabled = true,
        AdjustmentColorCorrection = DisplayColorCorrection.Value
    };

    private static ImageTexture CreateDisplayColorCorrection()
    {
        // Ordered passes already blend display RGB. Cancel the SDR conversion at the final resolve.
        Vector3[] samples = GC.AllocateUninitializedArray<Vector3>(DisplayColorSamples);

        for (var sample = 0; sample < DisplayColorSamples; sample++)
        {
            float level = (sample + 0.5f) / DisplayColorSamples;
            float linear = new Color(level, 0, 0).SrgbToLinear().R;
            samples[sample] = new Vector3(linear, linear, linear);
        }

        using var image = Image.CreateFromData(DisplayColorSamples, 1, false, Image.Format.Rgbf, MemoryMarshal.AsBytes(samples.AsSpan()));

        return ImageTexture.CreateFromImage(image);
    }

    internal static MeshInstance3D EncodeBackdrop(Camera3D camera) => AddBackdrop(camera, new ShaderMaterial
    {
        Shader = GD.Load<Shader>("res://game/shaders/characters/character_backdrop_color.gdshader"),
        RenderPriority = (int)Material.RenderPriorityMin
    });

    internal static MeshInstance3D AddBackdrop(Camera3D camera, ShaderMaterial material)
    {
        var backdrop = new MeshInstance3D
        {
            Mesh = new QuadMesh
            {
                Size = new Vector2(2, 2)
            },
            Position = Vector3.Forward * (camera.Near + 1f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = material
        };

        camera.AddChild(backdrop);

        return backdrop;
    }
}