cmake_minimum_required(VERSION 3.20)
project(VirgoJolt LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

set(INTERPROCEDURAL_OPTIMIZATION OFF CACHE BOOL "" FORCE)
set(FLOATING_POINT_EXCEPTIONS_ENABLED OFF CACHE BOOL "" FORCE)
set(ENABLE_ALL_WARNINGS OFF CACHE BOOL "" FORCE)
set(JPH_USE_DX12 OFF CACHE BOOL "" FORCE)
set(JPH_USE_VK OFF CACHE BOOL "" FORCE)
set(TARGET_UNIT_TESTS OFF CACHE BOOL "" FORCE)
set(TARGET_HELLO_WORLD OFF CACHE BOOL "" FORCE)
set(TARGET_PERFORMANCE_TEST OFF CACHE BOOL "" FORCE)
set(TARGET_SAMPLES OFF CACHE BOOL "" FORCE)
set(TARGET_VIEWER OFF CACHE BOOL "" FORCE)

add_subdirectory(../../../../ThirdParty/jolt/JoltPhysics/Build jolt_build EXCLUDE_FROM_ALL)

add_library(VirgoJolt SHARED
    VirgoJolt.h
    VirgoJolt.cpp
)

target_link_libraries(VirgoJolt PRIVATE Jolt)
target_include_directories(VirgoJolt PRIVATE ../../../../ThirdParty/jolt/JoltPhysics)

if(MINGW)
    target_link_options(VirgoJolt PRIVATE -static -static-libgcc -static-libstdc++)
endif()

set_target_properties(VirgoJolt PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/bin"
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/bin"
    PREFIX ""
)
