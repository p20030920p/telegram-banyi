cmake_minimum_required(VERSION 3.22)
project(banyi LANGUAGES C CXX)

if(NOT ANDROID OR NOT EXISTS "${LLAMA_DIR}/include/llama.h")
    message(FATAL_ERROR "Pass the Android NDK toolchain and -DLLAMA_DIR=<path to llama.cpp b13718>")
endif()

set(CMAKE_POSITION_INDEPENDENT_CODE ON)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(LLAMA_BUILD_NUMBER 13718 CACHE STRING "")
set(LLAMA_BUILD_COMMIT 5595b906d CACHE STRING "")
foreach(opt IN ITEMS
        BUILD_SHARED_LIBS GGML_NATIVE GGML_BACKEND_DL GGML_CPU_ALL_VARIANTS
        GGML_OPENMP GGML_LLAMAFILE GGML_CPU_KLEIDIAI GGML_CCACHE GGML_BUILD_TESTS
        GGML_BUILD_EXAMPLES GGML_BLAS GGML_SSE42 GGML_AVX GGML_AVX2 GGML_FMA
        GGML_F16C GGML_BMI2 LLAMA_BUILD_COMMON LLAMA_BUILD_TESTS LLAMA_BUILD_TOOLS
        LLAMA_BUILD_APP LLAMA_BUILD_SERVER LLAMA_BUILD_EXAMPLES LLAMA_BUILD_MTMD
        LLAMA_BUILD_UI LLAMA_BUILD_IS_DEV)
    set(${opt} OFF CACHE BOOL "" FORCE)
endforeach()
add_subdirectory("${LLAMA_DIR}" llama-build EXCLUDE_FROM_ALL)
add_library(banyi SHARED QwenEngine.cpp)
target_compile_options(banyi PRIVATE -Wall -Wextra -Werror)
target_link_libraries(banyi PRIVATE llama android log)
set(exports "${CMAKE_CURRENT_SOURCE_DIR}/exports.map")
set_property(TARGET banyi APPEND PROPERTY LINK_DEPENDS "${exports}")
target_link_options(banyi PRIVATE
        "-Wl,--version-script=${exports}"
        "-Wl,-z,max-page-size=16384" "-Wl,-z,common-page-size=16384"
        "-Wl,--gc-sections" "-Wl,--no-undefined")
