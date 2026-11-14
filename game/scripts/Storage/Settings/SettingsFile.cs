using System.Globalization;
using System.Text;
using Godot;
using File = System.IO.File;

internal static class SettingsFile
{
    private enum Scale
    {
        Boolean, Muted, Integer, Decimal, Fraction, HundredthsOfDb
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

            return Scale switch
            {
                Scale.Boolean => Variant.From(value != 0),
                Scale.Muted => Variant.From(value == 0),
                Scale.Fraction => Variant.From(value * 100),
                Scale.HundredthsOfDb => Variant.From(100 + value / 40),
                _ => Variant.From(value),
            };
        }

        public string Encode(Variant value)
        {
            return Scale switch
            {
                Scale.Boolean => value.AsBool() ? "1" : "0",
                Scale.Muted => value.AsBool() ? "0" : "1",
                Scale.Fraction => (value.AsDouble() / 100).ToString("F2", CultureInfo.InvariantCulture),
                Scale.HundredthsOfDb => FormattableString.Invariant($"{(value.AsInt32() - 100) * 40}"),
                Scale.Decimal => value.AsDouble().ToString("F2", CultureInfo.InvariantCulture),
                _ => value.AsInt32().ToString(CultureInfo.InvariantCulture),
            };
        }
    }

    private static readonly Field[] Fields = BuildFields();
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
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
            var lines = ReadLines(FilePath, out _);
            foreach (var field in Fields)
            {
                var (index, _) = Find(lines, field);
                if (index >= 0)
                {
                    settings[(field.Group, field.Key)] = field.Decode(lines[index][(lines[index].IndexOf('=') + 1)..].Trim());
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Could not read setting.ini. {error.Message}");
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

            var lines = ReadLines(path, out var encoding);
            bool newFile = lines.Count == 0;
            foreach (var field in Fields)
            {
                if (!newFile && !dirty.Contains((field.Group, field.Key)))
                {
                    continue;
                }

                var (index, end) = Find(lines, field);
                string line = $"{field.Name}={field.Encode(value(field.Group, field.Key))}";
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
                    lines.Add($"[{field.Section}]");
                    lines.Add(line);
                }
            }
            File.WriteAllText(pending, string.Join("\r\n", lines) + "\r\n", encoding);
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

    private static List<string> ReadLines(string path, out Encoding encoding)
    {
        encoding = ShiftJis;
        if (!File.Exists(path))
        {
            return [];
        }

        using var reader = new StreamReader(path, encoding, detectEncodingFromByteOrderMarks: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        encoding = reader.CurrentEncoding;

        return lines;
    }

    private static (int Index, int SectionEnd) Find(List<string> lines, Field field)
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

        return (index, end);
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
                fields.Add(new(
                    group,
                    key,
                    section,
                    name,
                    scale));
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
            Add(
                "sound",
                "Volume",
                scale,
                (channel + "_volume", name));
            Add(
                "sound",
                "Mute",
                Scale.Muted,
                (channel + "_enabled", name));
        }
        AddSound("bgm", "Bgm", Scale.HundredthsOfDb);
        AddSound("voice", "Pcm", Scale.HundredthsOfDb);
        AddSound("effects", "DSe", Scale.HundredthsOfDb);
        AddSound("intimate_effects", "HSe", Scale.HundredthsOfDb);
        for (int i = 0; i < GameSettings.Personalities.Length; i++)
        {
            AddSound(GameSettings.Personalities[i].ToLowerInvariant(), FormattableString.Invariant($"Pcm{i:D2}"), Scale.Fraction);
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
            Add(
                "additional",
                "AddSystem",
                Scale.Boolean,
                (key + "_enabled", rates[i] + "Change"));
            Add(
                "additional",
                "AddSystem",
                Scale.Integer,
                (key, rates[i]));
        }

        return fields.ToArray();
    }
}
