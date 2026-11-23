using System.Runtime.InteropServices;
using System.Text;
using AAReborn.Formats.AA2U;

namespace AAReborn.Modules.Compatibility.AA2U.Lua;

internal sealed partial class AauLuaVm : IDisposable
{
    private const string Library = "lua55";
    private const int LuaOk = 0;
    private const int LuaVersion = 505;
    private static readonly Lazy<nint> BundledLibrary = new(LoadBundledLibrary);
    private readonly List<LuaFunction> _callbacks = [];
    private nint _state;

    static AauLuaVm()
    {
        // Godot can load the managed assembly from a stream, so it has no path for native probing.
        NativeLibrary.SetDllImportResolver(typeof(AauLuaVm).Assembly, ResolveLibrary);
    }

    internal AauLuaVm()
    {
        if (Version(0) != LuaVersion)
            throw new InvalidDataException("The bundled library must use the Lua 5.5 API.");

        _state = Create();
        if (_state == 0)
            throw new InvalidDataException("Could not initialize Lua 5.5.1.");

        OpenLibraries(_state, ~0, 0);
    }

    private static nint ResolveLibrary(string name, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        return name == Library ? BundledLibrary.Value : 0;
    }

    private static nint LoadBundledLibrary()
    {
        string filename = OperatingSystem.IsWindows() ? Library + ".dll" : $"lib{Library}.so";
        return NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, filename));
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int LuaFunction(nint state);

    internal delegate int Callback(nint state, int operation);

    internal void Register(string name, Callback callback, int operation)
    {
        int Invoke(nint state)
        {
            int results = callback(state, operation);
            bool succeeded = results >= 0;
            int count = succeeded ? results : 1;
            // The Lua wrapper raises the error after returning from managed code.
            PushBoolean(state, succeeded ? 1 : 0);
            Rotate(state, -count - 1, 1);

            return count + 1;
        }

        LuaFunction function = Invoke;
        _callbacks.Add(function);
        PushClosure(_state, function, 0);
        SetGlobal(_state, name);
    }

    internal void Execute(byte[] script, string name)
    {
        int top = Top(_state);
        try
        {
            Check(LoadBuffer(_state, script, (nuint)script.Length, name, "t"));
            Check(ProtectedCall(_state, 0, 0, 0, 0, 0));
        }
        finally
        {
            SetTop(_state, top);
        }
    }

    internal AauValue Call(string function, AauValueType result, params AauValue[] arguments)
    {
        int top = Top(_state);
        try
        {
            GetGlobal(_state, function);
            foreach (var argument in arguments)
                Push(_state, argument);

            Check(ProtectedCall(_state, arguments.Length, result == AauValueType.Invalid ? 0 : 1, 0, 0, 0));

            return result switch
            {
                AauValueType.Integer => new(Integer(_state, -1)),
                AauValueType.Boolean => new(Boolean(_state, -1) != 0),
                AauValueType.Float => new((float)Number(_state, -1, 0)),
                AauValueType.String => new(ReadBytes(_state, -1)),
                AauValueType.Invalid => default,
                _ => throw new ArgumentOutOfRangeException(nameof(result))
            };
        }
        finally
        {
            SetTop(_state, top);
        }
    }

    private void Check(int status)
    {
        if (status != LuaOk)
            throw new InvalidDataException(Utf8(ReadBytes(_state, -1)));
    }

    internal static int Integer(nint state, int index)
    {
        return unchecked((int)Integer64(state, index, 0));
    }

    internal static bool IsTrue(nint state, int index)
    {
        return Boolean(state, index) != 0;
    }

    internal static int ArgumentCount(nint state)
    {
        return Top(state);
    }

    internal static void PushUnsigned(nint state, int word)
    {
        PushInteger(state, unchecked((uint)word));
    }

    internal static float Float(nint state, int index)
    {
        return (float)Number(state, index, 0);
    }

    internal static string ReadBytes(nint state, int index)
    {
        nint text = StringPointer(state, index, out nuint length);
        if (text == 0 || length == 0)
            return "";

        var bytes = new byte[checked((int)length)];
        Marshal.Copy(text, bytes, 0, bytes.Length);

        return Encoding.Latin1.GetString(bytes);
    }

    internal static string Utf8(string bytes)
    {
        return Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(bytes));
    }

    internal static AauValue Utf8Value(string text)
    {
        return new(Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(text)));
    }

    internal static void Push(nint state, AauValue argument)
    {
        switch (argument.Type)
        {
            case AauValueType.Integer:
                PushInteger(state, argument.Integer);
                break;
            case AauValueType.Boolean:
                PushBoolean(state, argument.Boolean ? 1 : 0);
                break;
            case AauValueType.Float:
                PushNumber(state, argument.Float);
                break;
            case AauValueType.String:
                byte[] bytes = Encoding.Latin1.GetBytes(AauClassStorage.Narrow(argument.String));
                PushString(state, bytes, (nuint)bytes.Length);
                break;
            case AauValueType.Invalid:
                PushNil(state);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(argument));
        }
    }

    public void Dispose()
    {
        if (_state == 0)
            return;

        Close(_state);
        _state = 0;
        _callbacks.Clear();
    }

    [DllImport(Library, EntryPoint = "lua_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern double Version(nint state);

    [DllImport(Library, EntryPoint = "luaL_newstate", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint Create();

    [DllImport(Library, EntryPoint = "luaL_openselectedlibs", CallingConvention = CallingConvention.Cdecl)]
    private static extern void OpenLibraries(nint state, int load, int preload);

    [DllImport(Library, EntryPoint = "luaL_loadbufferx", CallingConvention = CallingConvention.Cdecl)]
    private static extern int LoadBuffer(nint state, byte[] bytes, nuint size, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string mode);

    [DllImport(Library, EntryPoint = "lua_pushcclosure", CallingConvention = CallingConvention.Cdecl)]
    private static extern void PushClosure(nint state, LuaFunction callback, int upvalues);

    [DllImport(Library, EntryPoint = "lua_setglobal", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SetGlobal(nint state, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Library, EntryPoint = "lua_rotate", CallingConvention = CallingConvention.Cdecl)]
    private static extern void Rotate(nint state, int index, int count);

    [DllImport(Library, EntryPoint = "lua_pcallk", CallingConvention = CallingConvention.Cdecl)]
    private static extern int ProtectedCall(nint state, int arguments, int results, int errorFunction, nint context, nint continuation);

    [DllImport(Library, EntryPoint = "lua_getglobal", CallingConvention = CallingConvention.Cdecl)]
    private static extern int GetGlobal(nint state, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Library, EntryPoint = "lua_gettop", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Top(nint state);

    [DllImport(Library, EntryPoint = "lua_settop", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SetTop(nint state, int top);

    [DllImport(Library, EntryPoint = "lua_tolstring", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint StringPointer(nint state, int index, out nuint length);

    [DllImport(Library, EntryPoint = "lua_tointegerx", CallingConvention = CallingConvention.Cdecl)]
    private static extern long Integer64(nint state, int index, nint success);

    [DllImport(Library, EntryPoint = "lua_tonumberx", CallingConvention = CallingConvention.Cdecl)]
    private static extern double Number(nint state, int index, nint success);

    [DllImport(Library, EntryPoint = "lua_toboolean", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Boolean(nint state, int index);

    [DllImport(Library, EntryPoint = "lua_pushinteger", CallingConvention = CallingConvention.Cdecl)]
    private static extern void PushInteger(nint state, long number);

    [DllImport(Library, EntryPoint = "lua_pushboolean", CallingConvention = CallingConvention.Cdecl)]
    private static extern void PushBoolean(nint state, int boolean);

    [DllImport(Library, EntryPoint = "lua_pushnumber", CallingConvention = CallingConvention.Cdecl)]
    private static extern void PushNumber(nint state, double number);

    [DllImport(Library, EntryPoint = "lua_pushlstring", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint PushString(nint state, byte[] bytes, nuint length);

    [DllImport(Library, EntryPoint = "lua_pushnil", CallingConvention = CallingConvention.Cdecl)]
    private static extern void PushNil(nint state);

    [DllImport(Library, EntryPoint = "lua_close", CallingConvention = CallingConvention.Cdecl)]
    private static extern void Close(nint state);
}
