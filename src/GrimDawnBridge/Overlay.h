#pragma once
#include "SupportedBuilds.h"
#include "LootWatch.h"
#include "OverlayUi.h"
#include "backends/imgui_impl_dx11.h"
#include <d3d11.h>
#include <array>
#include <atomic>
#include <cfloat>
#include <memory>

// The in-game panel: the companion's own window, shown inside Grim Dawn.
//
// The companion describes what its window shows (OverlayModel.h); this file draws that description onto
// each frame of the game (OverlayUi.h, with the Dear ImGui library) and hands the player's clicks and
// typing back as actions. The companion applies them to its real window, so every check and every
// confirmation it has runs exactly as if the player had clicked there. Nothing here decides anything
// about the game: no game object is read or written, and no file is opened.
//
// Everything below was read from the files of Grim Dawn 1.3.1.2 (V1312). No other build's files were
// available, so the panel stays off on every other build, and under Direct3D 9.
//
// Drawing. The game's Direct3D 11 renderer is its own module, Direct3D11.dll. Its
// Direct3DDevice11::PresentSurface(surface) shows a finished frame: it takes the device's lock, picks
// the swap chain (the one at +0x48 when `surface` is the primary surface at +0x5190) and calls its
// Present. The hook below draws just before that, on the same swap chain. It gets the Direct3D device
// and its context from the renderer's own exported GetDevice and LockContext, and holds the renderer's
// lock (LockContext / UnlockContext) while it draws, as the renderer's own drawing functions do.
//
// Input. The game does not take keys and clicks from window messages: its input module,
// DirectInput.dll, reads them through DirectInput (keyboard and mouse both shared with Windows, not
// exclusive) and hands them out through GetNumKeyEvents, GetNumMouseEvents and IsButtonDown. So the
// panel gets its own input from the messages of the game's window, with a hook on that one thread's
// message queue, and three hooks make the game's getters answer "nothing" while the mouse is on the
// panel or a text box of the panel is being typed in. At any other time the game gets everything.
namespace Overlay
{
    using PresentSurfaceFn = void(__fastcall*)(void* device, void* surface);
    using ContextFn = void(__fastcall*)(void* device, ID3D11DeviceContext** context);
    using GetDeviceFn = ID3D11Device*(__fastcall*)(const void* device);
    using CountFn = int(__fastcall*)(const void* input);
    using ButtonDownFn = bool(__fastcall*)(const void* input, int button);

    inline PresentSurfaceFn originalPresentSurface = nullptr;
    inline CountFn originalKeyEvents = nullptr, originalMouseEvents = nullptr;
    inline ButtonDownFn originalButtonDown = nullptr;
    inline ContextFn lockContext = nullptr, unlockContext = nullptr;
    inline GetDeviceFn getDevice = nullptr;
    inline bool available = false;

    // Shared between the pipe thread and the thread that draws.
    inline SRWLOCK lock = SRWLOCK_INIT;
    inline std::shared_ptr<const Model> model;
    inline Events events;
    // Touched by the pipe thread only.
    inline Stage stage;

    inline std::atomic<bool> open{false};
    inline std::atomic<int> hotkey{0}, hotkeyModifiers{0}, scalePercent{100};
    inline std::atomic<unsigned long long> commandTick{0}, frameTick{0}, frames{0};
    inline std::atomic<unsigned> width{0}, height{0};
    // 0: the game has not shown a frame through the hooked function yet. 1: it has, the panel is not
    // being drawn. 2: the panel is drawn. 3: drawing could not be set up.
    inline std::atomic<int> state{0};
    inline std::atomic<bool> stopping{false}, released{false}, showing{false}, wantMouse{false}, wantKeyboard{false};
    // A text box of the panel is being typed in.
    inline std::atomic<bool> wantText{false};
    // Every hook of this file counts itself here for as long as a thread is inside it: see Finish.
    inline Callbacks callbacks;
    // Windows did not confirm that the listener was taken away: it may still be called.
    inline std::atomic<bool> listenerStuck{false};
    inline std::atomic<HWND> window{nullptr};
    inline std::atomic<HHOOK> messageHook{nullptr};

