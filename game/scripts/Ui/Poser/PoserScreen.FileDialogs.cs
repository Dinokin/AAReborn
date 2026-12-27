using AAReborn.Storage.Poser;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static bool IsFileError(Exception error) => PoserAssetSource.IsFileError(error);

    private void PickFile(string caption, string[] filters, Action<string> selected, FileDialog.FileModeEnum mode = FileDialog.FileModeEnum.OpenFile)
    {
        ShowFileDialog(CreateFileDialog(caption, filters, mode), selected);
    }

    private void ShowFileDialog(FileDialog dialog, Action<string> selected)
    {
        if (dialog.FileMode == FileDialog.FileModeEnum.OpenDir)
        {
            dialog.DirSelected += SelectDirectory;
            dialog.PopupCenteredRatio(.7f);
        }
        else
        {
            EditorDialogs.ShowFileDialog(dialog, path => TryFileAction(selected, path));
        }

        void SelectDirectory(string folder)
        {
            dialog.QueueFree();
            TryFileAction(selected, folder);
        }
    }

    private FileDialog CreateFileDialog(string caption, string[] filters, FileDialog.FileModeEnum mode)
    {
        EndInteraction();

        return EditorDialogs.CreateFileDialog(this, caption, filters, mode);
    }

    private void TryFileAction(Action<string> selected, string path)
    {
        try
        {
            selected(path);
        }
        catch (Exception error) when (IsFileError(error))
        {
            Notice(error.Message);
        }
    }
}