#define VIRGO_LUA_EXPORTS
#include "VirgoLua.h"

#include <cstring>
#include <string>

extern "C" {
#include <lua.h>
#include <lauxlib.h>
#include <lualib.h>
}

struct virgo_lua_vm
{
    lua_State* L = nullptr;
    int32_t instruction_budget = 250000;
    void* user_data = nullptr;
    virgo_lua_command_fn command_cb = nullptr;
    virgo_lua_query_fn query_cb = nullptr;
    std::string last_error;
};

namespace
{
    void BudgetExceededHook(lua_State* L, lua_Debug*)
    {
        luaL_error(L, "Virgo Lua sandbox instruction budget exceeded.");
    }

    int LuaVirgoCommand(lua_State* L)
    {
        auto* vm = static_cast<virgo_lua_vm*>(lua_touserdata(L, lua_upvalueindex(1)));
        const char* scope = luaL_checkstring(L, 1);
        const char* action = luaL_checkstring(L, 2);
        int32_t entity_id = static_cast<int32_t>(luaL_optinteger(L, 3, -1));
        const char* arg0 = luaL_optstring(L, 4, "");
        const char* arg1 = luaL_optstring(L, 5, "");
        double num0 = luaL_optnumber(L, 6, 0.0);
        double num1 = luaL_optnumber(L, 7, 0.0);

        if (vm && vm->command_cb)
            vm->command_cb(vm->user_data, scope, action, entity_id, arg0, arg1, num0, num1);
        return 0;
    }

    int LuaVirgoQuery(lua_State* L)
    {
        auto* vm = static_cast<virgo_lua_vm*>(lua_touserdata(L, lua_upvalueindex(1)));
        const char* scope = luaL_checkstring(L, 1);
        const char* query = luaL_checkstring(L, 2);
        int32_t entity_id = static_cast<int32_t>(luaL_optinteger(L, 3, -1));
        const char* key = luaL_optstring(L, 4, "");

        char buf[1024]{};
        if (vm && vm->query_cb && vm->query_cb(vm->user_data, scope, query, entity_id, key, buf, sizeof(buf)) > 0)
        {
            lua_pushstring(L, buf);
            return 1;
        }
        lua_pushnil(L);
        return 1;
    }

    void OpenSandboxedLibraries(lua_State* L)
    {
        static const luaL_Reg safe_libs[] = {
            { LUA_GNAME, luaopen_base },
            { LUA_MATHLIBNAME, luaopen_math },
            { LUA_STRLIBNAME, luaopen_string },
            { LUA_TABLIBNAME, luaopen_table },
            { LUA_UTF8LIBNAME, luaopen_utf8 },
            { nullptr, nullptr }
        };

        for (const luaL_Reg* lib = safe_libs; lib->func != nullptr; ++lib)
        {
            luaL_requiref(L, lib->name, lib->func, 1);
            lua_pop(L, 1);
        }

        // Remove unsafe filesystem/dynamic-code globals from base
        lua_pushnil(L); lua_setglobal(L, "dofile");
        lua_pushnil(L); lua_setglobal(L, "loadfile");
        lua_pushnil(L); lua_setglobal(L, "load");
    }

    void RegisterVirgoApi(virgo_lua_vm* vm)
    {
        lua_State* L = vm->L;
        lua_newtable(L);

        lua_pushlightuserdata(L, vm);
        lua_pushcclosure(L, LuaVirgoCommand, 1);
        lua_setfield(L, -2, "_cmd");

        lua_pushlightuserdata(L, vm);
        lua_pushcclosure(L, LuaVirgoQuery, 1);
        lua_setfield(L, -2, "_query");

        lua_setglobal(L, "__VirgoHost");

        // Expose controlled Virgo.Entity, Virgo.World, Virgo.Gameplay namespaces
        const char* bootstrap = R"lua(
Virgo = {
    World = {
        create_entity = function() __VirgoHost._cmd("World", "create_entity", -1) end,
        destroy_entity = function(id) __VirgoHost._cmd("World", "destroy_entity", id) end,
        log = function(msg) __VirgoHost._cmd("World", "log", -1, tostring(msg)) end
    },
    Entity = {
        is_alive = function(id) return __VirgoHost._query("Entity", "is_alive", id, "") == "true" end,
        set_position = function(id, x, y) __VirgoHost._cmd("Entity", "set_position", id, "", "", x, y) end
    },
    Gameplay = {
        set_flag = function(key, val) __VirgoHost._cmd("Gameplay", "set_flag", -1, tostring(key), tostring(val or "true")) end,
        get_flag = function(key) return __VirgoHost._query("Gameplay", "get_flag", -1, tostring(key)) end,
        emit_quest_event = function(id, stage) __VirgoHost._cmd("Gameplay", "quest_event", -1, tostring(id), tostring(stage or "")) end,
        trigger_dialogue = function(id) __VirgoHost._cmd("Gameplay", "dialogue", -1, tostring(id)) end
    }
}
)lua";
        if (luaL_dostring(L, bootstrap) != LUA_OK)
        {
            vm->last_error = lua_tostring(L, -1) ? lua_tostring(L, -1) : "Failed to initialize Virgo Lua API.";
            lua_pop(L, 1);
        }
    }
}

