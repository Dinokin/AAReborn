namespace AAReborn.Storage.Hardlinker;

internal enum TransferPhase
{
    Idle,
    Checking,
    Available,
    Downloading,
    Waiting,
    Cancelling,
    Complete,
    Cancelled,
    Failed
}

internal sealed record TransferStatus(TransferPhase Phase, string Message, int Percent = -1)
{
    internal bool Active => Phase is TransferPhase.Checking or TransferPhase.Downloading or TransferPhase.Waiting or TransferPhase.Cancelling;
}