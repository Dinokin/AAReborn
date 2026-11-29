using System.Text.Json;

namespace AAReborn.Storage.Installation;

internal sealed record InstallationReplacement(string Pending, string Destination, string Backup)
{
    internal void Record(string journal)
    {
        string stagedJournal = journal + ".tmp";
        using (var stream = File.Create(stagedJournal))
        {
            JsonSerializer.Serialize(stream, this);
            stream.Flush(flushToDisk: true);
        }
        File.Move(stagedJournal, journal, overwrite: true);
    }

    internal bool IsPublished(IInstallationFiles files)
    {
        return files.FileExists(Backup) && files.FileExists(Destination) && !files.FileExists(Pending);
    }

    internal static void Recover(IInstallationFiles files, string journal)
    {
        if (!File.Exists(journal))
            return;

        var replacement = JsonSerializer.Deserialize<InstallationReplacement>(File.ReadAllBytes(journal))
            ?? throw new InvalidDataException("Invalid file replacement record.");
        bool destinationExists = files.FileExists(replacement.Destination);
        if (files.FileExists(replacement.Backup))
        {
            if (!destinationExists)
                files.MoveFile(replacement.Backup, replacement.Destination);
            else if (files.FileExists(replacement.Pending))
                throw new IOException($"The destination has changed during replacement: {replacement.Destination}");
            else
                files.DeleteFile(replacement.Backup);
        }
        else if (!destinationExists)
        {
            throw new IOException($"Could not recover the previous file: {replacement.Destination}");
        }

        files.DeleteFile(replacement.Pending);
        File.Delete(journal);
    }
}
