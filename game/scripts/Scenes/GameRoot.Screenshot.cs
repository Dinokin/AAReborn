using AAReborn.AssetLoading;
using AAReborn.Storage.Images;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private bool _screenshotPending;
    private Task<Error>? _screenshotWrite;

    private async void CaptureScreenshot()
    {
        if (_screenshotPending)
            return;

        _screenshotPending = true;
        Error result;

        try
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

            if (!IsInstanceValid(this) || !IsInsideTree())
                return;

            _screenshotWrite = ScreenshotFile.SaveAndDisposeAsync(GetViewport().GetTexture().GetImage(), Assets.Files);
            result = await _screenshotWrite;
        }
        finally
        {
            _screenshotWrite = null;
            _screenshotPending = false;
        }

        if (result != Error.Ok && IsInstanceValid(this) && IsInsideTree())
        {
            var message = $"Could not save the screenshot: {ErrorDescription(result)}.";
            ShowSaveError(message);
        }
    }
}