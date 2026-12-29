using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Xna.Framework;
using Virgo.Core.ECS;

namespace Virgo.Runtime;

public enum ScriptCommandKind
{
    CreateEntity,
    DestroyEntity,
    SetPosition2D,
    SetGameplayFlag,
    EmitQuestEvent,
    TriggerDialogue,
    Log
}

public sealed record ScriptCommand(
    ScriptCommandKind Kind,
    int EntityId,
    string Arg0,
    string Arg1,
    double Num0,
    double Num1);

/// <summary>
/// Deferred command queue for gameplay scripts so scripts never mutate ECS ComponentStorage directly mid-iteration.
/// </summary>
public sealed class ScriptCommandBuffer
{
    private readonly List<ScriptCommand> _commands = [];

    public int PendingCount => _commands.Count;

    public void Enqueue(ScriptCommand command) => _commands.Add(command);

    public IReadOnlyList<ScriptCommand> Flush(
        World world,
        IDictionary<string, string>? gameplayFlags = null,
        Action<string, string>? onQuestEvent = null,
        Action<string>? onDialogue = null,
        Action<string>? onLog = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (_commands.Count == 0) return [];

        var executed = _commands.ToArray();
        _commands.Clear();

        foreach (var cmd in executed)
        {
            switch (cmd.Kind)
            {
                case ScriptCommandKind.CreateEntity:
                    world.Create();
                    break;
                case ScriptCommandKind.DestroyEntity:
                    if (cmd.EntityId >= 0)
                    {
                        var ent = FindAliveEntity(world, cmd.EntityId);
                        if (!ent.IsNone) world.Destroy(ent);
                    }
                    break;
                case ScriptCommandKind.SetPosition2D:
                    if (cmd.EntityId >= 0)
                    {
                        var ent = FindAliveEntity(world, cmd.EntityId);
                        if (!ent.IsNone && world.TryGet<Transform2D>(ent, out var t))
                        {
                            t.Position = new Vector2((float)cmd.Num0, (float)cmd.Num1);
                            world.Set(ent, t);
                        }
                    }
                    break;
                case ScriptCommandKind.SetGameplayFlag:
                    if (gameplayFlags is not null && !string.IsNullOrWhiteSpace(cmd.Arg0))
                        gameplayFlags[cmd.Arg0] = cmd.Arg1;
                    break;
                case ScriptCommandKind.EmitQuestEvent:
                    onQuestEvent?.Invoke(cmd.Arg0, cmd.Arg1);
                    break;
                case ScriptCommandKind.TriggerDialogue:
                    onDialogue?.Invoke(cmd.Arg0);
                    break;
                case ScriptCommandKind.Log:
                    onLog?.Invoke(cmd.Arg0);
                    break;
            }
        }

        return executed;
    }

    private static Entity FindAliveEntity(World world, int rawId)
    {
        Entity found = Entity.None;
        world.ForEach<Transform2D>((Entity e, ref Transform2D _) =>
        {
            if (e.Id == rawId) found = e;
        });
        return found;
    }
}

/// <summary>
/// Optional sandboxed Lua 5.5 gameplay runtime host (default OFF unless VirgoLua.dll is bundled and enabled).
/// Enforces main-thread execution, instruction budgets, controlled Virgo.* APIs, hot-reload, and deferred ECS commands.
/// </summary>
public sealed class LuaScriptHost : IDisposable
{
    private const string NativeDllName = "VirgoLua";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void NativeCommandDelegate(
        nint userData,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string scope,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string action,
        int entityId,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string arg0,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string arg1,
        double num0,
        double num1);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NativeQueryDelegate(
        nint userData,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string scope,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string queryName,
        int entityId,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string key,
        nint outBuf,
        int outBufCap);

    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly ScriptCommandBuffer _commands = new();
    private readonly Dictionary<string, string> _flags = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _loadedScripts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _logs = [];
    private readonly List<string> _errors = [];
    private readonly NativeCommandDelegate _cmdDelegate;
    private readonly NativeQueryDelegate _queryDelegate;
    private nint _vm;
    private bool _disposed;

