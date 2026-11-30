using System.Text.Json;
using Godot;
using File = System.IO.File;
using AAReborn.AssetLoading;
using AAReborn.Settings;
using AAReborn.Storage.Installation;

namespace AAReborn.Scenes;

internal sealed record InstallationLocation(string? Directory, string Error);

public partial class GameInstance : Node
{
    private const string ConfigFileName = "config.json";
    private const string ChooseFolder = "Choose the AA2 folder that contains the data folder.";

    public override void _EnterTree()
    {
        if (OS.HasFeature("android"))
        {
            try
            {
                Assets.ConfigureFiles(AndroidInstallationFiles.Restore(), ChooseFolder);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
            {
                Assets.ConfigureFiles(null, error.Message);
            }

            return;
        }

        string executableDirectory = Path.GetDirectoryName(OS.GetExecutablePath())!;
        var location = ResolveInstallation(executableDirectory);
        Assets.ConfigureFiles(location.Directory is { } directory ? new DesktopInstallationFiles(directory) : null, location.Error);
    }

    internal static string? OpenAndroidFolder(string treeUri)
    {
        try
        {
            var files = new AndroidInstallationFiles(treeUri);
            Assets.Instance.Open(files);
            if (Assets.Instance.OpenedFiles != files)
                return Assets.Instance.LastError;

            GameSettings.Instance.LoadInstallationSettings();

            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            return error.Message;
        }
    }

    internal static InstallationLocation ResolveInstallation(string executableDirectory)
    {
        string configPath = Path.Combine(executableDirectory, ConfigFileName);
        try
        {
            using var config = JsonDocument.Parse(File.ReadAllText(configPath));
            if (config.RootElement.ValueKind != JsonValueKind.Object ||
                !config.RootElement.TryGetProperty("dataPath", out var pathElement) ||
                pathElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(pathElement.GetString()))
            {
                return new(null, $"Set the path to the original AA2 data folder in {ConfigFileName}. Expected a JSON property named dataPath.");
            }

            return new(Path.GetFullPath(pathElement.GetString()!, executableDirectory), "");
        }
        catch (FileNotFoundException)
        {
            string dataDirectory = Path.Combine(executableDirectory, "data");
            if (!Directory.Exists(dataDirectory))
            {
                return new(null, $"Neither {ConfigFileName} nor the AA2 data folder was found beside the executable.\nPlace the original game's data folder at {dataDirectory}, or create {configPath} with a dataPath string pointing to it.");
            }

            return new(dataDirectory, "");
        }
        catch (JsonException)
        {
            return new(null, $"Could not read {configPath}. Make sure it contains valid JSON with a dataPath string.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(null, $"Could not read the AA2 data folder path from {configPath}: {exception.Message}");
        }
    }
}
