cmake_minimum_required(VERSION 3.20)
project(VirgoLua LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# Optional Lua 5.5 (or compatible 5.4+) source/SDK path
set(VIRGO_LUA_INCLUDE_DIR "" CACHE PATH "Path to Lua 5.5 headers (lua.h, lualib.h, lauxlib.h)")
set(VIRGO_LUA_LIBRARY "" CACHE FILEPATH "Path to Lua 5.5 import/static library")

add_library(VirgoLua SHARED
    VirgoLua.h
    VirgoLua.cpp
)

if(VIRGO_LUA_INCLUDE_DIR)
    target_include_directories(VirgoLua PRIVATE "${VIRGO_LUA_INCLUDE_DIR}")
endif()

if(VIRGO_LUA_LIBRARY)
    target_link_libraries(VirgoLua PRIVATE "${VIRGO_LUA_LIBRARY}")
endif()

if(MINGW)
    target_link_options(VirgoLua PRIVATE -static -static-libgcc -static-libstdc++)
endif()

set_target_properties(VirgoLua PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/bin"
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/bin"
    PREFIX ""
)
