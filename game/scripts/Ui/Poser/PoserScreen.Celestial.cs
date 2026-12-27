using AAReborn.Poser;
using AAReborn.Rendering.Poser;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly PoserSkyLighting _skyLighting = new();

    private void SkyEffectFields()
    {
        if (_environment.IsPreset)
        {
            PoserCelestialSettings body = _environment.Celestial;
            bool night = _environment.Sky == PoserSkyKind.Night;
            Wrapped(night ? "Moon" : "Sun");
            SliderField("Azimuth (°)", body.Azimuth, new NumberRange(0, 360, 0.1), SetAzimuth);
            SliderField("Elevation (°)", body.Elevation, new NumberRange(0, 90, 0.1), SetElevation);
            SliderField("Angular diameter (°)", body.Diameter, new NumberRange(0.1, PoserCelestialSettings.MaximumDiameter, 0.1), SetDiameter);
            SliderField(night ? "Moonlight strength" : "Sunlight strength", body.Strength, new NumberRange(0, PoserCelestialSettings.MaximumStrength, 0.01), SetLightStrength);
            SliderField("Cloud cover (%)", body.Cover * 100, new NumberRange(0, 100, 1), SetClouds);

            if (night)
                SliderField("Star twinkle (%)", _environment.StarTwinkle * 100, new NumberRange(0, 100, 1), SetTwinkle);
        }

        void SetAzimuth(double degrees)
        {
            EditCelestial(_environment.Celestial with
            {
                Azimuth = (float)degrees
            });
        }

        void SetElevation(double degrees)
        {
            EditCelestial(_environment.Celestial with
            {
                Elevation = (float)degrees
            });
        }

        void SetDiameter(double degrees)
        {
            EditCelestial(_environment.Celestial with
            {
                Diameter = (float)degrees
            });
        }

        void SetLightStrength(double energy)
        {
            EditCelestial(_environment.Celestial with
            {
                Strength = (float)energy
            });
        }

        void SetClouds(double percent)
        {
            EditCelestial(_environment.Celestial with
            {
                Cover = (float)(percent / 100)
            });
        }

        void SetTwinkle(double percent)
        {
            EditEnvironment(_environment with
            {
                StarTwinkle = (float)(percent / 100)
            });
        }
    }

    private void EditCelestial(PoserCelestialSettings body)
    {
        EditEnvironment(_environment.Sky == PoserSkyKind.Night
            ? _environment with
            {
                Moon = body
            }
            : _environment with
            {
                Sun = body
            });
    }
}