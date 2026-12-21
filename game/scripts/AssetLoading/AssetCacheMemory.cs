using System.Buffers.Text;
using Godot;

namespace AAReborn.AssetLoading;

internal static class AssetCacheMemory
{
    private const int ReserveDivisor = 4;
    private const int SurplusDivisor = 4;
    private const int MinimumReserveMiB = 512;
    private const int BytesPerKiB = 1024;
    private const int KiBPerMiB = 1024;

    internal static int BudgetMiB()
    {
        if (OperatingSystem.IsWindows())
        {
            using Godot.Collections.Dictionary memory = OS.GetMemoryInfo();

            // Godot reports the Windows commit limit under "available".
            return BudgetMiB(memory["physical"].AsInt64() / BytesPerKiB, memory["free"].AsInt64() / BytesPerKiB);
        }

        try
        {
            // Linux and Android include reclaimable filesystem pages in MemAvailable.
            using var file = new FileStream("/proc/meminfo", FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite, 1);
            Span<byte> header = stackalloc byte[512];
            ReadOnlySpan<byte> fields = header[..file.Read(header)];

            return BudgetMiB(ReadKiB(fields, "MemTotal:"u8), ReadKiB(fields, "MemAvailable:"u8));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static long ReadKiB(ReadOnlySpan<byte> fields, ReadOnlySpan<byte> label)
    {
        int start = fields.IndexOf(label);

        if (start < 0)
            return 0;

        return Utf8Parser.TryParse(fields[(start + label.Length)..].TrimStart((byte)' '), out long kibibytes, out _) ? kibibytes : 0;
    }

    internal static int BudgetMiB(long physicalKiB, long availableKiB)
    {
        if (physicalKiB <= 0)
            return 0;

        long reserve = Math.Max(MinimumReserveMiB, physicalKiB / KiBPerMiB / ReserveDivisor);

        return (int)Math.Max(0, (availableKiB / KiBPerMiB - reserve) / SurplusDivisor);
    }
}