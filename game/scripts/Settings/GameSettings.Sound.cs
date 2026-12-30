using AAReborn.AssetLoading;
using AAReborn.Characters.Personalities;
using Godot;

namespace AAReborn.Settings;

public partial class GameSettings
{
    private const float MutedVolumeDb = -100f;
    private const float MinimumChannelVolumeDb = -40f;
    private const int DefaultChannelVolumePercent = 100;

    internal static readonly string[] SoundChannels =
    [
        "bgm",
        "voice",
        "effects",
        "intimate_effects"
    ];

    public float ChannelVolumeDb(string channel, float gain = 1f)
    {
        string volumeKey = channel + "_volume";
        float volume = GetValue("sound", volumeKey).AsSingle() * gain;
        string enabledKey = channel + "_enabled";

        if (!GetValue("sound", enabledKey).AsBool() || volume <= 0f)
            return MutedVolumeDb;

        float volumeRatio = volume / MaximumPercent;

        return Mathf.Lerp(MinimumChannelVolumeDb, 0f, volumeRatio);
    }

    public static string PersonalitySoundChannel(int personalityId) => FormattableString.Invariant($"Personality{personalityId}");

    public float PersonalityVoiceGain(int personalityId)
    {
        string channel = PersonalitySoundChannel(personalityId);

        if (GetValue("sound", channel + "_enabled") is { VariantType: Variant.Type.Bool } enabled && !enabled.AsBool())
            return 0f;

        Variant volume = GetValue("sound", channel + "_volume");

        return volume.VariantType == Variant.Type.Nil ? (float)DefaultChannelVolumePercent / MaximumPercent : volume.AsSingle() / MaximumPercent;
    }

    private void RegisterSoundChannels()
    {
        const int settingsPerChannel = 2;
        IReadOnlyList<OriginalPersonality> personalities = Assets.Instance.Personalities.Entries;
        Dictionary<string, Setting> sound = _schema["sound"];

        if (sound.Count > SoundChannels.Length * settingsPerChannel)
            sound.Clear();

        sound.EnsureCapacity((SoundChannels.Length + personalities.Count) * settingsPerChannel);

        if (sound.Count == 0)
            foreach (string channel in SoundChannels)
                AddSoundPair(channel);

        foreach (OriginalPersonality personality in personalities)
            AddSoundPair(PersonalitySoundChannel(personality.Id));

        void AddSoundPair(string channel)
        {
            sound[channel + "_enabled"] = new Setting(true);
            sound[channel + "_volume"] = new Setting(DefaultChannelVolumePercent, 0, MaximumPercent);
        }
    }
}