    // Touched by the thread that draws only.
    inline Ui ui;
    inline ID3D11Device* boundDevice = nullptr;
    inline const void* refusedDevice = nullptr;
    inline bool contextCreated = false, hadFocus = false, wasShowing = false;
    inline unsigned long long listenTick = 0;
    inline float appliedScale = 0;
    inline LARGE_INTEGER clockRate{}, clockLast{};

    // What the listener heard since the last frame. Places are in the window's own measure here.
    inline SRWLOCK inputLock = SRWLOCK_INIT;
    inline std::array<InputEvent, 128> inputs;
    inline size_t inputCount = 0;
    // Which opening of the panel is on screen, and which one the companion last wrote a description for.
    inline Openings openings;

    struct LockedSink final : EventSink
    {
        unsigned long long Emit(const std::string& id, char action, const std::string& value) override
        {
            AcquireSRWLockExclusive(&lock);
            const unsigned long long number = events.Add(id, action, value);
            ReleaseSRWLockExclusive(&lock);
            return number;
        }
    };

    inline ImGuiKey KeyOf(int key)
    {
        if (key >= 'A' && key <= 'Z') return static_cast<ImGuiKey>(ImGuiKey_A + (key - 'A'));
        if (key >= '0' && key <= '9') return static_cast<ImGuiKey>(ImGuiKey_0 + (key - '0'));
        switch (key)
        {
        case VK_TAB: return ImGuiKey_Tab;
        case VK_LEFT: return ImGuiKey_LeftArrow;
        case VK_RIGHT: return ImGuiKey_RightArrow;
        case VK_UP: return ImGuiKey_UpArrow;
        case VK_DOWN: return ImGuiKey_DownArrow;
        case VK_PRIOR: return ImGuiKey_PageUp;
        case VK_NEXT: return ImGuiKey_PageDown;
        case VK_HOME: return ImGuiKey_Home;
        case VK_END: return ImGuiKey_End;
        case VK_DELETE: return ImGuiKey_Delete;
        case VK_BACK: return ImGuiKey_Backspace;
        case VK_SPACE: return ImGuiKey_Space;
        case VK_RETURN: return ImGuiKey_Enter;
        case VK_ESCAPE: return ImGuiKey_Escape;
        default: return ImGuiKey_None;
        }
    }

    // Alt 1, Ctrl 2, Shift 4: the bits the companion uses for a hotkey.
    inline unsigned char HeldModifiers()
    {
        return static_cast<unsigned char>((GetKeyState(VK_MENU) < 0 ? 1 : 0) | (GetKeyState(VK_CONTROL) < 0 ? 2 : 0) | (GetKeyState(VK_SHIFT) < 0 ? 4 : 0));
    }

    // Whether the game is kept from seeing input: only while the panel is being drawn right now.
    inline bool Holding(const std::atomic<bool>& wanted)
    { return wanted.load(std::memory_order_acquire) && GetTickCount64() - frameTick.load(std::memory_order_acquire) < 400; }

    inline void Show(bool show)
    {
        if (show && !open.load(std::memory_order_acquire)) openings.Open();
        open.store(show, std::memory_order_release);
    }

    inline bool Toggles(int key, bool repeated)
    {
        if (!HotkeyToggles(hotkey.load(std::memory_order_acquire), hotkeyModifiers.load(std::memory_order_acquire), key, HeldModifiers(), repeated, Holding(wantText))) return false;
        Show(!open.load(std::memory_order_acquire));
        return true;
    }

