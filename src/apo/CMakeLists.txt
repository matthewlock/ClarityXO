# ClarityXO -- APO DLL build configuration
#
# Builds clarityxo-apo.dll — a COM DLL loaded by AudioDG.exe as an MFX APO.
#
# Usage (from repo root):
#   cmake -B build -G "Visual Studio 17 2022" -A x64
#   cmake --build build --config Release

cmake_minimum_required(VERSION 3.20)

set(APO_SOURCES
    clarityxo_apo.cpp
    apo_log.cpp
    apo_class_factory.cpp
    iids.cpp                    # APO interface IID definitions (not in any SDK lib)
    ipc/shared_memory_reader.cpp
    dsp/hearing_correction.cpp
)

set(APO_HEADERS
    shared_structs.h
    clarityxo_apo.h
    apo_log.h
    apo_class_factory.h
    ipc/shared_memory_reader.h
    dsp/hearing_correction.h
)

add_library(clarityxo-apo SHARED
    ${APO_SOURCES}
    ${APO_HEADERS}
    clarityxo_apo.def
)

# Windows SDK APO headers (audioenginebaseapo.h, AudioAPOTypes.h).
# The VS generator sets the SDK include path via the platform toolset, but we
# explicitly add the 'um' directory to guarantee the right SDK version is used.
set(WIN_SDK_VER "10.0.26100.0")
set(WIN_SDK_INC "C:/Program Files (x86)/Windows Kits/10/Include/${WIN_SDK_VER}")

if(EXISTS "${WIN_SDK_INC}/um/audioenginebaseapo.h")
    target_include_directories(clarityxo-apo PRIVATE
        "${WIN_SDK_INC}/um"
        "${WIN_SDK_INC}/shared"
    )
else()
    message(STATUS "Windows SDK ${WIN_SDK_VER} not found; using the toolset's default SDK")
endif()

target_compile_definitions(clarityxo-apo PRIVATE
    UNICODE
    _UNICODE
    WIN32_LEAN_AND_MEAN
    NOMINMAX
)

target_compile_options(clarityxo-apo PRIVATE
    /W4         # Warning level 4
    /WX         # Warnings as errors
    /GS         # Buffer security checks
    /sdl        # Additional SDL checks
)

# Static CRT: embed the runtime so AudioDG (LOCAL SERVICE) can load the DLL
# without needing the VS 2022 redistributable in its search path.
set_property(TARGET clarityxo-apo PROPERTY
    MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")


target_link_libraries(clarityxo-apo PRIVATE
    ole32       # CoTaskMemAlloc, COM runtime
    oleaut32
    uuid        # CLSID_* GUIDs
    advapi32
)

set_target_properties(clarityxo-apo PROPERTIES
    OUTPUT_NAME "clarityxo-apo"
    PREFIX      ""
    # Always build\<Config>\clarityxo-apo.dll, whether CMake is configured from
    # the repo root or from src/apo. register_apo.ps1, redeploy.ps1 and the
    # release workflow all expect build\Release.
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}"
)
