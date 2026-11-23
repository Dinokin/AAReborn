using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using System.Text.Json;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Modules.Compatibility.AA2U.Lua;

internal sealed class AauLuaHost : IDisposable
{
    private const string BootstrapResource = "AAReborn.AauLuaBootstrap";
    private const string SupplementalScript = "triggers_supplemental";
    private const string SupplementalResource = "AAReborn.AauLuaSupplemental";

    private enum HostOperation
    {
        ReadScript,
        Report,
        EncodeJson,
        DecodeJson,
        ReadClassJson,
        WriteClassJson,
        Character,
        Room,
        ReadPoints,
        WritePoints,
        Period,
        Activity,
        Trait,
        Lover,
        EncounterCounter,
        EncounterCompatibility,
        AddCard,
        KickCard
    }

    private enum MovementMode
    {
        Cancelled = 0,
        Walk = 2,
        Action = 3,
        Observation = 4
    }

    private readonly AauLuaVm _vm;
    private readonly string[] _scriptFolders;
    private string? _problem;
    private string? _loadProblem;
    private AauModuleRuntime? _class;

    private AauLuaHost(string[] scriptFolders)
    {
        _scriptFolders = scriptFolders;
        _vm = new AauLuaVm();
        try
        {
            _vm.Register("__aar_read_script", InvokeHost, (int)HostOperation.ReadScript);
            _vm.Register("__aar_report", InvokeHost, (int)HostOperation.Report);
            _vm.Register("__aar_encode_json", InvokeHost, (int)HostOperation.EncodeJson);
            _vm.Register("__aar_decode_json", InvokeHost, (int)HostOperation.DecodeJson);
            _vm.Register("GetClassJSONData", InvokeHost, (int)HostOperation.ReadClassJson);
            _vm.Register("SetClassJSONData", InvokeHost, (int)HostOperation.WriteClassJson);
            _vm.Register("__aar_character", InvokeHost, (int)HostOperation.Character);
            _vm.Register("__aar_room", InvokeHost, (int)HostOperation.Room);
            _vm.Register("__aar_points", InvokeHost, (int)HostOperation.ReadPoints);
            _vm.Register("__aar_set_points", InvokeHost, (int)HostOperation.WritePoints);
            _vm.Register("__aar_period", InvokeHost, (int)HostOperation.Period);
            _vm.Register("__aar_activity", InvokeHost, (int)HostOperation.Activity);
            _vm.Register("__aar_trait", InvokeHost, (int)HostOperation.Trait);
            _vm.Register("__aar_lover", InvokeHost, (int)HostOperation.Lover);
            _vm.Register("__aar_encounter_counter", InvokeHost, (int)HostOperation.EncounterCounter);
            _vm.Register("__aar_encounter_compatibility", InvokeHost, (int)HostOperation.EncounterCompatibility);
            _vm.Register("AddCard", InvokeHost, (int)HostOperation.AddCard);
            _vm.Register("KickCard", InvokeHost, (int)HostOperation.KickCard);
            _vm.Execute(ReadEmbeddedScript(BootstrapResource), "@AAReborn/AA2U/bootstrap.lua");
        }
        catch
        {
            _vm.Dispose();
            throw;
        }
    }

