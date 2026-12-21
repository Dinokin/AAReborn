using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using AAReborn.Settings;
using Godot;
using ScalarRange = AAReborn.Characters.Rendering.Shared.NativeSequence.ScalarRange;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static readonly SequenceChannel[] LightChannels = [SequenceChannel.Light, SequenceChannel.Fov, SequenceChannel.LightColor, SequenceChannel.Intensity, SequenceChannel.LightRange, SequenceChannel.CastShadows];
    private static readonly SequenceChannel[] LensChannels = [SequenceChannel.Lens, SequenceChannel.Fov, SequenceChannel.FocusDistance, SequenceChannel.BlurStrength];

    private static readonly SequenceChannel[] SkyChannels =
    [
        SequenceChannel.Sky, SequenceChannel.Backdrop, SequenceChannel.SkyRotation, SequenceChannel.SkyBrightness, SequenceChannel.StarTwinkle, SequenceChannel.Bloom, SequenceChannel.LensFlare, SequenceChannel.SunAzimuth, SequenceChannel.SunElevation, SequenceChannel.SunDiameter, SequenceChannel.SunCover, SequenceChannel.SunStrength, SequenceChannel.MoonAzimuth, SequenceChannel.MoonElevation, SequenceChannel.MoonDiameter, SequenceChannel.MoonCover, SequenceChannel.MoonStrength
    ];

    private void SampleTransforms()
    {
        if (_placements.Length == 0)
            return;

        var slot = 0;

        foreach ((Guid id, SequencePlayer player) in _players)
        {
            SceneEntry entry = player.Entry;
            PoserItem item = entry.Item;
            KeySpan? group = Sample(id, SequenceChannel.Transform);
            KeySpan? movement = Sample(id, SequenceChannel.Position) ?? group;
            KeySpan? turn = Sample(id, SequenceChannel.Rotation) ?? group;
            KeySpan? resize = Sample(id, SequenceChannel.Scale) ?? group;
            ref NativeSequence.Placement placement = ref _placements[slot++];
            placement.Node = entry.Pivot.GetInstanceId();
            placement.Position = movement is { } move ? new NativeSequence.VectorRange(move.First.Item!.Position, move.Last.Item!.Position, move.Weight) : new NativeSequence.VectorRange(item.Position, item.Position, 0);
            placement.Rotation = turn is { } rotation ? new NativeSequence.VectorRange(rotation.First.Item!.Rotation, rotation.Last.Item!.Rotation, rotation.Weight) : new NativeSequence.VectorRange(item.Rotation, item.Rotation, 0);
            placement.Rotating = turn.HasValue ? 1 : 0;
            placement.Scale = resize is { } scale ? new NativeSequence.VectorRange(scale.First.Item!.Scale, scale.Last.Item!.Scale, scale.Weight) : new NativeSequence.VectorRange(item.Scale, item.Scale, 0);
            placement.Shear = resize is { } shear ? new NativeSequence.VectorRange(shear.First.Item!.Shear, shear.Last.Item!.Shear, shear.Weight) : new NativeSequence.VectorRange(item.Shear, item.Shear, 0);
        }

        // Resolve all parent transforms before sampling any child collider.
        NativeSequence.Place(_placements);
    }

    private void SampleOptics(SequencePlayer player, SceneEntry entry)
    {
        bool light = entry.Item.Kind == PoserItemKind.Light;
        PoserItem current = entry.Item;
        SceneCurves? optics = player.Optics;
        optics?.Sample(Seconds);
        KeySpan? fov = optics?.At(SequenceChannel.Fov);

        ScalarRange angle = fov is { } lens ? new ScalarRange(lens.First.Item!.Fov, lens.Last.Item!.Fov, lens.Weight) : new ScalarRange(current.Fov);

        if (light)
        {
            KeySpan? color = optics?.At(SequenceChannel.LightColor);
            KeySpan? intensity = optics?.At(SequenceChannel.Intensity);
            KeySpan? range = optics?.At(SequenceChannel.LightRange);
            KeySpan? shadows = optics?.At(SequenceChannel.CastShadows);

            if (color.HasValue || intensity.HasValue || range.HasValue || shadows.HasValue || fov.HasValue)
            {
                Color first = color?.First.Item!.LightColor ?? current.LightColor;
                Color last = color?.Last.Item!.LightColor ?? first;
                float weight = color?.Weight ?? 0;
                Span<float> sampled = stackalloc float[7];

                NativeSequence.SampleScalars(
                    [new ScalarRange(first.R, last.R, weight), new ScalarRange(first.G, last.G, weight), new ScalarRange(first.B, last.B, weight), new ScalarRange(first.A, last.A, weight), intensity is { } energy ? new ScalarRange(energy.First.Item!.Intensity, energy.Last.Item!.Intensity, energy.Weight) : new ScalarRange(current.Intensity), range is { } radius ? new ScalarRange(radius.First.Item!.LightRange, radius.Last.Item!.LightRange, radius.Weight) : new ScalarRange(current.LightRange), angle],
                    sampled);

                current = current with
                {
                    LightColor = new Color(sampled[0], sampled[1], sampled[2], sampled[3]),
                    CastShadows = shadows?.First.Item!.CastShadows ?? current.CastShadows,
                    Intensity = sampled[4],
                    LightRange = sampled[5],
                    Fov = sampled[6]
                };
            }
        }
        else
        {
            KeySpan? focus = optics?.At(SequenceChannel.FocusDistance);
            KeySpan? blur = optics?.At(SequenceChannel.BlurStrength);

            if (focus.HasValue || blur.HasValue || fov.HasValue)
            {
                Span<float> sampled = stackalloc float[3];
                NativeSequence.SampleScalars([angle, focus is { } distance ? new ScalarRange(distance.First.Item!.FocusDistance, distance.Last.Item!.FocusDistance, distance.Weight) : new ScalarRange(current.FocusDistance), blur is { } strength ? new ScalarRange(strength.First.Item!.BlurStrength, strength.Last.Item!.BlurStrength, strength.Weight) : new ScalarRange(current.BlurStrength)], sampled);

                current = current with
                {
                    Fov = sampled[0],
                    FocusDistance = sampled[1],
                    BlurStrength = sampled[2]
                };
            }
        }

        entry.PreviewSettings = current;

        if (entry.Visual is Light3D node)
            ApplySequenceLight(node, current);

        if (light && current.LightKind == PoserLightKind.Environment)
            _ambientDirty = true;
    }

    private static unsafe void ApplySequenceLight(Light3D light, PoserItem item)
    {
        var settings = new NativeSequence.Light(item.LightColor, item.Intensity, item.LightRange, item.Fov)
        {
            Shadows = item.CastShadows ? 1 : 0
        };

        NativeSequence.Runtime->Illuminate(light.GetInstanceId(), settings, GameSettings.ShadowsEnabled ? 1 : 0);

        if (light is SpotLight3D spot)
            spot.GetChild<MeshInstance3D>(0).Mesh = BeamGuide(PoserLightKind.Spot, item.Fov);
    }

    private static PhotoFaceSettings BlendFace(KeySpan span)
    {
        PhotoFaceSettings a = span.First.Item!.Pose.Face;
        PhotoFaceSettings b = span.Last.Item!.Pose.Face;
        NativeSequence.Features features = NativeSequence.BlendFace(NativeSequence.Features.From(a), NativeSequence.Features.From(b), span.Weight);

        CharacterFaceExpression expression = a.Expression with
        {
            Blush = features.Blush,
            BlushLines = features.Lines,
            PhotoGazeDegrees = features.Gaze
        };

        return new PhotoFaceSettings(expression, features.LeftEye, features.RightEye, features.Mouth, features.Tongue);
    }

    private PoserEnvironment? SampleSky()
    {
        if (_skyCurves is not { } skyCurves || !skyCurves.Sample(Seconds))
            return null;

        PoserEnvironment baseline = _skyBaseline ?? _environment;
        PoserEnvironment backdrop = skyCurves.At(SequenceChannel.Backdrop)?.First.Sky ?? baseline;

        Span<float> sampled = stackalloc float[15];

        NativeSequence.SampleScalars(
        [
            SkyRange(SequenceChannel.SkyRotation, static sky => sky.RotationDegrees),
            SkyRange(SequenceChannel.SkyBrightness, static sky => sky.Brightness),
            SkyRange(SequenceChannel.StarTwinkle, static sky => sky.StarTwinkle),
            SkyRange(SequenceChannel.Bloom, static sky => sky.Bloom),
            SkyRange(SequenceChannel.LensFlare, static sky => sky.LensFlare),
            SkyRange(SequenceChannel.SunAzimuth, static sky => sky.Sun.Azimuth),
            SkyRange(SequenceChannel.SunElevation, static sky => sky.Sun.Elevation),
            SkyRange(SequenceChannel.SunDiameter, static sky => sky.Sun.Diameter),
            SkyRange(SequenceChannel.SunCover, static sky => sky.Sun.Cover),
            SkyRange(SequenceChannel.SunStrength, static sky => sky.Sun.Strength),
            SkyRange(SequenceChannel.MoonAzimuth, static sky => sky.Moon.Azimuth),
            SkyRange(SequenceChannel.MoonElevation, static sky => sky.Moon.Elevation),
            SkyRange(SequenceChannel.MoonDiameter, static sky => sky.Moon.Diameter),
            SkyRange(SequenceChannel.MoonCover, static sky => sky.Moon.Cover),
            SkyRange(SequenceChannel.MoonStrength, static sky => sky.Moon.Strength)
        ], sampled);

        return backdrop with
        {
            RotationDegrees = sampled[0],
            Brightness = sampled[1],
            StarTwinkle = sampled[2],
            Bloom = sampled[3],
            LensFlare = sampled[4],
            Sun = baseline.Sun with
            {
                Azimuth = sampled[5],
                Elevation = sampled[6],
                Diameter = sampled[7],
                Cover = sampled[8],
                Strength = sampled[9]
            },
            Moon = baseline.Moon with
            {
                Azimuth = sampled[10],
                Elevation = sampled[11],
                Diameter = sampled[12],
                Cover = sampled[13],
                Strength = sampled[14]
            }
        };

        ScalarRange SkyRange(SequenceChannel channel, Func<PoserEnvironment, float> select) => skyCurves.At(channel) is { } span ? new ScalarRange(select(span.First.Sky!), select(span.Last.Sky!), span.Weight) : new ScalarRange(select(baseline));
    }

    private sealed class SceneCurves(SequenceChannel[] channels, int count)
    {
        private readonly NativeSequence.SceneCurve[] _curves = new NativeSequence.SceneCurve[channels.Length];
        private readonly SequenceKey[] _keys = new SequenceKey[count];
        private readonly NativeSequence.Key[] _samples = new NativeSequence.Key[count];

        internal static SceneCurves? Bind(Dictionary<SequenceTrack, SequenceCurve> curves, Guid role, SequenceChannel[] channels)
        {
            var count = 0;

            foreach (SequenceChannel channel in channels)
            {
                if (curves.TryGetValue(new SequenceTrack(role, channel), out SequenceCurve? source))
                    count += source.Keys.Length;
            }

            if (count == 0)
                return null;

            var group = new SceneCurves(channels, count);
            var offset = 0;

            for (var i = 0; i < channels.Length; i++)
            {
                if (!curves.TryGetValue(new SequenceTrack(role, channels[i]), out SequenceCurve? source))
                    continue;

                group._curves[i] = new NativeSequence.SceneCurve
                {
                    Offset = offset,
                    Count = source.Keys.Length
                };

                source.Samples.CopyTo(group._samples, offset);
                source.Keys.CopyTo(group._keys, offset);
                offset += source.Keys.Length;
            }

            return group;
        }

        internal bool Sample(double seconds) => NativeSequence.SampleGroup(_samples, _curves, seconds);

        internal KeySpan? At(SequenceChannel channel)
        {
            NativeSequence.Interval interval = _curves[Array.IndexOf(channels, channel)].Sample;

            return interval.First < 0 ? null : new KeySpan(_keys[interval.First], _keys[interval.Last], interval.Weight, interval.Amount);
        }
    }
}