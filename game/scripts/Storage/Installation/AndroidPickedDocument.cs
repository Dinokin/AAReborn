using System.Buffers;
using Godot;

namespace AAReborn.Storage.Installation;

internal static class AndroidPickedDocument
{
    internal static FileStream OpenRead(string source, string name)
    {
        using GodotObject resolver = ContentResolver();
        using GodotObject uri = ParseDocument(source);

        return AndroidDocuments.OpenRead(resolver, uri, name);
    }

    internal static byte[] ReadAllBytes(string source, string name)
    {
        using FileStream input = OpenRead(source, name);

        if (!input.CanSeek)
            return ReadUnseekable(input);

        long length = input.Length;

        if (length > Array.MaxLength)
            throw new InvalidDataException($"'{name}' is too large to read.");

        var bytes = new byte[(int)length];
        input.ReadExactly(bytes);

        return bytes;
    }

    private static byte[] ReadUnseekable(Stream input)
    {
        const int blockSize = 64 * 1024;
        var blocks = new List<byte[]>();
        var length = 0;

        try
        {
            while (true)
            {
                byte[] block = ArrayPool<byte>.Shared.Rent(blockSize);
                blocks.Add(block);
                int read = input.ReadAtLeast(block.AsSpan(0, blockSize), blockSize, false);

                if (read > Array.MaxLength - length)
                    throw new InvalidDataException("The document is too large to read.");

                length += read;

                if (read < blockSize)
                    break;
            }

            byte[] result = GC.AllocateUninitializedArray<byte>(length);
            var offset = 0;

            foreach (byte[] block in blocks)
            {
                int count = Math.Min(length - offset, blockSize);
                block.AsSpan(0, count).CopyTo(result.AsSpan(offset));
                offset += count;
            }

            return result;
        }
        finally
        {
            foreach (byte[] block in blocks)
                ArrayPool<byte>.Shared.Return(block);
        }
    }

    internal static string DisplayName(string source)
    {
        using GodotObject resolver = ContentResolver();
        using GodotObject uri = ParseDocument(source);

        using GodotObject? cursor = resolver.Call("query", uri, new[]
        {
            "_display_name"
        }, "", Array.Empty<string>(), "").AsGodotObject();

        if (cursor is not null)
            try
            {
                if (cursor.Call("moveToFirst").AsBool() && cursor.Call("getString", 0).AsString() is { Length: > 0 } name)
                    return name;
            }
            finally
            {
                cursor.Call("close");
            }

        return Path.GetFileName(Uri.UnescapeDataString(source));
    }

    private static GodotObject ContentResolver()
    {
        using GodotObject activity = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();

        return activity.Call("getContentResolver").AsGodotObject();
    }

    private static GodotObject ParseDocument(string source)
    {
        using JavaClass uriClass = JavaClassWrapper.Wrap("android.net.Uri");

        return uriClass.Call("parse", source).AsGodotObject();
    }

    internal static void PersistReadAccess(string source)
    {
        const int grantReadUriPermission = 1;
        using GodotObject resolver = ContentResolver();
        using GodotObject uri = ParseDocument(source);
        resolver.Call("takePersistableUriPermission", uri, grantReadUriPermission);
        using JavaObject? failure = JavaClassWrapper.GetException();

        if (failure is not null)
            throw new UnauthorizedAccessException("Android could not retain read access to this linked model.");
    }
}