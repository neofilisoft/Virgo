# Virgo Optional Lua 5.5 Scripting Bridge

**C# (`Virgo.Runtime.IVirgoScript` / `ScriptSystem`)** is the primary scripting language for Virgo Engine.
Lua 5.5 is an **optional** gameplay scripting backend (disabled by default: `VirgoEnableLua=false`, `manifest.json: "enableLuaScripting": false`).

## Sandboxed Capabilities
- Exposes only controlled APIs: `Virgo.Entity`, `Virgo.World`, and `Virgo.Gameplay`.
- Disables `io`, `os`, `debug`, `package`, `dofile`, `loadfile`, and `load`.
- Enforces an instruction-count budget per callback (`lua_sethook` with `LUA_MASKCOUNT`).
- Executes strictly on the main simulation thread and mutates ECS state only via deferred `ScriptCommandBuffer` commands.

## Building `VirgoLua.dll` (Optional)
Point CMake at your Lua 5.5 headers and library:
```powershell
cmake -S . -B build -DVIRGO_LUA_INCLUDE_DIR="path/to/lua-5.5/src" -DVIRGO_LUA_LIBRARY="path/to/lua55.lib"
cmake --build build --config Release
```
