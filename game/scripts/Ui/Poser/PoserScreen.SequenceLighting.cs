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
            KeySpan? group = At(player.Channels[(int)SequenceChannel.Transform]);
            KeySpan? movement = At(player.Channels[(int)SequenceChannel.Position]) ?? group;
            KeySpan? turn = At(player.Channels[(int)SequenceChannel.Rotation]) ?? group;
            KeySpan? resize = At(player.Channels[(int)SequenceChannel.Scale]) ?? group;
            ref NativeSequence.Placement placement = ref _placements[slot++];
            placement.Node = entry.Pivot.GetInstanceId();
            player.Enabled = At(player.Channels[(int)SequenceChannel.Enabled])?.First.Amount != 0;
            bool visible = At(player.Channels[(int)SequenceChannel.Visible]) is { } visibility ? visibility.First.Amount != 0 : !entry.Item.Hidden;
            bool shown = player.Enabled && visible;
            placement.Visible = shown ? 1 : 0;

            if (player.Visible != shown)
            {
                player.Visible = shown;
                _ambientDirty = true;
            }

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
        if (player.Optics is not { } optics)
            return;

        if (!optics.Update() && ReferenceEquals(player.OpticsSource, entry.Item) && entry.PreviewOptics is not null)
            return;

        bool sameSource = ReferenceEquals(player.OpticsSource, entry.Item);
        player.OpticsSource = entry.Item;
        bool light = entry.Item.Kind == PoserItemKind.Light;
        float previousFov = entry.Optics.Fov;
        var current = SampledOptics.From(entry.Item);
        KeySpan? fov = optics.At(SequenceChannel.Fov);

        ScalarRange angle = fov is { } lens ? new ScalarRange(lens.First.Item!.Fov, lens.Last.Item!.Fov, lens.Weight) : new ScalarRange(current.Fov);

        if (light)
        {
            KeySpan? color = optics.At(SequenceChannel.LightColor);
            KeySpan? intensity = optics.At(SequenceChannel.Intensity);
            KeySpan? range = optics.At(SequenceChannel.LightRange);
            KeySpan? shadows = optics.At(SequenceChannel.CastShadows);

            if (color.HasValue || intensity.HasValue || range.HasValue || shadows.HasValue || fov.HasValue)
            {
                Color first = color?.First.Item!.LightColor ?? current.LightColor;
                Color last = color?.Last.Item!.LightColor ?? first;
                float weight = color?.Weight ?? 0;
                Span<float> sampled = stackalloc float[7];

                bool cast = shadows?.First.Item!.CastShadows ?? current.CastShadows;

                NativeSequence.SampleScalars(
                    [new ScalarRange(first.R, last.R, weight), new ScalarRange(first.G, last.G, weight), new ScalarRange(first.B, last.B, weight), new ScalarRange(first.A, last.A, weight), intensity is { } energy ? new ScalarRange(energy.First.Item!.Intensity, energy.Last.Item!.Intensity, energy.Weight) : new ScalarRange(current.Intensity), range is { } radius ? new ScalarRange(radius.First.Item!.LightRange, radius.Last.Item!.LightRange, radius.Weight) : new ScalarRange(current.LightRange), angle],
                    sampled);

                var tint = new Color(sampled[0], sampled[1], sampled[2], sampled[3]);

                if (sameSource && entry.PreviewOptics is { } prior && prior.LightColor == tint && prior.CastShadows == cast && prior.Intensity == sampled[4] && prior.LightRange == sampled[5] && prior.Fov == sampled[6])
                    return;

                current = current with
                {
                    LightColor = tint,
                    CastShadows = cast,
                    Intensity = sampled[4],
                    LightRange = sampled[5],
                    Fov = sampled[6]
                };
            }
        }
        else
        {
            KeySpan? focus = optics.At(SequenceChannel.FocusDistance);
            KeySpan? blur = optics.At(SequenceChannel.BlurStrength);

            if (focus.HasValue || blur.HasValue || fov.HasValue)
            {
                Span<float> sampled = stackalloc float[3];
                NativeSequence.SampleScalars([angle, focus is { } distance ? new ScalarRange(distance.First.Item!.FocusDistance, distance.Last.Item!.FocusDistance, distance.Weight) : new ScalarRange(current.FocusDistance), blur is { } strength ? new ScalarRange(strength.First.Item!.BlurStrength, strength.Last.Item!.BlurStrength, strength.Weight) : new ScalarRange(current.BlurStrength)], sampled);

                if (sameSource && entry.PreviewOptics is { } prior && prior.Fov == sampled[0] && prior.FocusDistance == sampled[1] && prior.BlurStrength == sampled[2])
                    return;

                current = current with
                {
                    Fov = sampled[0],
                    FocusDistance = sampled[1],
                    BlurStrength = sampled[2]
                };
            }
        }

        entry.PreviewOptics = current;

        if (entry.Visual is Light3D node)
            ApplySequenceLight(node, current, previousFov != current.Fov);

        if (light && entry.Item.LightKind == PoserLightKind.Environment)
            _ambientDirty = true;
    }

    private static void ApplySequenceLight(Light3D light, SampledOptics item, bool updateGuide = true)
    {
        ApplyLight(light, item);
        light.ShadowEnabled = GameSettings.ShadowsEnabled && item.CastShadows;

        if (light is SpotLight3D spot)
            ApplyCone(spot, item.Fov, updateGuide);
    }

    private PoserEnvironment? SampleSky()
    {
        if (_skyCurves is not { } skyCurves)
            return null;

        bool changed = skyCurves.Update();

        if (!skyCurves.Active)
            return null;

        if (!changed && _skyBaseline is not null && ReferenceEquals(_environment, skyCurves.Sky))
            return _environment;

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

        skyCurves.Sky = backdrop with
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

        return skyCurves.Sky;

        ScalarRange SkyRange(SequenceChannel channel, Func<PoserEnvironment, float> select) => skyCurves.At(channel) is { } span ? new ScalarRange(select(span.First.Sky!), select(span.Last.Sky!), span.Weight) : new ScalarRange(select(baseline));
    }

    private readonly record struct SampledOptics(Color LightColor, bool CastShadows, float Intensity, float LightRange, float Fov, float FocusDistance, float BlurStrength)
    {
        internal static SampledOptics From(PoserItem item) => new(item.LightColor, item.CastShadows, item.Intensity, item.LightRange, item.Fov, item.FocusDistance, item.BlurStrength);
    }

    private sealed class SceneCurves(PoserScreen screen, SequenceChannel[] channels)
    {
        private readonly SequenceCurve?[] _channels = new SequenceCurve?[channels.Length];

        private readonly NativeSequence.Interval[] _previous = new NativeSequence.Interval[channels.Length];
        internal PoserEnvironment? Sky { get; set; }
        internal bool Active { get; private set; }

        internal bool Update()
        {
            var changed = false;
            Active = false;

            for (var i = 0; i < _channels.Length; i++)
            {
                if (_channels[i] is not { } curve)
                    continue;

                NativeSequence.Interval sample = screen._timelineCurves[curve.Index].Sample;
                Active |= sample.First >= 0;

                if (_previous[i] == sample)
                    continue;

                _previous[i] = sample;
                changed = true;
            }

            return changed;
        }

        internal static SceneCurves? Bind(PoserScreen screen, Guid role, SequenceChannel[] channels)
        {
            SceneCurves? group = null;

            for (var i = 0; i < channels.Length; i++)
            {
                if (!screen._curves.TryGetValue(new SequenceTrack(role, channels[i]), out SequenceCurve? source))
                    continue;

                group ??= new SceneCurves(screen, channels);
                group._channels[i] = source;
            }

            return group;
        }

        internal KeySpan? At(SequenceChannel channel) => screen.At(_channels[Array.IndexOf(channels, channel)]) ?? screen.At(_channels[0]);
    }
}