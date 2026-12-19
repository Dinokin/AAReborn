using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterFaceAnimation
{
    private float _lastRightEye = float.NaN;
    internal float? PhotoRightEye { get; set; }

    internal void SelectPhotoExpression(CharacterFaceExpression expression)
    {
        if (!expression.PhotoRightEye.HasValue)
        {
            SelectExpression(expression);

            return;
        }

        SelectSamples(expression);

        foreach (SkinnedSurface surface in _skinnedSurfaces)
        {
            MorphLayout layout = surface.Ordinary;

            if (layout.Groups.Length == 0)
                continue;

            var selection = new MeshExpression(layout.Channels.Contains(CharacterMorphChannel.Eyes) ? ChannelPose(CharacterMorphChannel.Eyes) : default, layout.Channels.Contains(CharacterMorphChannel.Mouth) ? ChannelPose(CharacterMorphChannel.Mouth) : default, layout.Channels.Contains(CharacterMorphChannel.Brows) ? ChannelPose(CharacterMorphChannel.Brows) : default, false);

            if (surface.PhotoSelection != selection)
            {
                var mesh = new ArrayMesh { BlendShapeMode = Mesh.BlendShapeMode.Normalized };
                var shapes = new Array<Array>();

                foreach (ChannelTracks group in layout.Groups)
                {
                    if (group.Channel == CharacterMorphChannel.Mouth)
                    {
                        Add(group, PhotoSide.Both);
                    }
                    else
                    {
                        Add(group, PhotoSide.Left);
                        Add(group, PhotoSide.Right);
                    }
                }

                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, surface.Arrays, shapes);
                shapes.Clear();
                mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));
                surface.PhotoMesh = mesh;
                surface.PhotoSelection = selection;

                void Add(ChannelTracks group, PhotoSide side)
                {
                    Array<Array> targets = CompileChannel(surface, layout, group, side);

                    foreach (Array shape in targets)
                    {
                        mesh.AddBlendShape($"Photo{shapes.Count}");
                        shapes.Add(shape);
                    }
                }
            }

            if (surface.Instance.Mesh != surface.PhotoMesh)
                surface.Instance.Mesh = surface.PhotoMesh;
        }

        _lastEye = _lastRightEye = _lastMouth = float.NaN;
    }

    private unsafe void ApplyPhoto(float left, float right, float mouth)
    {
        if (left == _lastEye && right == _lastRightEye && mouth == _lastMouth)
            return;

        Span<float> pose = stackalloc float[3 * ChannelSampleCount];

        fixed (float* eyeTimes = _eyeSamples, mouthTimes = _mouthSamples, weights = pose)
        {
            NativeFace.Runtime->PhotoWeights(new Vector3(left, right, mouth), eyeTimes, mouthTimes, weights);
        }

        foreach (SkinnedSurface surface in _skinnedSurfaces)
        {
            var offset = 0;

            foreach (CharacterMorphChannel channel in surface.Ordinary.Channels)
            {
                ReadOnlySpan<float> weights = channel == CharacterMorphChannel.Mouth ? pose[ChannelBlendShapeCount..] : pose[..ChannelBlendShapeCount];
                SetWeights(surface.Instance, offset, weights);
                offset += weights.Length;
            }
        }

        _lastEyeBlend = float.NaN;
        _lastEye = left;
        _lastRightEye = right;
        _lastMouth = mouth;
    }

    private enum PhotoSide
    {
        Playback,
        Both,
        Left,
        Right
    }
}