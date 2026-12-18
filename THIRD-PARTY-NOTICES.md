# Third-party notices

## Pirata One

The sidebar title embeds the unmodified Pirata One Regular font by Rodrigo
Fuenzalida and Nicolas Massi, obtained from
https://github.com/google/fonts/tree/4388740f91b3711400cb73881786935e37ad7dfd/ofl/pirataone.
Copyright (c) 2012, Rodrigo Fuenzalida, Nicolas Massi (www.taip.com.ar / abc.taip.com.ar),
with Reserved Font Name 'Pirata'. Licensed under the SIL Open Font License,
Version 1.1, separately from the application's GPLv3 license. The complete
license is included in `Assets/Fonts/OFL.txt` in the portable release and
`src/GrimDawnCompanion.App/Assets/Fonts/OFL.txt` in the source tree.

Unmodified font SHA-256:
`5347A2E155589ECF667D4B766613C8EE003EDDE9F83717FD24C09599A4B1ECC0`.

## MinHook 1.3.4

The native bridge statically links MinHook, the Minimalistic x86/x64 API Hooking
Library for Windows, from https://github.com/TsudaKageyu/minhook.

Copyright (C) 2009-2017 Tsuda Kageyu. Copyright (C) 2013-2025 MinHook contributors.

MinHook is distributed under the 2-clause BSD license. The complete license and
the disassembler notices are in `src/ThirdParty/minhook/LICENSE.txt`.
See the [upstream contributors](https://github.com/TsudaKageyu/minhook/blob/v1.3.4/AUTHORS.txt).

The portable build also includes the license as `MINHOOK-LICENSE.txt`.

## Dear ImGui 1.93.1

The native bridge statically links Dear ImGui, the immediate-mode graphical user
interface library, from https://github.com/ocornut/imgui. It draws the in-game
panel. The library's files are the unmodified 1.93.1 release. They include
slightly modified copies of the stb_truetype, stb_rect_pack and stb_textedit
libraries by Sean Barrett (Copyright © 2017 Sean Barrett, public domain or MIT), and two embedded fonts under
the MIT license: ProggyClean (Copyright (c) 2004, 2005 Tristan Grimmer) and
ProggyForever (Copyright (c) 2026 Disco Hello, Copyright (c) 2019, 2023 Tristan
Grimmer).

Copyright (c) 2014-2026 Omar Cornut.

Dear ImGui is distributed under the MIT license. The complete upstream license
is included with its source at `src/ThirdParty/imgui/LICENSE.txt`.

The portable build also includes the license as `IMGUI-LICENSE.txt`.

The source of `imgui_draw.cpp` credits Japan’s Agency for Cultural Affairs
and Ministry of Justice for glyph-range data under CC BY 4.0. The original
source links and attribution remain with that data.

The ARC v3 reader was independently implemented from the published container
layout and uses an in-project read-only LZ4 block decoder; it carries no runtime
third-party dependency.