    // One message of the game's window, on the thread that owns the window. The message itself goes on
    // to the game unchanged.
    inline void Note(const MSG& message)
    {
        InputEvent input{};
        // A mouse-button message says where in the window the pointer was; a wheel message, where on the screen.
        const float x = static_cast<float>(static_cast<short>(LOWORD(message.lParam))), y = static_cast<float>(static_cast<short>(HIWORD(message.lParam)));
        switch (message.message)
        {
        case WM_KEYDOWN: case WM_SYSKEYDOWN:
            // A key held down repeats; only its first message may show or hide the panel.
            if (Toggles(static_cast<int>(message.wParam), (message.lParam & (1LL << 30)) != 0)) return;
            input = { InputEvent::Key, KeyOf(static_cast<int>(message.wParam)), 1, HeldModifiers(), 0, 0 }; break;
        case WM_KEYUP: case WM_SYSKEYUP:
            input = { InputEvent::Key, KeyOf(static_cast<int>(message.wParam)), 0, HeldModifiers(), 0, 0 }; break;
        case WM_XBUTTONDOWN:
            Toggles(HIWORD(message.wParam) == XBUTTON1 ? VK_XBUTTON1 : VK_XBUTTON2, false); return;
        case WM_CHAR:
            if (message.wParam < 0x20 || message.wParam == 0x7F || message.wParam > 0xFFFF) return;
            input = { InputEvent::Character, static_cast<int>(message.wParam), 0, 0, 0, 0 }; break;
        case WM_MOUSEWHEEL:
        {
            POINT point{ static_cast<short>(LOWORD(message.lParam)), static_cast<short>(HIWORD(message.lParam)) };
            if (!ScreenToClient(message.hwnd, &point)) return;
            input = { InputEvent::Wheel, GET_WHEEL_DELTA_WPARAM(message.wParam), 0, 0, static_cast<float>(point.x), static_cast<float>(point.y) }; break;
        }
        case WM_LBUTTONDOWN: case WM_LBUTTONDBLCLK: input = { InputEvent::Button, 0, 1, 0, x, y }; break;
        case WM_LBUTTONUP: input = { InputEvent::Button, 0, 0, 0, x, y }; break;
        case WM_RBUTTONDOWN: case WM_RBUTTONDBLCLK: input = { InputEvent::Button, 1, 1, 0, x, y }; break;
        case WM_RBUTTONUP: input = { InputEvent::Button, 1, 0, 0, x, y }; break;
        case WM_MBUTTONDOWN: case WM_MBUTTONDBLCLK: input = { InputEvent::Button, 2, 1, 0, x, y }; break;
        case WM_MBUTTONUP: input = { InputEvent::Button, 2, 0, 0, x, y }; break;
        default: return;
        }
        // While nothing is drawn there is nobody to hand it to.
        if (!showing.load(std::memory_order_acquire)) return;
        AcquireSRWLockExclusive(&inputLock);
        if (inputCount < inputs.size()) inputs[inputCount++] = input;
        ReleaseSRWLockExclusive(&inputLock);
    }

    inline LRESULT CALLBACK MessageHook(int code, WPARAM wparam, LPARAM lparam)
    {
        const Callbacks::Inside inside(callbacks);
        if (code == HC_ACTION && wparam == PM_REMOVE && lparam != 0 && !stopping.load(std::memory_order_acquire))
        {
            const MSG& message = *reinterpret_cast<const MSG*>(lparam);
            if (message.hwnd && message.hwnd == window.load(std::memory_order_acquire)) Note(message);
        }
        return CallNextHookEx(nullptr, code, wparam, lparam);
    }

    // Hands the input gathered since the last frame to the drawing library.
    inline void Feed(ImGuiIO& io, unsigned bufferWidth, unsigned bufferHeight)
    {
        const HWND target = window.load(std::memory_order_acquire);
        const bool focused = target && GetForegroundWindow() == target;
        if (focused != hadFocus) { io.AddFocusEvent(focused); hadFocus = focused; }
        POINT point{};
        RECT client{};
        const bool measured = target && GetClientRect(target, &client) && client.right > 0 && client.bottom > 0;
        // The frame can be larger or smaller than the window it is shown in.
        const float scaleX = measured ? static_cast<float>(bufferWidth) / static_cast<float>(client.right) : 1.0f;
        const float scaleY = measured ? static_cast<float>(bufferHeight) / static_cast<float>(client.bottom) : 1.0f;
        const bool inside = focused && measured && GetCursorPos(&point) && ScreenToClient(target, &point);
        std::array<InputEvent, 128> taken;
        AcquireSRWLockExclusive(&inputLock);
        // Without focus nothing that was heard counts.
        const size_t count = focused ? inputCount : 0;
        for (size_t i = 0; i < count; ++i) { taken[i] = inputs[i]; taken[i].x *= scaleX; taken[i].y *= scaleY; }
        inputCount = 0;
        ReleaseSRWLockExclusive(&inputLock);
        Replay(io, taken.data(), count, inside, static_cast<float>(point.x) * scaleX, static_cast<float>(point.y) * scaleY);
    }

