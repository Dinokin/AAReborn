using AAReborn.Formats.AA2U;
using Microsoft.Win32.SafeHandles;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Storage;

internal static class PoseFiles
{
    // Godot appends unmatched extensions to the entire document URI.
    internal static string[] SaveFilters => OperatingSystem.IsAndroid() ? ["* ; Pose ; application/octet-stream"] : ["*.pose ; Pose"];

    internal static bool HasEmbeddedPose(string path)
    {
        try
        {
            using SafeFileHandle file = File.OpenHandle(path);
            Span<byte> marker = stackalloc byte[AauPhotoPose.MarkerLength];
            long length = RandomAccess.GetLength(file);

            return length >= AauPhotoPose.PngTrailerBytes && RandomAccess.Read(file, marker, length - marker.Length) == marker.Length && AauPhotoPose.IsPoseMarker(marker);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static AauPhotoPose.Source ReadSource(string path)
    {
        using FileAccess file = FileAccess.Open(path, FileAccess.ModeFlags.Read) ?? throw new IOException($"Could not open the pose or scene ({FileAccess.GetOpenError()}).");

        return AauPhotoPose.ReadSource(file);
    }

    internal static string Save(AauPhotoPose pose, string path)
    {
        if (path.StartsWith("content://", StringComparison.Ordinal))
        {
            // DEVIATION: desktop saves replace a sibling file. Android grants access only to the selected document.
            using var buffer = new MemoryStream();
            pose.Write(buffer);
            using FileAccess destination = FileAccess.Open(path, FileAccess.ModeFlags.Write) ?? throw new IOException($"Could not save the pose ({FileAccess.GetOpenError()}).");

            if (!destination.StoreBuffer(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)))
                throw new IOException($"Could not save the pose ({destination.GetError()}).");

            return path;
        }

        if (!path.EndsWith(".pose", StringComparison.OrdinalIgnoreCase))
            path += ".pose";

        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            using (FileStream file = File.Open(temporary, FileMode.CreateNew, System.IO.FileAccess.Write))
            {
                pose.Write(file);
            }

            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }

        return path;
    }
}