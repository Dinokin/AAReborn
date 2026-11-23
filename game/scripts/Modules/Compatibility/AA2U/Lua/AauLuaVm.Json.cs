using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AAReborn.Modules.Compatibility.AA2U.Lua;

internal sealed partial class AauLuaVm
{
    private const int JsonStackSlots = 3;

    private enum LuaJsonType
    {
        None = -1,
        Nil = 0,
        Boolean = 1,
        Number = 3,
        String = 4,
        Table = 5
    }

    internal static int EncodeJson(nint state)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
            WriteJson(state, 1, writer, []);

        Push(state, new(AauClassStorage.ExpandLuaJsonBytes(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length))));

        return 1;
    }

    internal static int DecodeJson(nint state)
    {
        string json = JsonEscapes().Replace(ReadBytes(state, 1), ExpandUnicodeEscape);
        using var document = JsonDocument.Parse(json);
        PushJson(state, document.RootElement);

        return 1;
    }

    private static string ExpandUnicodeEscape(Match escape)
    {
        if (escape.Length == 2)
            return escape.Value;

        // Lua keeps literal string bytes and expands escaped Unicode as UTF-8.
        using var document = JsonDocument.Parse($"\"{escape.Value}\"");
        string character = document.RootElement.GetString()!;

        return character[0] <= 0x7f ? escape.Value : Utf8Value(character).String;
    }

    private static void WriteJson(nint state, int index, Utf8JsonWriter writer, HashSet<nint> tables)
    {
        switch (JsonTypeAt(state, index))
        {
            case LuaJsonType.None:
            case LuaJsonType.Nil:
                writer.WriteNullValue();
                break;
            case LuaJsonType.Boolean:
                writer.WriteBooleanValue(IsTrue(state, index));
                break;
            case LuaJsonType.Number:
                // AA2U's Lua JSON formatting uses fourteen significant digits.
                writer.WriteRawValue(Number(state, index, 0).ToString("g14", CultureInfo.InvariantCulture));
                break;
            case LuaJsonType.String:
                writer.WriteStringValue(ReadBytes(state, index));
                break;
            case LuaJsonType.Table:
                WriteJsonTable(state, index, writer, tables);
                break;
            default:
                throw new InvalidDataException("JSON requires a nil, boolean, number, string, or table.");
        }
    }

    private static void WriteJsonTable(nint state, int index, Utf8JsonWriter writer, HashSet<nint> tables)
    {
        RequireJsonStack(state);
        nint table = JsonTablePointer(state, index);
        if (!tables.Add(table))
            throw new InvalidDataException("A circular Lua table cannot be encoded as JSON.");

        var first = GetJsonArrayItem(state, index, 1);
        SetTop(state, Top(state) - 1);
        PushNil(state);
        if (NextJsonItem(state, index) == 0)
        {
            writer.WriteStartArray();
            writer.WriteEndArray();
        }
        else if (first == LuaJsonType.Nil)
        {
            WriteJsonObject(state, index, writer, tables);
        }
        else
        {
            WriteJsonArray(state, index, writer, tables);
        }

        tables.Remove(table);
    }

    private static void WriteJsonObject(nint state, int index, Utf8JsonWriter writer, HashSet<nint> tables)
    {
        writer.WriteStartObject();
        do
        {
            if (JsonTypeAt(state, -2) != LuaJsonType.String)
                throw new InvalidDataException("JSON object keys must be strings.");

            writer.WritePropertyName(ReadBytes(state, -2));
            WriteJson(state, Top(state), writer, tables);
            SetTop(state, Top(state) - 1);
        }
        while (NextJsonItem(state, index) != 0);

        writer.WriteEndObject();
    }

    private static void WriteJsonArray(nint state, int index, Utf8JsonWriter writer, HashSet<nint> tables)
    {
        int count = 0;
        do
        {
            if (JsonTypeAt(state, -2) != LuaJsonType.Number)
                throw new InvalidDataException("JSON array keys must be numeric.");

            count++;
            SetTop(state, Top(state) - 1);
        }
        while (NextJsonItem(state, index) != 0);

        writer.WriteStartArray();
        for (int item = 1; item <= count; item++)
        {
            if (GetJsonArrayItem(state, index, item) == LuaJsonType.Nil)
                throw new InvalidDataException("A sparse Lua table cannot be encoded as a JSON array.");

            WriteJson(state, Top(state), writer, tables);
            SetTop(state, Top(state) - 1);
        }

        writer.WriteEndArray();
    }

    private static void PushJson(nint state, JsonElement element)
    {
        RequireJsonStack(state);
        switch (element.ValueKind)
        {
            case JsonValueKind.Array:
                CreateJsonTable(state, element.GetArrayLength(), 0);
                int array = Top(state);
                int index = 1;
                foreach (var item in element.EnumerateArray())
                {
                    PushJson(state, item);
                    SetJsonArrayItem(state, array, index++);
                }
                break;
            case JsonValueKind.Object:
                CreateJsonTable(state, 0, 0);
                int table = Top(state);
                foreach (var property in element.EnumerateObject())
                {
                    Push(state, new(property.Name));
                    PushJson(state, property.Value);
                    SetJsonTableItem(state, table);
                }
                break;
            case JsonValueKind.Number:
                if (element.TryGetInt64(out long integer))
                    PushInteger(state, integer);
                else
                    PushNumber(state, element.GetDouble());
                break;
            case JsonValueKind.String:
                Push(state, new(element.GetString()!));
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
                PushBoolean(state, element.GetBoolean() ? 1 : 0);
                break;
            case JsonValueKind.Null:
                PushNil(state);
                break;
            default:
                throw new InvalidDataException("Unsupported JSON value.");
        }
    }

    private static void RequireJsonStack(nint state)
    {
        if (CheckJsonStack(state, JsonStackSlots) == 0)
            throw new InvalidDataException("Lua JSON conversion exceeded the Lua stack limit.");
    }

    [GeneratedRegex("""\\u(?:d[89ab][0-9a-f]{2}\\ud[c-f][0-9a-f]{2}|[0-9a-f]{4})|\\.""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex JsonEscapes();

    [DllImport(Library, EntryPoint = "lua_type", CallingConvention = CallingConvention.Cdecl)]
    private static extern LuaJsonType JsonTypeAt(nint state, int index);

    [DllImport(Library, EntryPoint = "lua_topointer", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint JsonTablePointer(nint state, int index);

    [DllImport(Library, EntryPoint = "lua_checkstack", CallingConvention = CallingConvention.Cdecl)]
    private static extern int CheckJsonStack(nint state, int slots);

    [DllImport(Library, EntryPoint = "lua_next", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NextJsonItem(nint state, int index);

    [DllImport(Library, EntryPoint = "lua_createtable", CallingConvention = CallingConvention.Cdecl)]
    private static extern void CreateJsonTable(nint state, int arrayCapacity, int objectCapacity);

    [DllImport(Library, EntryPoint = "lua_rawgeti", CallingConvention = CallingConvention.Cdecl)]
    private static extern LuaJsonType GetJsonArrayItem(nint state, int table, long index);

    [DllImport(Library, EntryPoint = "lua_rawseti", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SetJsonArrayItem(nint state, int table, long index);

    [DllImport(Library, EntryPoint = "lua_rawset", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SetJsonTableItem(nint state, int table);
}