    public static bool IsNativeAvailable =>
        NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, $"{NativeDllName}.dll"), out _) ||
        NativeLibrary.TryLoad(NativeDllName, out _);

    public IReadOnlyList<string> Logs => _logs;
    public IReadOnlyList<string> Errors => _errors;
    public IDictionary<string, string> GameplayFlags => _flags;
    public ScriptCommandBuffer Commands => _commands;
    public int LuaVersionNumber { get; }

    public LuaScriptHost(int instructionBudget = 250_000)
    {
        if (!IsNativeAvailable)
            throw new PlatformNotSupportedException("Optional VirgoLua.dll (Lua 5.5) is not enabled or bundled in this build.");

        _vm = NativeCreate(instructionBudget);
        if (_vm == 0)
            throw new InvalidOperationException("Failed to initialize VirgoLua VM.");

        LuaVersionNumber = NativeVersionNumber(_vm);
        _cmdDelegate = OnNativeCommand;
        _queryDelegate = OnNativeQuery;
        NativeSetCallbacks(_vm, 0, _cmdDelegate, _queryDelegate);
    }

    public bool LoadFile(string scriptPath)
    {
        EnsureMainThread();
        ThrowIfDisposed();
        string full = Path.GetFullPath(scriptPath);
        string src = File.ReadAllText(full, Encoding.UTF8);
        _loadedScripts[full] = src;
        return Execute(Path.GetFileName(full), src);
    }

    public bool ReloadFile(string scriptPath) => LoadFile(scriptPath);

    public bool Execute(string chunkName, string luaSource)
    {
        EnsureMainThread();
        ThrowIfDisposed();
        if (NativeExec(_vm, chunkName, luaSource) != 0)
            return true;

        RecordLastError(chunkName);
        return false;
    }

    public bool CallHook(string hookName, int entityId, float deltaSeconds)
    {
        EnsureMainThread();
        ThrowIfDisposed();
        if (NativeCallHook(_vm, hookName, entityId, deltaSeconds) != 0)
            return true;

        RecordLastError(hookName);
        return false;
    }

    public void FlushCommands(
        World world,
        Action<string, string>? onQuestEvent = null,
        Action<string>? onDialogue = null)
    {
        EnsureMainThread();
        ThrowIfDisposed();
        _commands.Flush(world, _flags, onQuestEvent, onDialogue, msg => _logs.Add(msg));
    }

    private void OnNativeCommand(nint _, string scope, string action, int entityId, string arg0, string arg1, double num0, double num1)
    {
        var kind = (scope, action) switch
        {
            ("World", "create_entity") => ScriptCommandKind.CreateEntity,
            ("World", "destroy_entity") => ScriptCommandKind.DestroyEntity,
            ("World", "log") => ScriptCommandKind.Log,
            ("Entity", "set_position") => ScriptCommandKind.SetPosition2D,
            ("Gameplay", "set_flag") => ScriptCommandKind.SetGameplayFlag,
            ("Gameplay", "quest_event") => ScriptCommandKind.EmitQuestEvent,
            ("Gameplay", "dialogue") => ScriptCommandKind.TriggerDialogue,
            _ => ScriptCommandKind.Log
        };
        _commands.Enqueue(new ScriptCommand(kind, entityId, arg0 ?? "", arg1 ?? "", num0, num1));
    }

    private int OnNativeQuery(nint _, string scope, string queryName, int entityId, string key, nint outBuf, int outBufCap)
    {
        string? value = null;
        if (scope == "Gameplay" && queryName == "get_flag" && !string.IsNullOrEmpty(key))
            _flags.TryGetValue(key, out value);

        if (string.IsNullOrEmpty(value) || outBuf == 0 || outBufCap <= 1)
            return 0;

        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        int copyLen = Math.Min(utf8.Length, outBufCap - 1);
        Marshal.Copy(utf8, 0, outBuf, copyLen);
        Marshal.WriteByte(outBuf, copyLen, 0);
        return copyLen;
    }

    private void RecordLastError(string context)
    {
        nint errPtr = NativeLastError(_vm);
        string err = errPtr != 0 ? (Marshal.PtrToStringUTF8(errPtr) ?? "Unknown Lua error") : "Unknown Lua error";
        _errors.Add($"[{context}] {err}");
    }

    private void EnsureMainThread()
    {
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
            throw new InvalidOperationException("Lua scripts must execute on the main simulation thread, never on Physics or Render threads.");
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_vm != 0)
        {
            NativeDestroy(_vm);
            _vm = 0;
        }
    }

    [DllImport(NativeDllName, EntryPoint = "virgo_lua_create", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint NativeCreate(int instructionBudget);

    [DllImport(NativeDllName, EntryPoint = "virgo_lua_destroy", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeDestroy(nint vm);

    [DllImport(NativeDllName, EntryPoint = "virgo_lua_version_number", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeVersionNumber(nint vm);

    [DllImport(NativeDllName, EntryPoint = "virgo_lua_set_callbacks", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeSetCallbacks(nint vm, nint userData, NativeCommandDelegate cmdCb, NativeQueryDelegate queryCb);

    [DllImport(NativeDllName, EntryPoint = "virgo_lua_exec", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeExec(nint vm, [MarshalAs(UnmanagedType.LPUTF8Str)] string chunkName, [MarshalAs(UnmanagedType.LPUTF8Str)] string source);

    [DllImport(NativeDllName, EntryPoint = "virgo_lua_call_hook", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCallHook(nint vm, [MarshalAs(UnmanagedType.LPUTF8Str)] string hookName, int entityId, double dtSeconds);

    [DllImport(NativeDllName, EntryPoint = "virgo_lua_last_error", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint NativeLastError(nint vm);
}
