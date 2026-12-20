using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private void SampleTransforms()
    {
        if (_placements.Length == 0)
            return;

        int slot = 0;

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
            placement.Position = movement is { } move ? new(move.First.Item!.Position, move.Last.Item!.Position, move.Weight) : new(item.Position, item.Position, 0);
            placement.Rotation = turn is { } rotation ? new(rotation.First.Item!.Rotation, rotation.Last.Item!.Rotation, rotation.Weight) : new(item.Rotation, item.Rotation, 0);
            placement.Rotating = turn.HasValue ? 1 : 0;
            placement.Scale = resize is { } scale ? new(scale.First.Item!.Scale, scale.Last.Item!.Scale, scale.Weight) : new(item.Scale, item.Scale, 0);
            placement.Shear = resize is { } shear ? new(shear.First.Item!.Shear, shear.Last.Item!.Shear, shear.Weight) : new(item.Shear, item.Shear, 0);
        }

        // Resolve all parent transforms before sampling any child collider.
        NativeSequence.Place(_placements);
    }

    private void SampleOptics(Guid id, SceneEntry entry)
    {
        bool light = entry.Item.Kind == PoserItemKind.Light;
        PoserItem current = entry.Item;
        KeySpan? group = Sample(id, light ? SequenceChannel.Light : SequenceChannel.Lens);
        KeySpan? fov = Sample(id, SequenceChannel.Fov) ?? group;

        if (light)
        {
            KeySpan? color = Sample(id, SequenceChannel.LightColor) ?? group;
            KeySpan? intensity = Sample(id, SequenceChannel.Intensity) ?? group;
            KeySpan? range = Sample(id, SequenceChannel.LightRange) ?? group;
            KeySpan? shadows = Sample(id, SequenceChannel.CastShadows) ?? group;

            if (color.HasValue || intensity.HasValue || range.HasValue || shadows.HasValue || fov.HasValue)
            {
                current = current with
                {
                    LightColor = color is { } tint ? tint.First.Item!.LightColor.Lerp(tint.Last.Item!.LightColor, tint.Weight) : current.LightColor,
                    CastShadows = shadows?.First.Item!.CastShadows ?? current.CastShadows,
                    Intensity = intensity is { } energy ? Mathf.Lerp(energy.First.Item!.Intensity, energy.Last.Item!.Intensity, energy.Weight) : current.Intensity,
                    LightRange = range is { } radius ? Mathf.Lerp(radius.First.Item!.LightRange, radius.Last.Item!.LightRange, radius.Weight) : current.LightRange,
                    Fov = SampleFov()
                };
            }
        }
        else
        {
            KeySpan? focus = Sample(id, SequenceChannel.FocusDistance) ?? group;
            KeySpan? blur = Sample(id, SequenceChannel.BlurStrength) ?? group;

            if (focus.HasValue || blur.HasValue || fov.HasValue)
            {
                current = current with
                {
                    Fov = SampleFov(),
                    FocusDistance = focus is { } distance ? Mathf.Lerp(distance.First.Item!.FocusDistance, distance.Last.Item!.FocusDistance, distance.Weight) : current.FocusDistance,
                    BlurStrength = blur is { } strength ? Mathf.Lerp(strength.First.Item!.BlurStrength, strength.Last.Item!.BlurStrength, strength.Weight) : current.BlurStrength
                };
            }
        }

        entry.PreviewSettings = current;

        if (entry.Visual is Light3D node)
            ApplySequenceLight(node, current);

        if (light && current.LightKind == PoserLightKind.Environment)
            _ambientDirty = true;

        float SampleFov()
        {
            return fov is { } angle ? Mathf.Lerp(angle.First.Item!.Fov, angle.Last.Item!.Fov, angle.Weight) : current.Fov;
        }
    }

    private static void ApplySequenceLight(Light3D light, PoserItem item)
    {
        ApplyLight(light, item);
        light.ShadowEnabled = item.CastShadows && GameSettings.ShadowsEnabled;

        if (light is SpotLight3D spot)
            ApplyCone(spot, item.Fov);
    }

    private static PhotoFaceSettings BlendFace(KeySpan span)
    {
        PhotoFaceSettings a = span.First.Item!.Pose.Face;
        PhotoFaceSettings b = span.Last.Item!.Pose.Face;
        NativeSequence.Features features = NativeSequence.BlendFace(Channels(a), Channels(b), span.Weight);
        var expression = a.Expression with { Blush = features.Blush, BlushLines = features.Lines, PhotoGazeDegrees = features.Gaze };

        return new PhotoFaceSettings(expression, features.LeftEye, features.RightEye, features.Mouth, features.Tongue);

        static NativeSequence.Features Channels(in PhotoFaceSettings face)
        {
            return new(face.LeftEye, face.RightEye, face.Mouth, face.Tongue, face.Expression.Blush, face.Expression.BlushLines, face.Expression.PhotoGazeDegrees);
        }
    }

    private PoserEnvironment? SampleSky()
    {
        if (Seconds + PoserSequence.TimeTolerance < _firstSkyKey)
            return null;

        PoserEnvironment baseline = _skyBaseline ?? _environment;
        KeySpan? group = At(_skyCurves[(int)SequenceChannel.Sky], Seconds);
        PoserEnvironment backdrop = (At(_skyCurves[(int)SequenceChannel.Backdrop], Seconds) ?? group)?.First.Sky ?? baseline;

        return backdrop with
        {
            Sun = SampleBody(baseline.Sun, false),
            Moon = SampleBody(baseline.Moon, true),
            Brightness = SkyAmount(SequenceChannel.SkyBrightness, static sky => sky.Brightness),
            RotationDegrees = SkyAmount(SequenceChannel.SkyRotation, static sky => sky.RotationDegrees),
            StarTwinkle = SkyAmount(SequenceChannel.StarTwinkle, static sky => sky.StarTwinkle),
            Bloom = SkyAmount(SequenceChannel.Bloom, static sky => sky.Bloom),
            LensFlare = SkyAmount(SequenceChannel.LensFlare, static sky => sky.LensFlare)
        };

        float SkyAmount(SequenceChannel channel, Func<PoserEnvironment, float> select)
        {
            return (At(_skyCurves[(int)channel], Seconds) ?? group) is { } span ? Mathf.Lerp(select(span.First.Sky!), select(span.Last.Sky!), span.Weight) : select(baseline);
        }

        PoserCelestialSettings SampleBody(PoserCelestialSettings body, bool moon)
        {
            return body with
            {
                Azimuth = moon ? SkyAmount(SequenceChannel.MoonAzimuth, static sky => sky.Moon.Azimuth) :
                    SkyAmount(SequenceChannel.SunAzimuth, static sky => sky.Sun.Azimuth),
                Elevation = moon ? SkyAmount(SequenceChannel.MoonElevation, static sky => sky.Moon.Elevation) :
                    SkyAmount(SequenceChannel.SunElevation, static sky => sky.Sun.Elevation),
                Diameter = moon ? SkyAmount(SequenceChannel.MoonDiameter, static sky => sky.Moon.Diameter) :
                    SkyAmount(SequenceChannel.SunDiameter, static sky => sky.Sun.Diameter),
                Cover = moon ? SkyAmount(SequenceChannel.MoonCover, static sky => sky.Moon.Cover) :
                    SkyAmount(SequenceChannel.SunCover, static sky => sky.Sun.Cover),
                Strength = moon ? SkyAmount(SequenceChannel.MoonStrength, static sky => sky.Moon.Strength) :
                    SkyAmount(SequenceChannel.SunStrength, static sky => sky.Sun.Strength)
            };
        }
    }
}
