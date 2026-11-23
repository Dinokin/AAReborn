using System.Globalization;
using System.Text;
using Godot;
using AAReborn.Gameplay.Campus;
using AAReborn.Settings;

namespace AAReborn.Formats.Original;

internal static class OriginalSettingsFormat
{
    private const int PercentScale = 100;
    private const int HundredthsOfDbPerPercent = 40;
    private const int ShiftJisCodePage = 932;
    private const int MaximumLegacyPersonalityId = byte.MaxValue;
    private const int MaximumLegacyPersonalitySoundSlot = 127;
    private const string PersonalityVolumeSection = "AARebornPersonalityVolume";
    private const string PersonalityMuteSection = "AARebornPersonalityMute";
    private const string ExtendedSaveSection = "AARebornExtendedSave";
    private const string EncounterAiSection = "AARebornEncounterAI";
    internal sealed record EncodedSettings(string Contents, Encoding Encoding);
    private sealed record SettingsText(List<string> Lines, Encoding Encoding);

    private readonly record struct FieldLocation(int LineIndex, int SectionEnd);

    private enum Scale
    {
        Boolean = 0, Muted = 1, Integer = 2, Decimal = 3, Fraction = 4, HundredthsOfDb
= 5
    }

    private readonly record struct Field(
        string Group,
        string Key,
        string Section,
        string Name,
        Scale Scale)
    {
        public Variant Decode(string text)
        {
            if (!double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double storedValue) ||
                !double.IsFinite(storedValue))
            {
                return default;
            }

            switch (Scale)
            {
                case Scale.Boolean:
                    bool enabled = storedValue != 0;

                    return Variant.From(enabled);
                case Scale.Muted:
                    bool muted = storedValue == 0;

                    return Variant.From(muted);
                case Scale.Fraction:
                    double percent = storedValue * PercentScale;

                    return Variant.From(percent);
                case Scale.HundredthsOfDb:
                    double volume = PercentScale + storedValue / HundredthsOfDbPerPercent;

                    return Variant.From(volume);
                case Scale.Integer:
                case Scale.Decimal:
                default:
                    return Variant.From(storedValue);
            }
        }

        public string Encode(Variant settingValue)
        {
            return Scale switch
            {
                Scale.Boolean => settingValue.AsBool() ? "1" : "0",
                Scale.Muted => settingValue.AsBool() ? "0" : "1",
                Scale.Fraction => (settingValue.AsDouble() / PercentScale).ToString("F2", CultureInfo.InvariantCulture),
                Scale.HundredthsOfDb => EncodeHundredthsOfDb(settingValue),
                Scale.Decimal => settingValue.AsDouble().ToString("F2", CultureInfo.InvariantCulture),
                Scale.Integer => settingValue.AsInt32().ToString(CultureInfo.InvariantCulture),
                _ => settingValue.AsInt32().ToString(CultureInfo.InvariantCulture),
            };
        }