    // Gives back everything the drawing took. Runs once: on the drawing thread when the bridge is about
    // to unload, or on the unloading thread when the game is not drawing at all.
    inline void Release()
    {
        if (released.exchange(true, std::memory_order_acq_rel)) return;
        if (boundDevice) { ImGui_ImplDX11_Shutdown(); boundDevice = nullptr; }
        if (contextCreated) { ImGui::DestroyContext(); contextCreated = false; }
    }

    // Takes the listener away. Windows must confirm it, or say that it was no longer there (the window's
    // thread has ended): otherwise the listener may still be called, and the bridge must stay loaded.
    inline void Unlisten()
    {
        const HHOOK old = messageHook.exchange(nullptr, std::memory_order_acq_rel);
        if (old && !UnhookWindowsHookEx(old) && GetLastError() != ERROR_INVALID_HOOK_HANDLE) listenerStuck.store(true, std::memory_order_release);
    }

    // Listens to the messages of the game's window: one thread's queue only, the thread that owns the window.
    inline void ListenTo(HWND target)
    {
        if (!target || (window.load(std::memory_order_acquire) == target && messageHook.load(std::memory_order_acquire))) return;
        Unlisten();
        if (stopping.load(std::memory_order_acquire)) return;
        window.store(target, std::memory_order_release);
        messageHook.store(SetWindowsHookExW(WH_GETMESSAGE, &MessageHook, nullptr, GetWindowThreadProcessId(target, nullptr)), std::memory_order_release);
    }

    // The listener is needed before anything is drawn: the key it hears is what opens the panel. It is
    // there while a key is set or the panel is shown, and gone otherwise.
    inline void Listen(void* self, bool needed)
    {
        const bool listening = messageHook.load(std::memory_order_acquire) != nullptr;
        if (!needed)
        {
            if (listening) Unlisten();
            return;
        }
        const unsigned long long now = GetTickCount64();
        if (listening || now - listenTick < 500) return;
        listenTick = now;
        ID3D11DeviceContext* context = nullptr;
        lockContext(self, &context);
        IDXGISwapChain* const chain = *reinterpret_cast<IDXGISwapChain**>(static_cast<unsigned char*>(self) + 0x48);
        DXGI_SWAP_CHAIN_DESC description{};
        const HWND target = chain && SUCCEEDED(chain->GetDesc(&description)) ? description.OutputWindow : nullptr;
        unlockContext(self, &context);
        ListenTo(target);
    }

    inline bool Start(ID3D11Device* device, ID3D11DeviceContext* context, IDXGISwapChain* chain)
    {
        if (device == refusedDevice) return false;
        if (boundDevice) { ImGui_ImplDX11_Shutdown(); boundDevice = nullptr; }
        DXGI_SWAP_CHAIN_DESC description{};
        if (FAILED(chain->GetDesc(&description)) || !description.OutputWindow) { refusedDevice = device; return false; }
        if (!contextCreated)
        {
            ImGui::CreateContext();
            ImGuiIO& io = ImGui::GetIO();
            // The library never reads or writes a file here (OverlayConfig.h); these two names say so as well.
            io.IniFilename = nullptr;
            io.LogFilename = nullptr;
            io.ConfigFlags |= ImGuiConfigFlags_NoMouseCursorChange;
            io.Fonts->AddFontDefaultVector();
            contextCreated = true;
            appliedScale = 0;
            QueryPerformanceFrequency(&clockRate);
            QueryPerformanceCounter(&clockLast);
        }
        if (!ImGui_ImplDX11_Init(device, context)) { refusedDevice = device; return false; }
        boundDevice = device;
        refusedDevice = nullptr;
        // A new device can come with a new window.
        ListenTo(description.OutputWindow);
        return true;
    }