virgo_lua_vm* virgo_lua_create(int32_t instruction_budget)
{
    auto* vm = new virgo_lua_vm();
    vm->instruction_budget = instruction_budget > 0 ? instruction_budget : 250000;
    vm->L = luaL_newstate();
    if (!vm->L)
    {
        delete vm;
        return nullptr;
    }

    OpenSandboxedLibraries(vm->L);
    RegisterVirgoApi(vm);
    return vm;
}

void virgo_lua_destroy(virgo_lua_vm* vm)
{
    if (!vm) return;
    if (vm->L) lua_close(vm->L);
    delete vm;
}

int32_t virgo_lua_version_number(virgo_lua_vm* vm)
{
    (void)vm;
    return static_cast<int32_t>(LUA_VERSION_NUM);
}

void virgo_lua_set_callbacks(
    virgo_lua_vm* vm,
    void* user_data,
    virgo_lua_command_fn command_cb,
    virgo_lua_query_fn query_cb)
{
    if (!vm) return;
    vm->user_data = user_data;
    vm->command_cb = command_cb;
    vm->query_cb = query_cb;
}

int32_t virgo_lua_exec(virgo_lua_vm* vm, const char* chunk_name, const char* source)
{
    if (!vm || !vm->L || !source) return 0;
    vm->last_error.clear();
    lua_sethook(vm->L, BudgetExceededHook, LUA_MASKCOUNT, vm->instruction_budget);

    if (luaL_loadbuffer(vm->L, source, std::strlen(source), chunk_name ? chunk_name : "script") != LUA_OK)
    {
        vm->last_error = lua_tostring(vm->L, -1) ? lua_tostring(vm->L, -1) : "Lua syntax error";
        lua_pop(vm->L, 1);
        return 0;
    }
    if (lua_pcall(vm->L, 0, 0, 0) != LUA_OK)
    {
        vm->last_error = lua_tostring(vm->L, -1) ? lua_tostring(vm->L, -1) : "Lua runtime error";
        lua_pop(vm->L, 1);
        return 0;
    }
    return 1;
}

int32_t virgo_lua_call_hook(
    virgo_lua_vm* vm,
    const char* hook_name,
    int32_t entity_id,
    double dt_seconds)
{
    if (!vm || !vm->L || !hook_name) return 0;
    vm->last_error.clear();
    lua_sethook(vm->L, BudgetExceededHook, LUA_MASKCOUNT, vm->instruction_budget);

    lua_getglobal(vm->L, hook_name);
    if (!lua_isfunction(vm->L, -1))
    {
        lua_pop(vm->L, 1);
        return 1; // Optional hook not defined
    }

    lua_pushinteger(vm->L, entity_id);
    lua_pushnumber(vm->L, dt_seconds);
    if (lua_pcall(vm->L, 2, 0, 0) != LUA_OK)
    {
        vm->last_error = lua_tostring(vm->L, -1) ? lua_tostring(vm->L, -1) : "Lua hook error";
        lua_pop(vm->L, 1);
        return 0;
    }
    return 1;
}

const char* virgo_lua_last_error(virgo_lua_vm* vm)
{
    return vm ? vm->last_error.c_str() : "";
}
