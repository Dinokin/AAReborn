using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using AAReborn.Gameplay.Class;

namespace AAReborn.Formats.Original.ClassSaves;

internal enum ClassHeaderNameField
{
    University,
    Club
}

internal sealed record InvalidClassHeaderName(ClassHeaderNameField Field, string Name);

internal static partial class ClassSaveFile
{
    internal const int UniversityNameBytes = 64;
    private const int ClassNumberBytes = 16;
    internal const int ClubNameBytes = 24;
    private const int ClubCount = 8;
    private const int ClassHeaderBytes = 317;
    private const int BoyCountOffset = 100;
    private const int GirlCountOffset = 104;
    private const int PlaytimeHoursOffset = 108;
    private const int PlaytimeMinutesOffset = 110;
    private const int PlaytimeSecondsOffset = 112;
    private const int MinutesPerHour = 60;
    private const int SecondsPerMinute = 60;
    private const int SecondsPerHour = MinutesPerHour * SecondsPerMinute;
    private const int MillisecondsPerSecond = 1000;
    private const long MaximumPlaytimeMs = 0xd65cb580L;
    private const int ClubsOffset = 114;
    private const int ClubRecordBytes = 25;
    private const int HeaderInitialFlagOffset = 314;
    private const int LegacyFooterBytes = 2;
    private const int CurrentFooterBytes = 3;
    private const int MaximumCycleDay = 42;
    private const int ShiftJisCodePage = 932;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)!;

    internal static bool HasInitialDay(NativeClassState native) => BinaryPrimitives.ReadInt32LittleEndian(native.Header) == CurrentVersion && native.Header[HeaderInitialFlagOffset] != 0;

    private static byte[] HeaderForWrite(ClassData classDetails)
    {
        if (classDetails.NativeState is not { } native)
            return CreateHeader(classDetails);

        // DEVIATION: original upgrades version 100 on save; now version 100 is retained while all history fits. Reason: preserve existing saves byte-for-byte when possible.
        if (BinaryPrimitives.ReadInt32LittleEndian(native.Header) != LegacyVersion || !RequiresCurrentHistory(classDetails.Progress))
            return (byte[])native.Header.Clone();

        var header = new byte[ClassHeaderBytes];
        native.Header.AsSpan(0, HeaderInitialFlagOffset).CopyTo(header);
        native.Header.AsSpan(HeaderInitialFlagOffset).CopyTo(header.AsSpan(HeaderInitialFlagOffset + sizeof(byte)));
        BinaryPrimitives.WriteInt32LittleEndian(header, CurrentVersion);

        return header;
    }

    private static bool RequiresCurrentHistory(ClassProgress? progress)
    {
        if (progress is null)
            return false;

        foreach (MemberProgress member in progress.Members.Values)
        {
            foreach ((int historyType, HistoryProgress[] entries) in member.Memory.History)
            {
                if (historyType >= NativeStatusLayout.LegacyHistoryTypeCount && entries.Length > 0)
                    return true;
            }
        }

        return false;
    }

    private static byte[] CreateHeader(ClassData classDetails)
    {
        var header = new byte[ClassHeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, CurrentVersion);
        WriteText(header.AsSpan(sizeof(int), UniversityNameBytes), classDetails.University);
        WriteText(header.AsSpan(sizeof(int) + UniversityNameBytes, ClassNumberBytes), classDetails.Year.ToString(CultureInfo.InvariantCulture));
        WriteText(header.AsSpan(sizeof(int) + UniversityNameBytes + ClassNumberBytes, ClassNumberBytes), classDetails.ClassNumber.ToString(CultureInfo.InvariantCulture));

        for (var index = 0; index < classDetails.Clubs.Count; index++)
        {
            int offset = ClubsOffset + index * ClubRecordBytes;
            Club club = classDetails.Clubs[index];
            WriteText(header.AsSpan(offset, ClubNameBytes), club.Name);
            header[offset + ClubNameBytes] = (byte)club.Category;
        }

        header[HeaderInitialFlagOffset] = 1;

        return header;
    }

    private static void UpdateHeader(Span<byte> header, ClassData classDetails, long playtimeMs, int version)
    {
        if (version == CurrentVersion && classDetails.Progress is { } progress && header[HeaderInitialFlagOffset] != 0 != progress.InitialDay)
            header[HeaderInitialFlagOffset] = progress.InitialDay ? (byte)1 : (byte)0;

        int boys = classDetails.Roster.Values.Count(static member => member.Gender == 0);
        BinaryPrimitives.WriteInt32LittleEndian(header[BoyCountOffset..], boys);
        BinaryPrimitives.WriteInt32LittleEndian(header[GirlCountOffset..], classDetails.Roster.Count - boys);
        long seconds = Math.Clamp(playtimeMs, 0, MaximumPlaytimeMs) / MillisecondsPerSecond;
        BinaryPrimitives.WriteUInt16LittleEndian(header[PlaytimeHoursOffset..], (ushort)(seconds / SecondsPerHour));
        BinaryPrimitives.WriteUInt16LittleEndian(header[PlaytimeMinutesOffset..], (ushort)(seconds / SecondsPerMinute % MinutesPerHour));
        BinaryPrimitives.WriteUInt16LittleEndian(header[PlaytimeSecondsOffset..], (ushort)(seconds % SecondsPerMinute));
        header[^2] = (byte)classDetails.CycleDay;
        header[^1] = (byte)classDetails.Weekday;
    }

    private static string ReadText(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);

        return ShiftJis.GetString(end < 0 ? bytes : bytes[..end]);
    }

    private static int ReadNumber(ReadOnlySpan<byte> bytes)
    {
        string text = ReadText(bytes);

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is >= 1 and <= ClassData.MaximumClassNumber ? number : throw new InvalidDataException("Invalid class year or number.");
    }

    internal static InvalidClassHeaderName? ValidateHeaderNames(ClassData classDetails)
    {
        if (!FitsHeaderText(classDetails.University, UniversityNameBytes))
            return new InvalidClassHeaderName(ClassHeaderNameField.University, classDetails.University);

        foreach (Club club in classDetails.Clubs)
        {
            if (!FitsHeaderText(club.Name, ClubNameBytes))
                return new InvalidClassHeaderName(ClassHeaderNameField.Club, club.Name);
        }

        return null;
    }

    private static bool FitsHeaderText(string fieldText, int fieldBytes) => HeaderTextBytes(fieldText) < fieldBytes;

    internal static int? HeaderTextBytes(string fieldText)
    {
        try
        {
            return fieldText.Contains('\0') ? null : ShiftJis.GetByteCount(fieldText);
        }
        catch (EncoderFallbackException)
        {
            return null;
        }
    }

    private static void WriteText(Span<byte> bytes, string fieldText)
    {
        if (!FitsHeaderText(fieldText, bytes.Length))
            throw new InvalidDataException("Class or club name exceeds the native AA2 save limits.");

        ShiftJis.GetBytes(fieldText, bytes);
    }
}