    // Draws the panel onto the frame the game is about to show. The caller holds the renderer's lock.
    inline bool Render(ID3D11Device* device, ID3D11DeviceContext* context, IDXGISwapChain* chain, const Model& shown, bool wantOpen)
    {
        if (device != boundDevice && !Start(device, context, chain)) return false;
        ID3D11Texture2D* buffer = nullptr;
        if (FAILED(chain->GetBuffer(0, __uuidof(ID3D11Texture2D), reinterpret_cast<void**>(&buffer))) || !buffer) return false;
        D3D11_TEXTURE2D_DESC size{};
        buffer->GetDesc(&size);
        ID3D11RenderTargetView* target = nullptr;
        const HRESULT created = device->CreateRenderTargetView(buffer, nullptr, &target);
        buffer->Release();
        if (FAILED(created) || !target || size.Width == 0 || size.Height == 0) { if (target) target->Release(); return false; }
        width.store(size.Width, std::memory_order_relaxed);
        height.store(size.Height, std::memory_order_relaxed);

        ImGuiIO& io = ImGui::GetIO();
        io.DisplaySize = ImVec2(static_cast<float>(size.Width), static_cast<float>(size.Height));
        LARGE_INTEGER now{};
        QueryPerformanceCounter(&now);
        io.DeltaTime = std::clamp(clockRate.QuadPart > 0 ? static_cast<float>(now.QuadPart - clockLast.QuadPart) / static_cast<float>(clockRate.QuadPart) : 1.0f / 60.0f, 0.0005f, 0.25f);
        clockLast = now;
        // Text as large as on a 1080-line screen, times what the player chose.
        const float scale = std::clamp(static_cast<float>(size.Height) / 1080.0f, 0.75f, 3.0f) * static_cast<float>(scalePercent.load(std::memory_order_relaxed)) / 100.0f;
        if (scale < appliedScale - 0.01f || scale > appliedScale + 0.01f) { ApplyStyle(scale); appliedScale = scale; }
        if (!wasShowing)
        {
            // Keys and buttons that went down before the panel was hidden must not still count as held.
            io.ClearEventsQueue();
            io.ClearInputKeys();
            io.ClearInputMouse();
            AcquireSRWLockExclusive(&inputLock);
            inputCount = 0;
            ReleaseSRWLockExclusive(&inputLock);
            wasShowing = true;
            showing.store(true, std::memory_order_release);
        }
        Feed(io, size.Width, size.Height);
        ImGui_ImplDX11_NewFrame();
        ImGui::NewFrame();
        LockedSink sink;
        const bool silent = GetTickCount64() - commandTick.load(std::memory_order_relaxed) > 4000;
        const bool stale = wantOpen && openings.Stale();
        const bool keep = ui.Draw(shown, sink, wantOpen, silent, stale);
        if (wantOpen && !keep) open.store(false, std::memory_order_release);
        ImGui::Render();
        wantMouse.store(io.WantCaptureMouse, std::memory_order_release);
        wantKeyboard.store(io.WantCaptureKeyboard, std::memory_order_release);
        wantText.store(io.WantTextInput, std::memory_order_release);

        // The library saves and restores the drawing state it changes; the target it draws to is ours to put back.
        ID3D11RenderTargetView* before[D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT]{};
        ID3D11DepthStencilView* depth = nullptr;
        context->OMGetRenderTargets(D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT, before, &depth);
        context->OMSetRenderTargets(1, &target, nullptr);
        ImGui_ImplDX11_RenderDrawData(ImGui::GetDrawData());
        context->OMSetRenderTargets(D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT, before, depth);
        for (ID3D11RenderTargetView* view : before) if (view) view->Release();
        if (depth) depth->Release();
        target->Release();
        frames.fetch_add(1, std::memory_order_relaxed);
        return true;
    }