    internal static AauLuaHost? Open(string dataDirectory)
    {
        string? installation = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dataDirectory));
        if (string.IsNullOrEmpty(installation))
            return null;

        string aaUnlimited = Path.Combine(installation, "AAUnlimited");
        string companions = Path.Combine(dataDirectory, "override", "module-lua");
        string mods = Path.Combine(aaUnlimited, "mod");
        var names = Candidates(mods, explicitFolder: false).Concat(Candidates(companions, explicitFolder: true))
            .Prepend(SupplementalScript).Distinct(StringComparer.OrdinalIgnoreCase);

        var host = new AauLuaHost([companions, Path.Combine(aaUnlimited, "lib"), mods, aaUnlimited]);
        try
        {
            host._vm.Call("__aar_load_scripts", AauValueType.Invalid, AauLuaVm.Utf8Value(string.Join('\n', names)));
            host._loadProblem = host._problem;

            return host;
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }

    private static IEnumerable<string> Candidates(string directory, bool explicitFolder)
    {
        if (!Directory.Exists(directory))
            yield break;

        foreach (string path in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(path);
            string script = Path.Combine(path, "init.lua");
            if (name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
            {
                script = path;
                name = Path.GetFileNameWithoutExtension(path);
            }

            // DEVIATION: AA2U starts all enabled Lua mods; AAReborn looks for trigger dispatchers and explicitly installed companions. Reason: standalone mods require a separate host.
            if (File.Exists(script) && (explicitFolder || File.ReadAllText(script).Contains("dispatch_", StringComparison.Ordinal)))
                yield return name;
        }
    }

    internal void Attach(AauModuleRuntime runtime)
    {
        _class = runtime;
    }

    internal void Detach()
    {
        _class = null;
    }

    internal AauLuaCall Call(AauValueType resultType, string definition)
    {
        string narrow = AauClassStorage.Narrow(definition);
        int separator = narrow.IndexOf('\n');
        string name = separator < 0 ? narrow : narrow[..separator];
        string arguments = separator < 0 ? "" : narrow[(separator + 1)..] + "\n";
        string dispatch = resultType switch
        {
            AauValueType.Integer => "dispatch_int_trigger",
            AauValueType.Boolean => "dispatch_bool_trigger",
            AauValueType.Float => "dispatch_float_trigger",
            AauValueType.String => "dispatch_string_trigger",
            AauValueType.Invalid => "dispatch_trigger",
            _ => throw new ArgumentOutOfRangeException(nameof(resultType))
        };

        AauValue initial = resultType switch
        {
            AauValueType.Integer => new(0),
            AauValueType.Boolean => new(false),
            AauValueType.Float => new(0f),
            AauValueType.String => new(""),
            AauValueType.Invalid => new(name),
            _ => throw new ArgumentOutOfRangeException(nameof(resultType))
        };

        _problem = null;
        if (resultType == AauValueType.Invalid)
            _vm.Call("__aar_dispatch", resultType, new(dispatch), initial, new(arguments));
        else
            initial = _vm.Call("__aar_dispatch", resultType, new(dispatch), initial, new(name), new(arguments));

        if (resultType == AauValueType.String)
        {
            string returned = initial.String;
            int terminator = returned.IndexOf('\0');
            initial = new(AauClassStorage.Widen(terminator < 0 ? returned : returned[..terminator]));
        }

        string? problem = _problem;
        if (problem is null && !_vm.Call("__aar_has_event", AauValueType.Boolean, new AauValue(dispatch)).Boolean)
            problem = _loadProblem ?? $"No script registered {dispatch}.";

        return new(initial, problem is null ? null : $"Lua call '{name}': {problem}");
    }

    internal void Emit(string eventName, params AauValue[] arguments)
    {
        _problem = null;
        _vm.Call("__aar_dispatch", AauValueType.Invalid, [new(eventName), .. arguments]);
    }

    internal int TransferSeat(int seat)
    {
        _problem = null;
        return _vm.Call("__aar_dispatch", AauValueType.Integer, new("load_card"), new(seat), new(true)).Integer;
    }

    internal AauNpcIntent? Movement(int seat, AauNpcIntent intent, bool observing = false)
    {
        const int missing = -1;
        var mode = observing ? MovementMode.Observation : intent.Action == (int)CampusAction.None ? MovementMode.Walk : MovementMode.Action;
        var response = _vm.Call("__aar_move", AauValueType.String, new(seat), new((int)mode), new(intent.Action), new(intent.Room ?? missing),
            new(intent.TargetSeat ?? missing), new(intent.AboutSeat ?? missing));
        if (response.String.Length != sizeof(int) * 5)
            return intent;

        var fields = Encoding.Latin1.GetBytes(response.String).AsSpan();
        int action = BinaryPrimitives.ReadInt32LittleEndian(fields[4..]);
        int room = BinaryPrimitives.ReadInt32LittleEndian(fields[8..]);
        int target = BinaryPrimitives.ReadInt32LittleEndian(fields[12..]);
        int subject = BinaryPrimitives.ReadInt32LittleEndian(fields[16..]);
        var requestedMode = (MovementMode)BinaryPrimitives.ReadInt32LittleEndian(fields);
        // DEVIATION: original lets Lua change the movement type; now retains observations on incompatible type changes. Reason: their controller follows a live target.
        if (observing && requestedMode is MovementMode.Walk or MovementMode.Action)
            return intent;

        return requestedMode switch
        {
            MovementMode.Cancelled => null,
            MovementMode.Walk => new((int)CampusAction.None, Room: room),
            MovementMode.Action => new(action, target == missing ? null : target, subject == missing ? null : subject, room),
            MovementMode.Observation when observing => new(action, target == missing ? null : target, subject == missing ? null : subject, room),
            _ => intent
        };
    }

    private int InvokeHost(nint state, int operation)
    {
        try
        {
            switch ((HostOperation)operation)
            {
                case HostOperation.ReadScript:
                    return ReadScript(state);
                case HostOperation.Report:
                    _problem ??= $"{AauLuaVm.Utf8(AauLuaVm.ReadBytes(state, 1))}: {AauLuaVm.Utf8(AauLuaVm.ReadBytes(state, 2))}";
                    return 0;
                case HostOperation.EncodeJson:
                    return AauLuaVm.EncodeJson(state);
                case HostOperation.DecodeJson:
                    return AauLuaVm.DecodeJson(state);
                default:
                    return InvokeGameplay(state, (HostOperation)operation);
            }
        }
        catch (Exception error)
        {
            AauLuaVm.Push(state, AauLuaVm.Utf8Value(error.Message));
            return -1;
        }
    }

    private int InvokeGameplay(nint state, HostOperation operation)
    {
        if (_class is null && operation == HostOperation.Character)
        {
            AauLuaVm.Push(state, new(false));
            return 1;
        }

        var runtime = _class ?? throw new InvalidOperationException("No AA2U class is active.");
        switch (operation)
        {
            case HostOperation.ReadClassJson:
                AauLuaVm.Push(state, new(runtime.Storage.ReadLuaJson(AauLuaVm.ReadBytes(state, 1))));
                return 1;
            case HostOperation.WriteClassJson:
                return WriteClassJson(state, runtime.Storage);
            case HostOperation.Character:
                var names = runtime.LuaCharacter(AauLuaVm.Integer(state, 1));
                AauLuaVm.Push(state, new(names is not null));
                if (names is null)
                    return 1;

                AauLuaVm.Push(state, new(names.Family));
                AauLuaVm.Push(state, new(names.Given));
                return 3;
            case HostOperation.Room:
                AauLuaVm.Push(state, new(runtime.LuaRoom(AauLuaVm.Integer(state, 1))));
                return 1;
            case HostOperation.ReadPoints:
                var axis = (AauRelationshipAxis)AauLuaVm.Integer(state, 3);
                if (!Enum.IsDefined(axis))
                    throw new InvalidDataException("Invalid AA2U relationship axis.");

                AauLuaVm.Push(state, new(runtime.LuaPoints(AauLuaVm.Integer(state, 1), AauLuaVm.Integer(state, 2), axis)));
                return 1;
            case HostOperation.WritePoints:
                runtime.SetLuaPoints(AauLuaVm.Integer(state, 1), AauLuaVm.Integer(state, 2),
                    [AauLuaVm.Float(state, 3), AauLuaVm.Float(state, 4), AauLuaVm.Float(state, 5), AauLuaVm.Float(state, 6), AauLuaVm.Float(state, 7)]);
                return 0;
            case HostOperation.Period:
                AauLuaVm.Push(state, new(runtime.LuaPeriod));
                return 1;
            case HostOperation.Activity:
                var activity = runtime.LuaActivity(AauLuaVm.Integer(state, 1));
                AauLuaVm.PushUnsigned(state, activity.Action);
                AauLuaVm.PushUnsigned(state, activity.Status);
                AauLuaVm.Push(state, new(activity.Target));
                AauLuaVm.PushUnsigned(state, activity.Room);
                return 4;
            case HostOperation.Trait:
                return PushWord(state, runtime.LuaTrait(AauLuaVm.Integer(state, 1), AauLuaVm.Integer(state, 2)));
            case HostOperation.Lover:
                return PushWord(state, runtime.LuaLover(AauLuaVm.Integer(state, 1), AauLuaVm.Integer(state, 2)));
            case HostOperation.EncounterCounter:
                var kind = (EncounterCounterKind)AauLuaVm.Integer(state, 3);
                if (kind is not (>= EncounterCounterKind.PairEncounters and <= EncounterCounterKind.VaginalRefusals))
                    return 0;

                int? counterWrite = AauLuaVm.ArgumentCount(state) > 3 ? AauLuaVm.Integer(state, 4) : null;
                var counter = runtime.LuaEncounterWord(AauLuaVm.Integer(state, 1), AauLuaVm.Integer(state, 2), kind, counterWrite);
                return counterWrite.HasValue ? 0 : PushWord(state, counter);
            case HostOperation.EncounterCompatibility:
                int? compatibilityWrite = AauLuaVm.ArgumentCount(state) > 2 ? AauLuaVm.Integer(state, 3) : null;
                var compatibility = runtime.LuaCompatibility(AauLuaVm.Integer(state, 1), AauLuaVm.Integer(state, 2), compatibilityWrite);
                return compatibilityWrite.HasValue ? 0 : PushWord(state, compatibility);
            case HostOperation.AddCard:
                runtime.AddModuleCard(AauLuaVm.Integer(state, 3), AauLuaVm.IsTrue(state, 2), AauLuaVm.Utf8(AauLuaVm.ReadBytes(state, 1)));
                return 0;
            case HostOperation.KickCard:
                runtime.RemoveModuleCard(AauLuaVm.Integer(state, 1));
                return 0;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }

    private static int PushWord(nint state, int? word)
    {
        if (word is not { } defined)
            return 0;

        AauLuaVm.PushUnsigned(state, defined);

        return 1;
    }

    private static int WriteClassJson(nint state, AauClassStorage storage)
    {
        try
        {
            storage.SetLuaJson(AauLuaVm.ReadBytes(state, 1), AauLuaVm.ReadBytes(state, 2));
            AauLuaVm.Push(state, new(true));
            return 1;
        }
        catch (JsonException error)
        {
            AauLuaVm.Push(state, default);
            AauLuaVm.Push(state, AauLuaVm.Utf8Value(error.Message));
            return 2;
        }
    }

    private int ReadScript(nint state)
    {
        string name = AauLuaVm.Utf8(AauLuaVm.ReadBytes(state, 1));
        string[] components = name.Split(['.', '/', '\\']);
        if (components.Any(component => string.IsNullOrEmpty(component) || component.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || component.Contains(':')))
            return 0;

        string relative = Path.Combine(components);
        foreach (var folder in _scriptFolders)
        {
            string? script = FindScript(folder, Path.Combine(relative, "init.lua")) ?? FindScript(folder, relative + ".lua");
            if (script is null)
                continue;

            AauLuaVm.Push(state, new(Encoding.Latin1.GetString(File.ReadAllBytes(script))));
            AauLuaVm.Push(state, AauLuaVm.Utf8Value(script));
            return 2;
        }

        if (!name.Equals(SupplementalScript, StringComparison.OrdinalIgnoreCase))
            return 0;

        AauLuaVm.Push(state, new(Encoding.Latin1.GetString(ReadEmbeddedScript(SupplementalResource))));
        AauLuaVm.Push(state, AauLuaVm.Utf8Value($"AAReborn/AA2U/{SupplementalScript}.lua"));

        return 2;
    }

    private static byte[] ReadEmbeddedScript(string resource)
    {
        using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)!;
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);

        return buffer.ToArray();
    }

    private static string? FindScript(string folder, string relative)
    {
        string path = Path.Combine(folder, relative);
        if (File.Exists(path))
            return path;

        foreach (string component in relative.Split(Path.DirectorySeparatorChar))
        {
            if (!Directory.Exists(folder))
                return null;

            folder = Directory.EnumerateFileSystemEntries(folder).FirstOrDefault(entry =>
                Path.GetFileName(entry).Equals(component, StringComparison.OrdinalIgnoreCase)) ?? "";
        }

        return File.Exists(folder) ? folder : null;
    }

    public void Dispose()
    {
        _vm.Dispose();
    }
}

internal sealed record AauLuaCall(AauValue Result, string? Problem);
