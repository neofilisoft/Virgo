cmake_minimum_required(VERSION 3.20)
project(VirgoLauncherLinux LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_executable(VirgoLauncher main.cpp)

target_link_options(VirgoLauncher PRIVATE -static-libgcc -static-libstdc++)

set_target_properties(VirgoLauncher PROPERTIES
    OUTPUT_NAME "VirgoLauncher"
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/bin"
)