    inline void Hide()
    {
        if (wasShowing) { wasShowing = false; showing.store(false, std::memory_order_release); }
        wantMouse.store(false, std::memory_order_release);
        wantKeyboard.store(false, std::memory_order_release);
        wantText.store(false, std::memory_order_release);
    }

    inline void Frame(void* self)
    {
        frameTick.store(GetTickCount64(), std::memory_order_release);
        if (stopping.load(std::memory_order_acquire))
        {
            // The game gets its input back at once, also if the bridge then has to stay loaded.
            Hide();
            if (released.load(std::memory_order_acquire)) return;
            ID3D11DeviceContext* context = nullptr;
            lockContext(self, &context);
            Release();
            unlockContext(self, &context);
            return;
        }
        AcquireSRWLockShared(&lock);
        std::shared_ptr<const Model> shown = model;
        ReleaseSRWLockShared(&lock);
        static const Model nothing;
        const Model& description = shown ? *shown : nothing;
        const bool wantOpen = open.load(std::memory_order_acquire);
        const bool wanted = wantOpen || ui.Question(description) != nullptr;
        Listen(self, wanted || hotkey.load(std::memory_order_acquire) != 0);
        // Hidden, and no question waiting: the frame is left alone.
        if (!wanted) { Hide(); if (state.load(std::memory_order_relaxed) != 3) state.store(1, std::memory_order_relaxed); return; }
        ID3D11DeviceContext* context = nullptr;
        lockContext(self, &context);
        ID3D11Device* const device = getDevice(self);
        IDXGISwapChain* const chain = *reinterpret_cast<IDXGISwapChain**>(static_cast<unsigned char*>(self) + 0x48);
        const bool drawn = context && device && chain && Render(device, context, chain, description, wantOpen);
        unlockContext(self, &context);
        if (!drawn) Hide();
        state.store(drawn ? 2 : 3, std::memory_order_relaxed);
    }

    inline void __fastcall PresentSurfaceHook(void* self, void* surface)
    {
        const Callbacks::Inside inside(callbacks);
        // Only the game's main picture, not a secondary surface.
        if (self && surface && surface == *reinterpret_cast<void**>(static_cast<unsigned char*>(self) + 0x5190)) Frame(self);
        originalPresentSurface(self, surface);
    }

    inline int __fastcall KeyEventsHook(const void* input) { const Callbacks::Inside inside(callbacks); return Holding(wantKeyboard) ? 0 : originalKeyEvents(input); }
    inline int __fastcall MouseEventsHook(const void* input) { const Callbacks::Inside inside(callbacks); return Holding(wantMouse) ? 0 : originalMouseEvents(input); }
    inline bool __fastcall ButtonDownHook(const void* input, int button) { const Callbacks::Inside inside(callbacks); return Holding(wantKeyboard) ? false : originalButtonDown(input, button); }

    // A companion connected or left: nothing of the last one stays on screen.
    inline void Reset()
    {
        stage.Clear();
        std::shared_ptr<const Model> old;
        AcquireSRWLockExclusive(&lock);
        old.swap(model);
        events = Events();
        ReleaseSRWLockExclusive(&lock);
        open.store(false, std::memory_order_release);
        // Without a companion the key must not open a panel nobody answers; the next one sets it again.
        hotkey.store(0, std::memory_order_release);
        hotkeyModifiers.store(0, std::memory_order_release);
    }

