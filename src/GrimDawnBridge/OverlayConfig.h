#pragma once
// How this project builds the drawing library (Dear ImGui, src/ThirdParty/imgui). The library's own
// files are kept exactly as released; everything this project changes about them is in this file, which
// the library includes through IMGUI_USER_CONFIG.
//
// Left out, so that the code loaded into the game cannot do it at all:
#define IMGUI_DISABLE_FILE_FUNCTIONS                       // reading or writing any file (no imgui.ini, no log, no font files)
#define IMGUI_DISABLE_DEFAULT_SHELL_FUNCTIONS              // opening a link or a program (ShellExecute)
#define IMGUI_DISABLE_WIN32_DEFAULT_CLIPBOARD_FUNCTIONS    // reading or writing the Windows clipboard
#define IMGUI_DISABLE_WIN32_DEFAULT_IME_FUNCTIONS          // talking to an input-method editor
// Not needed:
#define IMGUI_DISABLE_DEMO_WINDOWS
#define IMGUI_DISABLE_DEBUG_TOOLS
#define IMGUI_DISABLE_OBSOLETE_FUNCTIONS

#ifdef OVERLAY_TESTS
// In the tests a broken rule of the library fails the test.
void OverlayTestFailed(const char* what, const char* file, int line);
#define IM_ASSERT(_EXPR) ((_EXPR) ? (void)0 : OverlayTestFailed(#_EXPR, __FILE__, __LINE__))
#else
// Inside the game a broken rule must never stop the game: the library carries on as well as it can.
#define IM_ASSERT(_EXPR) ((void)0)
#endif
