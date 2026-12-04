cmake_minimum_required(VERSION 3.20)
project(BlackoutTimerPlugin LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_library(p_BlackoutTimer SHARED
    p_BlackoutTimer.cpp
    src/ConfigStore.cpp
    src/ProcessRunner.cpp
    src/PluginCore.cpp
    src/SearchCommands.cpp
)

target_include_directories(p_BlackoutTimer PRIVATE
    ${CMAKE_CURRENT_SOURCE_DIR}
    ${CMAKE_CURRENT_SOURCE_DIR}/..
)

target_compile_definitions(p_BlackoutTimer PRIVATE UNICODE _UNICODE)
target_compile_options(p_BlackoutTimer PRIVATE /utf-8 /W4)
target_link_libraries(p_BlackoutTimer PRIVATE shell32 advapi32 user32)

set_target_properties(p_BlackoutTimer PROPERTIES
    OUTPUT_NAME "mn.cc.arae.BlackoutTimer"
    PREFIX ""
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/../../plugin/mn.cc.arae.BlackoutTimer"
)