    // Answers the text after "UI\t" of a command. Runs on the pipe thread; nothing here runs in the game.
    inline void Command(const char* argument, char* response, size_t size)
    {
        const Parsed parsed = Parse(argument);
        if (parsed.request == Request::Invalid) { strcpy_s(response, size, "ERROR INVALID_UI_COMMAND"); return; }
        commandTick.store(GetTickCount64(), std::memory_order_relaxed);
        strcpy_s(response, size, "OK UI");
        switch (parsed.request)
        {
        case Request::Begin: stage.Begin(); break;
        case Request::Add:
            if (!stage.Add(parsed.text)) strcpy_s(response, size, "ERROR UI_DESCRIPTION_TOO_LONG");
            break;
        case Request::Commit:
        {
            std::shared_ptr<const Model> next = stage.Commit(parsed.number);
            if (!next) { strcpy_s(response, size, "ERROR UI_INVALID_DESCRIPTION"); break; }
            AcquireSRWLockExclusive(&lock);
            model.swap(next);
            ReleaseSRWLockExclusive(&lock);
            openings.Described(parsed.second);
            break;
        }
        case Request::Poll:
            AcquireSRWLockExclusive(&lock);
            events.Format(parsed.number, (open.load(std::memory_order_acquire) ? 1 : 0) | (Holding(wantKeyboard) ? 2 : 0), openings.Current(), response, size);
            ReleaseSRWLockExclusive(&lock);
            break;
        case Request::Show: Show(parsed.number != 0); break;
        case Request::Key:
            hotkey.store(static_cast<int>(parsed.number), std::memory_order_release);
            hotkeyModifiers.store(static_cast<int>(parsed.second), std::memory_order_release);
            break;
        case Request::Scale: scalePercent.store(static_cast<int>(parsed.number), std::memory_order_relaxed); break;
        case Request::Status:
            sprintf_s(response, size, "OK UI_STATUS %d %d %llu %u %u %d", state.load(), open.load() ? 1 : 0, frames.load(), width.load(), height.load(),
                messageHook.load(std::memory_order_acquire) ? 1 : 0);
            break;
        default: break;
        }
    }

    // First half of unloading, before the hooks are disabled: stop listening, and let the drawing thread
    // give back what it took on its next frame.
    inline void Stop()
    {
        if (!available) return;
        stopping.store(true, std::memory_order_release);
        open.store(false, std::memory_order_release);
        Unlisten();
        for (int i = 0; i < 60 && !released.load(std::memory_order_acquire) && GetTickCount64() - frameTick.load(std::memory_order_acquire) < 1000; ++i) Sleep(10);
    }

    // Second half, after the hooks were disabled (`hooksOff`: whether that worked): wait until no thread is
    // inside any of this file's five hooks any more. Returns false when the bridge must stay loaded: a
    // thread is still inside after the wait (a frame that is shown slowly, for example) and will come
    // back into this code, or a hook or the listener could not be confirmed gone and may be entered again.
    inline bool Finish(bool hooksOff)
    {
        if (!available) return true;
        // A frame that was already under way when Stop ran may have put the listener back: take it away
        // once that frame is over, and wait once more for a message that was passing through it.
        for (int round = 0; round < 2; ++round)
        {
            callbacks.Drain(300, [] { Sleep(10); });
            Unlisten();
        }
        // For a thread between the entry of a hook and its count, or between its count and its return.
        Sleep(30);
        if (!MayUnload(hooksOff, !listenerStuck.load(std::memory_order_acquire), callbacks)) return false;
        // The game was not drawing (minimised, or between screens): nothing else can be inside now.
        Release();
        return true;
    }

    inline bool IsBuild(HMODULE module, DWORD timestamp, DWORD size)
    {
        using SupportedBuilds::Build;
        return SupportedBuilds::Identify(module, { { Build::V1312, timestamp, size }, { Build::Unknown, 0, 0 }, { Build::Unknown, 0, 0 } }) == Build::V1312;
    }

