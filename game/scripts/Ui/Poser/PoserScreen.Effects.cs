using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private PoserEffectSettings CurrentEffect => CurrentItem.Effect!;

    private void EditEffect(PoserEffectSettings effect)
    {
        EditItem(CurrentItem with { Effect = effect });
    }

    private void EffectInspector(PoserItem item)
    {
        var effect = item.Effect!;
        var sizeRange = new NumberRange(PoserEffectSettings.MinimumSize, PoserEffectSettings.MaximumSize, .01);
        CreatorScreen.BuildColorField(_properties, "Color", new("Effect color", effect.Tint, ChangeColor), OpenLightPicker);
        switch (effect.Kind)
        {
            case PoserEffectKind.Rain:
                Particles("Rain density", "Streak width", "Fall speed");
                Volume("Area radius", "Fall height");
                Wind();
                break;
            case PoserEffectKind.Fire:
                Particles("Flame density", "Tongue width", "Rise speed");
                Volume("Flame radius", "Flame height");
                Pulse("Flicker rate");
                SliderField("Flicker strength", effect.Flicker, new(0, 1, .01), amount => EditEffect(CurrentEffect with { Flicker = (float)amount }));
                Light();
                break;
            case PoserEffectKind.Sparkles:
                Number("Sparkles per second", effect.Count, new(1, effect.MaximumCount, 1), ChangeCount);
                Number("Sparkle size", effect.Size, sizeRange, ChangeSize);
                Volume("Spread radius", "Spread height");
                Duration("Lifetime (s)");
                Light();
                break;
            case PoserEffectKind.Snow:
                Particles("Snow density", "Flake size", "Fall speed");
                Volume("Area radius", "Fall height");
                Wind();
                break;
            case PoserEffectKind.Fireflies:
                Particles("Firefly count", "Glow size", "Wander speed");
                Volume("Swarm radius", "Swarm height");
                Pulse("Pulse rate");
                Light();
                break;
            case PoserEffectKind.Fog:
            case PoserEffectKind.Mist:
            case PoserEffectKind.Smoke:
                Particles("Density", "Billow size", effect.Kind == PoserEffectKind.Smoke ? "Rise speed" : "Billow speed");
                Volume("Spread radius", "Height");
                Wind();
                SliderField("Opacity", effect.Tint.A, new(0, 1, .01), ChangeOpacity);
                break;
            case PoserEffectKind.Embers:
                Particles("Ember count", "Ember size", "Playback speed");
                Volume("Source radius", "Rise height");
                Duration("Ember lifetime (s)");
                Wind();
                Light();
                break;
            case PoserEffectKind.HandheldSparkler:
                Particles("Spark count", "Spark size", "Playback speed");
                Volume("Spark radius", "Wire length");
                Duration("Spark lifetime (s)");
                Light();
                break;
            case PoserEffectKind.Fountain:
                Particles("Spark count", "Spark size", "Playback speed");
                Volume("Spray radius", "Spray height");
                Duration("Spark lifetime (s)");
                Light();
                break;
            case PoserEffectKind.Peony:
            case PoserEffectKind.Ring:
            case PoserEffectKind.Willow:
                Particles("Stars per burst", "Star size", "Playback speed");
                Volume("Burst radius", "Burst height");
                Duration("Shot duration (s)");
                Pulse("Pause between shots (s)");
                Light();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(item));
        }

        var freeze = new CheckButton { Text = "Freeze", ButtonPressed = effect.Frozen, AccessibilityName = "Freeze effect" };
        _properties.AddChild(freeze);
        freeze.Toggled += ToggleFrozen;
        ActionButton("Reshuffle", Reshuffle);

        void Particles(string countLabel, string sizeLabel, string speedLabel)
        {
            Number(countLabel, effect.Count, new(1, effect.MaximumCount, 1), ChangeCount);
            Number(sizeLabel, effect.Size, sizeRange, ChangeSize);
            SliderField(speedLabel, effect.Speed, new(0, PoserEffectSettings.MaximumSpeed, .05), amount => EditEffect(CurrentEffect with { Speed = (float)amount }));
        }

        void Volume(string radiusLabel, string heightLabel)
        {
            var extent = new NumberRange(PoserEffectSettings.MinimumExtent, effect.MaximumExtent, .05);
            Number(radiusLabel, effect.Spread, extent, amount => EditEffect(CurrentEffect with { Spread = (float)amount }));
            Number(heightLabel, effect.Height, extent, amount => EditEffect(CurrentEffect with { Height = (float)amount }));
        }

        void Wind()
        {
            SliderField(effect.Kind == PoserEffectKind.Smoke ? "Plume bend (local X)" : "Wind (local X)", effect.Wind, new(-PoserEffectSettings.MaximumWind, PoserEffectSettings.MaximumWind, .05), amount => EditEffect(CurrentEffect with { Wind = (float)amount }));
        }

        void Pulse(string caption)
        {
            SliderField(caption, effect.Pulse, new(0, PoserEffectSettings.MaximumPulse, .05), amount => EditEffect(CurrentEffect with { Pulse = (float)amount }));
        }

        void Duration(string caption)
        {
            SliderField(caption, effect.Lifetime, new(PoserEffectSettings.MinimumLifetime, PoserEffectSettings.MaximumLifetime, .01), amount => EditEffect(CurrentEffect with { Lifetime = (float)amount }));
        }

        void Light()
        {
            SliderField("Glow brightness", effect.GlowBrightness, new(0, PoserEffectSettings.MaximumGlowBrightness, .05), amount => EditEffect(CurrentEffect with { GlowBrightness = (float)amount }));
            SliderField("Cast light intensity", effect.LightEnergy, new(0, PoserEffectSettings.MaximumLightEnergy, .05), amount => EditEffect(CurrentEffect with { LightEnergy = (float)amount }));
        }

        void ChangeCount(double count)
        {
            EditEffect(CurrentEffect with { Count = (int)count });
        }

        void ChangeSize(double size)
        {
            EditEffect(CurrentEffect with { Size = (float)size });
        }

        void ChangeColor(Color tint)
        {
            EditEffect(CurrentEffect with { Tint = tint with { A = CurrentEffect.Tint.A } });
        }

        void ChangeOpacity(double opacity)
        {
            EditEffect(CurrentEffect with { Tint = CurrentEffect.Tint with { A = (float)opacity } });
        }

        void ToggleFrozen(bool frozen)
        {
            var visual = (PoserEffectVisual)_selected!.Visual!;
            EditEffect(CurrentEffect with { Frozen = frozen, Time = visual.Elapsed, MotionTime = visual.MotionTime });
        }

        void Reshuffle()
        {
            int seed = CurrentEffect.Seed ^ Random.Shared.Next(1, int.MaxValue);
            EditEffect(CurrentEffect with { Seed = seed });
        }
    }
}
