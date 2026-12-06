# File Explorer thumbnail and preview pane handler for .quillnote files. Build with scripts/build-shell.ps1, which
# makes QuillShell-x64.dll and QuillShell-arm64.dll in src/Quill.Shell/out (picked up by Quill.App.csproj).
cmake_minimum_required(VERSION 3.21)
project(QuillShell LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
# Static CRT: Explorer loads this DLL, and the machine may not have the Visual C++ runtime installed.
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

if(NOT QUILL_SHELL_ARCH)
  set(QUILL_SHELL_ARCH x64)
endif()

add_library(QuillShell SHARED QuillShell.cpp QuillShell.def)
set_target_properties(QuillShell PROPERTIES OUTPUT_NAME "QuillShell-${QUILL_SHELL_ARCH}")
target_compile_definitions(QuillShell PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN)
if(MSVC)
  target_compile_options(QuillShell PRIVATE /W4 /permissive- /guard:cf)
  target_link_options(QuillShell PRIVATE /guard:cf)
endif()
target_link_libraries(QuillShell PRIVATE ole32 uuid windowscodecs gdi32 user32 shlwapi)