    inline void Initialize(HMODULE engine)
    {
        // Under Direct3D 9 the game loads Direct3D.dll instead, and the panel stays off.
        const HMODULE renderer = GetModuleHandleW(L"Direct3D11.dll"), inputModule = GetModuleHandleW(L"DirectInput.dll");
        if (!renderer || !inputModule || SupportedBuilds::Engine(engine) != SupportedBuilds::Build::V1312) return;
        if (!IsBuild(renderer, 0x6AF77434, 0x28000) || !IsBuild(inputModule, 0x6AF77439, 0x13000)) return;
        const auto find = [](HMODULE module, const char* name) { return reinterpret_cast<void*>(GetProcAddress(module, name)); };
        void* const present = find(renderer, "?PresentSurface@Direct3DDevice11@GAME@@UEAAXPEAVRenderSurface@2@@Z");
        void* const take = find(renderer, "?LockContext@Direct3DDevice11@GAME@@QEAAXAEAPEAUID3D11DeviceContext@@@Z");
        void* const give = find(renderer, "?UnlockContext@Direct3DDevice11@GAME@@QEAAXAEAPEAUID3D11DeviceContext@@@Z");
        void* const device = find(renderer, "?GetDevice@Direct3DDevice11@GAME@@QEBAPEAUID3D11Device@@XZ");
        void* const keys = find(inputModule, "?GetNumKeyEvents@DirectInputDevice@GAME@@UEBAHXZ");
        void* const mouse = find(inputModule, "?GetNumMouseEvents@DirectInputDevice@GAME@@UEBAHXZ");
        void* const down = find(inputModule, "?IsButtonDown@DirectInputDevice@GAME@@UEBA_NW4Button@InputDevice@2@@Z");
        // Each function must sit where it was read and be, byte for byte, the code that was read.
        using LootWatch::Fingerprint;
        using LootWatch::Starts;
        if (!Fingerprint(renderer, present, 0x7C40, 0x68, 0x8C2C18EEDBC176E3ULL) ||
            !Fingerprint(renderer, take, 0x53E0, 0x36, 0xA1E36DC0D3ED9A94ULL) ||
            !Fingerprint(inputModule, down, 0x3A60, 0x3D, 0x0A72A361E3DB2E5CULL) ||
            !Fingerprint(inputModule, keys, 0x3AA0, 0x27, 0x33228E75515A9355ULL) ||
            !Fingerprint(inputModule, mouse, 0x4810, 0x2D, 0x963AC51389B62039ULL)) return;
        // "add rcx, 0x52C0; mov qword ptr [rdx], 0; jmp <leave the lock>" and "mov rax, [rcx + 0x38]; ret".
        if (give != reinterpret_cast<const unsigned char*>(renderer) + 0x5420 ||
            !Starts(give, { 0x48, 0x81, 0xC1, 0xC0, 0x52, 0x00, 0x00, 0x48, 0xC7, 0x02, 0x00, 0x00, 0x00, 0x00, 0x48, 0xFF, 0x25 }) ||
            device != reinterpret_cast<const unsigned char*>(renderer) + 0x53D0 || !Starts(device, { 0x48, 0x8B, 0x41, 0x38, 0xC3 })) return;
        lockContext = reinterpret_cast<ContextFn>(take);
        unlockContext = reinterpret_cast<ContextFn>(give);
        getDevice = reinterpret_cast<GetDeviceFn>(device);
        struct Hook { void* target; void* replacement; void** original; };
        const Hook hooks[] = {
            { present, reinterpret_cast<void*>(&PresentSurfaceHook), reinterpret_cast<void**>(&originalPresentSurface) },
            { keys, reinterpret_cast<void*>(&KeyEventsHook), reinterpret_cast<void**>(&originalKeyEvents) },
            { mouse, reinterpret_cast<void*>(&MouseEventsHook), reinterpret_cast<void**>(&originalMouseEvents) },
            { down, reinterpret_cast<void*>(&ButtonDownHook), reinterpret_cast<void**>(&originalButtonDown) } };
        size_t created = 0;
        for (; created < std::size(hooks); ++created)
            if (MH_CreateHook(hooks[created].target, hooks[created].replacement, hooks[created].original) != MH_OK) break;
        bool enabled = created == std::size(hooks);
        // The getters first, the drawing last: the panel can never be drawn without its input guards.
        for (size_t i = std::size(hooks); enabled && i-- > 0;) enabled = MH_EnableHook(hooks[i].target) == MH_OK;
        if (!enabled)
        {
            for (size_t i = 0; i < created; ++i) { MH_DisableHook(hooks[i].target); MH_RemoveHook(hooks[i].target); }
            return;
        }
        available = true;
    }
}
