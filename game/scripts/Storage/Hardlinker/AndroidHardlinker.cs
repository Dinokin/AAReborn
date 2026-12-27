using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Storage.Hardlinker;

internal static class AndroidHardlinker
{
    private const string Service = "net.areab7r.aareborn.hardlinker.TransferService";

    internal static void Discard()
    {
        using JavaClass service = JavaClassWrapper.Wrap(Service);
        service.Call("discard");
    }

    internal static TransferStatus Execute(Command command = Command.Progress)
    {
        using JavaClass service = JavaClassWrapper.Wrap(Service);
        using GodotObject activity = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();

        string reply;

        switch (command)
        {
            case Command.Check:
                reply = service.Call("check", activity, Assets.Files.Identity).AsString();

                break;
            case Command.Begin:
                reply = service.Call("begin", activity, Assets.Files.Identity).AsString();

                break;
            case Command.Progress:
                reply = service.Call("progress", activity, Assets.Files.Identity).AsString();

                break;
            case Command.Cancel:
                service.Call("cancel", activity);

                return new TransferStatus(TransferPhase.Cancelling, "");
            default:
                throw new ArgumentOutOfRangeException(nameof(command));
        }

        if (string.IsNullOrEmpty(reply))
            return new TransferStatus(TransferPhase.Idle, "");

        string[] fields = reply.Split('|', 3);

        return new TransferStatus(Enum.Parse<TransferPhase>(fields[0], true), fields[1], fields.Length == 3 && int.TryParse(fields[2], out int percent) ? percent : -1);
    }

    internal enum Command
    {
        Progress,
        Check,
        Begin,
        Cancel
    }
}