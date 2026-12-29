#pragma once

#include <stdint.h>

#ifdef _WIN32
  #ifdef VIRGO_LUA_EXPORTS
    #define VIRGO_LUA_API __declspec(dllexport)
  #else
    #define VIRGO_LUA_API __declspec(dllimport)
  #endif
#else
  #define VIRGO_LUA_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef void (*virgo_lua_command_fn)(
    void* user_data,
    const char* scope,
    const char* action,
    int32_t entity_id,
    const char* arg0,
    const char* arg1,
    double num0,
    double num1);

typedef int32_t (*virgo_lua_query_fn)(
    void* user_data,
    const char* scope,
    const char* query_name,
    int32_t entity_id,
    const char* key,
    char* out_buf,
    int32_t out_buf_cap);

typedef struct virgo_lua_vm virgo_lua_vm;

VIRGO_LUA_API virgo_lua_vm* virgo_lua_create(int32_t instruction_budget);
VIRGO_LUA_API void virgo_lua_destroy(virgo_lua_vm* vm);
VIRGO_LUA_API int32_t virgo_lua_version_number(virgo_lua_vm* vm);
VIRGO_LUA_API void virgo_lua_set_callbacks(
    virgo_lua_vm* vm,
    void* user_data,
    virgo_lua_command_fn command_cb,
    virgo_lua_query_fn query_cb);
VIRGO_LUA_API int32_t virgo_lua_exec(virgo_lua_vm* vm, const char* chunk_name, const char* source);
VIRGO_LUA_API int32_t virgo_lua_call_hook(
    virgo_lua_vm* vm,
    const char* hook_name,
    int32_t entity_id,
    double dt_seconds);
VIRGO_LUA_API const char* virgo_lua_last_error(virgo_lua_vm* vm);

#ifdef __cplusplus
}
#endif
