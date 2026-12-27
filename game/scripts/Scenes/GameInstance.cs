using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Scenes;

public partial class GameInstance : Node
{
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

        InstallationLocation location = DesktopInstallationFiles.ResolveInstallation(Path.GetDirectoryName(OS.GetExecutablePath())!);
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
}