        private static string EncodeHundredthsOfDb(Variant volumePercent)
        {
            FormattableString text = $"{(volumePercent.AsInt32() - PercentScale) * HundredthsOfDbPerPercent}";

            return FormattableString.Invariant(text);
        }
    }

    private static readonly Field[] Fields = BuildFields();
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    internal static Dictionary<(string, string), Variant> Read(Stream? source, IEnumerable<int> personalityIds)
    {
        var settings = new Dictionary<(string, string), Variant>();
        var lines = ReadLines(source).Lines;
        foreach (var field in Fields)
            ReadField(field);

        foreach (int personalityId in personalityIds)
        {
            foreach (var field in PersonalityFields(personalityId))
            {
                if (!ReadField(field) && personalityId <= MaximumLegacyPersonalityId)
                {
                    ReadField(field with
                    {
                        Section = field.Scale == Scale.Muted ? "Mute" : "Volume",
                        Name = FormattableString.Invariant($"Pcm{Math.Min(personalityId, MaximumLegacyPersonalitySoundSlot):D2}"),
                    });
                }
            }
        }

        return settings;

        bool ReadField(Field field)
        {
            int lineIndex = Find(lines, field).LineIndex;
            if (lineIndex < 0)
                return false;

            string text = lines[lineIndex][(lines[lineIndex].IndexOf('=') + 1)..].Trim();
            settings[(field.Group, field.Key)] = field.Decode(text);

            return true;
        }
    }

    internal static EncodedSettings Encode(Stream? source, HashSet<(string, string)> dirty, Func<string, string, Variant> getValue, IEnumerable<int> personalityIds)
    {
        var text = ReadLines(source);
        var lines = text.Lines;
        bool newFile = lines.Count == 0;
        foreach (var field in Fields)
        {
            if (newFile || dirty.Contains((field.Group, field.Key)))
                WriteField(field);
        }

        // DEVIATION: original personality settings can share a Pcm slot; AAReborn imports those values and writes by full ID. Reason: an edit must affect only that personality.
        foreach (var field in personalityIds.SelectMany(PersonalityFields))
        {
            if (dirty.Contains((field.Group, field.Key)))
                WriteField(field);
        }

        return new(string.Join("\r\n", lines) + "\r\n", text.Encoding);

        void WriteField(Field field)
        {
            Variant setting = getValue(field.Group, field.Key);
            if (setting.VariantType == Variant.Type.Nil)
                return;

            var (lineIndex, sectionEndIndex) = Find(lines, field);
            string line = $"{field.Name}={field.Encode(setting)}";
            if (lineIndex >= 0)
            {
                lines[lineIndex] = line;
            }
            else if (sectionEndIndex >= 0)
            {
                lines.Insert(sectionEndIndex, line);
            }
            else
            {
                lines.Add($"[{field.Section}]");
                lines.Add(line);
            }
        }
    }

    private static IEnumerable<Field> PersonalityFields(int personalityId)
    {
        string channel = GameSettings.PersonalitySoundChannel(personalityId);
        string name = personalityId.ToString(CultureInfo.InvariantCulture);
        yield return new("sound", channel + "_volume", PersonalityVolumeSection, name, Scale.Fraction);
        yield return new("sound", channel + "_enabled", PersonalityMuteSection, name, Scale.Muted);
    }

    private static SettingsText ReadLines(Stream? source)
    {
        if (source is null)
            return new([], ShiftJis);

        using var reader = new StreamReader(source, ShiftJis, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
            lines.Add(line);

        return new(lines, reader.CurrentEncoding);
    }

    private static FieldLocation Find(List<string> lines, Field field)
    {
        bool inSection = false;
        int fieldLineIndex = -1;
        int sectionEndIndex = -1;
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex].AsSpan().Trim();
            if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
            {
                inSection = line[1..^1].Equals(field.Section, StringComparison.OrdinalIgnoreCase);
            }
            else if (inSection)
            {
                int separator = line.IndexOf('=');
                if (fieldLineIndex < 0 && separator > 0 &&
                    line[..separator].TrimEnd().Equals(field.Name, StringComparison.OrdinalIgnoreCase))
                {
                    fieldLineIndex = lineIndex;
                }
            }
            if (inSection)
            {
                sectionEndIndex = lineIndex + 1;
            }
        }

        return new(fieldLineIndex, sectionEndIndex);
    }

    private static Field[] BuildFields()
    {
        var fields = new List<Field>();

        void Add(
            string group,
            string section,
            Scale scale,
            params (string Key, string Name)[] pairs)
        {
            foreach (var (key, name) in pairs)
            {
                var field = new Field(
                    group,
                    key,
                    section,
                    name,
                    scale);
                fields.Add(field);
            }
        }

        Add(
            "system",
            "OnOff",
            Scale.Boolean,
            ("show_shadows", "Shadow"),
            ("show_outlines", "Edge"),
            ("show_focus_point", "Center"),
            ("show_current_character", "PcBody"),
            ("show_partner", "NpcBody"),
            ("show_body_detail", "Son"),
            ("show_background_characters", "LoPoly"),
            ("show_3d_objects", "HObj"),
            ("click_to_move_focus", "CenterMove"),
            ("auto_reset_camera", "HCamAutoReset"),
            ("boy_transparency_enabled", "ManSimpleColorFlag"));
        Add(
            "system",
            "Color",
            Scale.Fraction,
            ("boy_red", "ManSimpleColor_R"),
            ("boy_green", "ManSimpleColor_G"),
            ("boy_blue", "ManSimpleColor_B"),
            ("boy_opacity", "ManSimpleColor_A"));

        void AddSound(string channel, string name, Scale scale)
        {
            string volumeKey = channel + "_volume";
            var volumeField = (volumeKey, name);
            Add(
                "sound",
                "Volume",
                scale,
                volumeField);
            string enabledKey = channel + "_enabled";
            var enabledField = (enabledKey, name);
            Add(
                "sound",
                "Mute",
                Scale.Muted,
                enabledField);
        }
        AddSound("bgm", "Bgm", Scale.HundredthsOfDb);
        AddSound("voice", "Pcm", Scale.HundredthsOfDb);
        AddSound("effects", "DSe", Scale.HundredthsOfDb);
        AddSound("intimate_effects", "HSe", Scale.HundredthsOfDb);
        Add(
            "additional",
            "Volume",
            Scale.Fraction,
            ("background_voice_volume", "Listen"));
        Add(
            "additional",
            "Mute",
            Scale.Muted,
            ("background_voices_enabled", "Listen"));
        Add(
            "additional",
            "AddSystem",
            Scale.Decimal,
            ("pc_speed", "PcMoveSpeed"),
            ("npc_speed", "NpcMoveSpeed"),
            ("global_speed", "WorldSpeed"));
        Add(
            "additional",
            "AddSystem",
            Scale.Integer,
            ("period_minutes", "ChimeEndTime"),
            ("pregnancy_chance", "NpcPhysicalConditionKind"));
        Add(
            "additional",
            "AddSystem",
            Scale.Boolean,
            ("custom_bgm_enabled", "CustomBGM"),
            ("cursor_unlocked", "CursorIsOut"),
            ("pc_auto_mode", "AutoPC"),
            ("pc_speed_enabled", "PcMoveSpeedFlag"),
            ("npc_speed_enabled", "NpcMoveSpeedFlag"),
            ("global_speed_enabled", "WorldSpeedFlag"),
            ("period_length_enabled", "ChimeEnd"),
            ("pregnancy_chance_enabled", "NpcPhysicalCondition"),
            ("force_condom_enabled", "HowToInsert"),
            ("force_condom", "HowToInsertKind"),
            ("disable_npc_to_pc_action", "NoContactPC"),
            ("disable_npc_to_pc_interruption", "NoInterventionPC"),
            ("disable_npc_to_npc_action", "NoContactNPC"),
            ("disable_npc_to_npc_interruption", "NoInterventionNPC"),
            ("disable_auto_pc_action", "NoContactAutoPC"),
            ("disable_auto_pc_interruption", "NoInterventionAutoPC"),
            ("disable_insults_and_rumors", "NoAbuse"),
            ("disable_violence", "NoViolence"),
            ("disable_fighting_over_someone", "NoContest"),
            ("prevent_npc_escape", "NoEscape"),
            ("disable_commands", "NoOrder"),
            ("disable_club_invitations", "NoClubInvitation"),
            ("disable_ask_to_be_lover", "NoPropose"),
            ("disable_breakup", "NoBreakUp"),
            ("disable_close_contact", "NoSkinship"),
            ("disable_intimate_actions", "NoLetUsH"),
            ("disable_sexual_acts_outside_scenes", "NoSex"),
            ("disable_everyone_actions", "NoEveryone"),
            ("prevent_npc_going_home", "NoReturnToHome"),
            ("disable_training_study_and_clubs", "NoPersonalTraining"),
            ("always_accept_pc_action", "ToPcAllOK"),
            ("max_training_bonus", "ResultGreatSuccess"),
            ("skip_intimate_scene", "HSceneSkip"),
            ("everyone_in_mood", "AllTimeRut"));
        string[] rates = ["FromPcGoodRate", "FromPcBadRate", "ToPcGoodRate", "ToPcBadRate", "NpcGoodRate", "NpcBadRate"];
        for (int i = 0; i < rates.Length; i++)
        {
            string key = GameSettings.RelationshipRates[i];
            string enabledKey = key + "_enabled";
            string changeKey = rates[i] + "Change";
            var enabledField = (enabledKey, changeKey);
            Add(
                "additional",
                "AddSystem",
                Scale.Boolean,
                enabledField);
            var rateField = (key, rates[i]);
            Add(
                "additional",
                "AddSystem",
                Scale.Integer,
                rateField);
        }

        foreach (var period in ExtendedSaveOptions.AutosavePeriods)
        {
            fields.Add(new(ExtendedSaveOptions.Group, ExtendedSaveOptions.AutosavePeriodSetting(period), ExtendedSaveSection,
                FormattableString.Invariant($"Period{(int)period}"), Scale.Boolean));
        }

        Add(
            EncounterAiOptions.Group,
            EncounterAiSection,
            Scale.Boolean,
            (EncounterAiOptions.MasterKey, "HAI"),
            (EncounterAiOptions.EvilLoversKey, "EvilLoversHAI"));

        return fields.ToArray();
    }
}
