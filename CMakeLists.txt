# ClarityXO -- Top-level CMake for C++ components (APO DLL + DSP tests)
#
# This builds the native APO DLL and Google Test unit tests.
# Requires: Visual Studio 2022 Build Tools + Windows SDK 10.0.19041+
#
# Usage:
#   cmake -B build -G "Visual Studio 17 2022" -A x64
#   cmake --build build --config Release

cmake_minimum_required(VERSION 3.20)
project(ClarityXO VERSION 0.1.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# APO DLL
add_subdirectory(src/apo)

# DSP unit tests (when Google Test is available)
# add_subdirectory(tests/dsp_tests)
