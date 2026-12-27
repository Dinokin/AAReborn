using AAReborn.AssetLoading;
using Godot;
using Godot.Collections;

namespace AAReborn.Storage.Logging;

internal sealed partial class GodotLog : Logger
{
    public override void _LogMessage(string message, bool error)
    {
        Assets.Log?.Write(message.TrimEnd(), error ? "Error" : "Godot");
    }

    public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType, Array<ScriptBacktrace> scriptBacktraces)
    {
        string subject = (ErrorType)errorType switch
        {
            ErrorType.Warning => "Warning",
            ErrorType.Error => "Error",
            ErrorType.Script => "Script error",
            ErrorType.Shader => "Shader error",
            _ => "Godot"
        };

        if (Assets.Log is not { } log)
            return;

        string message = rationale.Length == 0 ? code : rationale;

        // Godot already includes the managed exception stack. Its extra backtrace starts in the reporting bridge.
        if (function.Contains("Godot.NativeInterop.ExceptionUtils.Log", StringComparison.Ordinal) && message.Contains("\n   at ", StringComparison.Ordinal))
        {
            log.Write(message, subject);

            return;
        }

        log.Write($"{message} ({file}:{line} {function})", subject);

        foreach (ScriptBacktrace trace in scriptBacktraces)
        {
            string formatted = trace.Format();

            if (formatted.Length != 0)
                log.Write(formatted, subject);
        }
    }
}