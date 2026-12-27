using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

namespace AAReborn.Rendering.Characters.Shared.Face;

internal sealed partial class CharacterFaceAnimation
{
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
            MorphLayout layout = expression.TimedMouthStart.HasValue ? surface.Timed : surface.Ordinary;

            if (layout.Groups.Length == 0)
            {
                if (layout != surface.Ordinary)
                    surface.Instance.Mesh = StaticSkinnedMesh(surface, true);

                continue;
            }

            var selection = new MeshExpression(layout.Channels.Contains(CharacterMorphChannel.Eyes) ? ChannelPose(CharacterMorphChannel.Eyes) : default, layout.Channels.Contains(CharacterMorphChannel.Mouth) ? ChannelPose(CharacterMorphChannel.Mouth) : default, layout.Channels.Contains(CharacterMorphChannel.Brows) ? ChannelPose(CharacterMorphChannel.Brows) : default, layout != surface.Ordinary);

            if (surface.PhotoSelection != selection)
            {
                var mesh = new ArrayMesh
                {
                    BlendShapeMode = Mesh.BlendShapeMode.Normalized
                };

                var shapes = new Array<Array>();
                var shapeIndex = 0;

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

                AddAdjustmentShapes(surface, mesh, shapes);
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, surface.Arrays, shapes);
                shapes.Clear();
                mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));
                surface.PhotoMesh = mesh;
                surface.PhotoSelection = selection;

                void Add(ChannelTracks group, PhotoSide side)
                {
                    for (var sample = 0; sample < ChannelSampleCount; sample++)
                        mesh.AddBlendShape($"Photo{shapeIndex++}");

                    CompileSeries(new ShapeSeries(surface, layout, shapes, side), group.Tracks, ChannelSampleCount, default);
                }
            }

            if (surface.Instance.Mesh != surface.PhotoMesh)
                surface.Instance.Mesh = surface.PhotoMesh;
        }

        _weights = default;
    }

    private void BindPhotoWeights()
    {
        foreach (SkinnedSurface surface in _skinnedSurfaces)
        {
            var offset = 0;
            ulong instance = surface.InstanceId;

            MorphLayout layout = _expression.TimedMouthStart.HasValue ? surface.Timed : surface.Ordinary;

            foreach (CharacterMorphChannel channel in layout.Channels)
            {
                bool mouth = channel == CharacterMorphChannel.Mouth;
                int count = mouth ? ChannelSampleCount : ChannelBlendShapeCount;
                _bindings.Add(new NativeFace.WeightBinding(instance, offset, mouth ? ChannelBlendShapeCount : 0, count, NativeFace.DirectWeights));
                offset += count;
            }
        }
    }

    private enum PhotoSide
    {
        Playback,
        Both,
        Left,
        Right
    }
}