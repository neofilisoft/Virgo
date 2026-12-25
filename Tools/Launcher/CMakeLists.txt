cmake_minimum_required(VERSION 3.20)
project(VirgoLauncher LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_executable(VirgoLauncher WIN32 main.cpp)

if(MINGW)
    target_link_options(VirgoLauncher PRIVATE -municode -static -static-libgcc -static-libstdc++)
endif()

set_target_properties(VirgoLauncher PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/bin"
)
