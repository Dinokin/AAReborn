using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Storage.Installation;
using Godot;
using File = System.IO.File;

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
        InstallationLocation location = ResolveInstallation(executableDirectory);
        Assets.ConfigureFiles(location.Directory is { } directory ? new DesktopInstallationFiles(directory) : null, location.Error);
    }

    internal static async Task<string?> OpenAndroidFolderAsync(string treeUri)
    {
        try
        {
            return await Assets.Instance.OpenAsync(new AndroidInstallationFiles(treeUri));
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
            string? dataPath = config.RootElement.ValueKind == JsonValueKind.Object && config.RootElement.TryGetProperty("dataPath", out JsonElement pathElement) && pathElement.ValueKind == JsonValueKind.String ? pathElement.GetString() : null;

            if (string.IsNullOrWhiteSpace(dataPath))
                return new InstallationLocation(null, $"Set the path to the original AA2 data folder in {ConfigFileName}. Expected a JSON property named dataPath.");

            return new InstallationLocation(Path.GetFullPath(dataPath, executableDirectory), "");
        }
        catch (FileNotFoundException)
        {
            string dataDirectory = Path.Combine(executableDirectory, "data");

            if (!Directory.Exists(dataDirectory))
                return new InstallationLocation(null, $"Neither {ConfigFileName} nor the AA2 data folder was found beside the executable.\nPlace the original game's data folder at {dataDirectory}, or create {configPath} with a dataPath string pointing to it.");

            return new InstallationLocation(dataDirectory, "");
        }
        catch (JsonException)
        {
            return new InstallationLocation(null, $"Could not read {configPath}. Make sure it contains valid JSON with a dataPath string.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new InstallationLocation(null, $"Could not read the AA2 data folder path from {configPath}: {exception.Message}");
        }
    }
}