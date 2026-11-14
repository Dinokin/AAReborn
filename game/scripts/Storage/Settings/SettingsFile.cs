using System.Globalization;
using System.Text;
using Godot;
using File = System.IO.File;

internal static class SettingsFile
{
    private const int PercentScale = 100;
    private const int HundredthsOfDbPerPercent = 40;
    private const int ShiftJisCodePage = 932;
    private sealed record SettingsText(List<string> Lines, Encoding Encoding);

    private readonly record struct FieldLocation(int Index, int SectionEnd);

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
                out double value) ||
                !double.IsFinite(value))
            {
                return default;
            }

            switch (Scale)
            {
                case Scale.Boolean:
                    bool enabled = value != 0;

                    return Variant.From(enabled);
                case Scale.Muted:
                    bool muted = value == 0;

                    return Variant.From(muted);
                case Scale.Fraction:
                    double percent = value * PercentScale;

                    return Variant.From(percent);
                case Scale.HundredthsOfDb:
                    double volume = PercentScale + value / HundredthsOfDbPerPercent;

                    return Variant.From(volume);
                case Scale.Integer:
                case Scale.Decimal:
                default:
                    return Variant.From(value);
            }
        }

        public string Encode(Variant value)
        {
            return Scale switch
            {
                Scale.Boolean => value.AsBool() ? "1" : "0",
                Scale.Muted => value.AsBool() ? "0" : "1",
                Scale.Fraction => (value.AsDouble() / PercentScale).ToString("F2", CultureInfo.InvariantCulture),
                Scale.HundredthsOfDb => EncodeHundredthsOfDb(value),
                Scale.Decimal => value.AsDouble().ToString("F2", CultureInfo.InvariantCulture),
                Scale.Integer => value.AsInt32().ToString(CultureInfo.InvariantCulture),
                _ => value.AsInt32().ToString(CultureInfo.InvariantCulture),
            };
        }

        private static string EncodeHundredthsOfDb(Variant value)
        {
            FormattableString text = $"{(value.AsInt32() - PercentScale) * HundredthsOfDbPerPercent}";

            return FormattableString.Invariant(text);
        }
    }

    private static readonly Field[] Fields = BuildFields();
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private static string FilePath
    {
        get
        {
            return Path.Combine(Assets.DataDirectory, "setting.ini");
        }
    }

    public static Dictionary<(string, string), Variant> Read()
    {
        var settings = new Dictionary<(string, string), Variant>();
        try
        {
            var lines = ReadLines(FilePath).Lines;
            foreach (var field in Fields)
            {
                var (index, _) = Find(lines, field);
                if (index >= 0)
                {
                    var key = (field.Group, field.Key);
                    string text = lines[index][(lines[index].IndexOf('=') + 1)..].Trim();
                    settings[key] = field.Decode(text);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            string computedMessage = $"Could not read setting.ini. {error.Message}";
            GD.PushWarning(computedMessage);
        }

        return settings;
    }

    public static Error Write(HashSet<(string, string)> dirty, Func<string, string, Variant> value)
    {
        string path = FilePath;
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (!System.IO.Directory.Exists(Assets.DataDirectory))
            {
                return Error.FileBadPath;
            }

            var text = ReadLines(path);
            var lines = text.Lines;
            bool newFile = lines.Count == 0;
            foreach (var field in Fields)
            {
                var fieldKey = (field.Group, field.Key);
                if (!newFile && !dirty.Contains(fieldKey))
                {
                    continue;
                }

                var (index, end) = Find(lines, field);
                string name = field.Name;
                Variant settingValue = value(field.Group, field.Key);
                string encodedValue = field.Encode(settingValue);
                string line = $"{name}={encodedValue}";
                if (index >= 0)
                {
                    lines[index] = line;
                }
                else if (end >= 0)
                {
                    lines.Insert(end, line);
                }
                else
                {
                    global::System.Collections.Generic.List<string> receiverLines = lines;
                    string computedItem = $"[{field.Section}]";
                    receiverLines.Add(computedItem);
                    lines.Add(line);
                }
            }
            string content = string.Join("\r\n", lines) + "\r\n";
            File.WriteAllText(pending, content, text.Encoding);
            File.Move(pending, path, true);

            return Error.Ok;
        }
        catch (UnauthorizedAccessException)
        {
            return Error.FileNoPermission;
        }
        catch (IOException)
        {
            return Error.FileCantWrite;
        }
        finally
        {
            if (File.Exists(pending))
            {
                DirAccess.RemoveAbsolute(pending);
            }
        }
    }

    private static SettingsText ReadLines(string path)
    {
        if (!File.Exists(path))
        {
            return new([], ShiftJis);
        }

        using var reader = new StreamReader(path, ShiftJis, detectEncodingFromByteOrderMarks: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return new(lines, reader.CurrentEncoding);
    }

    private static FieldLocation Find(List<string> lines, Field field)
    {
        bool inSection = false;
        int index = -1;
        int end = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i].AsSpan().Trim();
            if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
            {
                inSection = line[1..^1].Equals(field.Section, StringComparison.OrdinalIgnoreCase);
            }
            else if (inSection)
            {
                int separator = line.IndexOf('=');
                if (index < 0 && separator > 0 &&
                    line[..separator].TrimEnd().Equals(field.Name, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                }
            }
            if (inSection)
            {
                end = i + 1;
            }
        }

        return new(index, end);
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
        for (int i = 0; i < GameSettings.Personalities.Length; i++)
        {
            string computedChannel = GameSettings.Personalities[i].ToLowerInvariant();
            global::System.FormattableString computedFormattable13 = $"Pcm{i:D2}";
            string computedName = FormattableString.Invariant(computedFormattable13);
            AddSound(computedChannel, computedName, Scale.Fraction);
        }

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

        return fields.ToArray();
    }
}
