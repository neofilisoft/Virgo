cmake_minimum_required(VERSION 3.20)
project(CrashMonitor LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_executable(CrashMonitor main.cpp)

if(WIN32)
    target_link_libraries(CrashMonitor PRIVATE psapi)
endif()

if(MINGW)
    target_link_options(CrashMonitor PRIVATE -municode -static -static-libgcc -static-libstdc++)
endif()

set_target_properties(CrashMonitor PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/bin"
)
