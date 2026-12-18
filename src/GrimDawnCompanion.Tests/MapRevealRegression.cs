using GrimDawnCompanion.Core;
using System.Text.RegularExpressions;
using System.Xml.Linq;

internal static class MapRevealRegression
{
    public static void Run(string root, Action<bool, string> require)
    {
        static string Outcome(string reply)
        {
            try { return MapRevealStatus.Parse(reply) ? "on" : "off"; }
            catch (InvalidOperationException failure) { return failure.Message; }
        }
        require(Outcome("OK MAP_REVEAL 1") == "on" && Outcome("OK MAP_REVEAL 0") == "off" &&
                MapRevealStatus.Command(true) == "MAP\tREVEAL\tON" && MapRevealStatus.Command(false) == "MAP\tREVEAL\tOFF",
            "map reveal commands and confirmed states use the bridge's wire text");
        require(new[] { "OK MAP_REVEAL", "OK MAP_REVEAL 2", "OK MAP_REVEAL 1 extra", "ok map_reveal 1", "", "PONG 38 READY", "OK ASSISTS 1 0 0 100" }
                    .All(reply => Outcome(reply) == "Invalid map reveal status.") &&
                Outcome("ERROR MAP_REVEAL_UNAVAILABLE") == "ERROR MAP_REVEAL_UNAVAILABLE",
            "an unexpected map reveal reply is never read as on or off, and a refusal keeps the bridge's text");

        var handshake = typeof(GameBridgeClient).GetMethod("ParseHandshake",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var client = new GameBridgeClient();
        try
        {
            handshake.Invoke(client, new object[] { "PONG 38 READY CAPS=GAMEPLAY_ASSISTS,ASSIST_SPEED_500" });
            var withoutCapability = client.SupportsMapReveal;
            handshake.Invoke(client, new object[] { "PONG 38 READY CAPS=GAMEPLAY_ASSISTS," + MapRevealStatus.Capability });
            var refusedUnconnected = false;
            try { client.SetMapRevealAsync(true).GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { refusedUnconnected = true; }
            require(!withoutCapability && client.SupportsMapReveal && refusedUnconnected,
                "map reveal is offered only by a bridge that announces it, and nothing is sent without a connection");
        }
        finally { client.DisposeAsync().AsTask().GetAwaiter().GetResult(); }

        var bridgeDir = Path.Combine(root, "src", "GrimDawnBridge");
        var reveal = File.ReadAllText(Path.Combine(bridgeDir, "MapReveal.h"));
        var bridge = File.ReadAllText(Path.Combine(bridgeDir, "Bridge.cpp"));
        static string Section(string source, string start, string end) => source.Split(start, 2)[1].Split(end, 2)[0];

        // The values come from the 1.3.1.2 Engine.dll itself. Changing one means reading the game file again.
        require(reveal.Contains("if (SupportedBuilds::Engine(engine) != SupportedBuilds::Build::V1312) return;", StringComparison.Ordinal) &&
                reveal.Contains("Fingerprint(engine, update, 0x8C370, 0x17C, 0xBFFF16A8C376F4D3ULL)", StringComparison.Ordinal) &&
                reveal.Contains("Fingerprint(engine, create, 0x8CB20, 0x88, 0x3354200E1C60BAF8ULL)", StringComparison.Ordinal) &&
                reveal.Contains("Fingerprint(engine, destroy, 0x8BFB0, 0x63, 0x230178BC2B87D190ULL)", StringComparison.Ordinal) &&
                reveal.Contains("Fingerprint(engine, inFog, 0x218E60, 0x63, 0x54E3A771C09B9627ULL)", StringComparison.Ordinal) &&
                reveal.Contains("if (!target || target != reinterpret_cast<const unsigned char*>(module) + rva) return false;", StringComparison.Ordinal),
            "map reveal switches on only for the audited 1.3.1.2 Engine.dll whose four functions match in place and in code");
        require(reveal.Contains("!Starts(texture, { 0x48, 0x8B, 0x41, 0x08, 0xC3 })", StringComparison.Ordinal) &&
                reveal.Contains("!Starts(cells, { 0x48, 0x8B, 0x41, 0x10, 0xC3 })", StringComparison.Ordinal) &&
                reveal.Contains("!Starts(width, { 0x8B, 0x41, 0x18, 0xC3 })", StringComparison.Ordinal) &&
                reveal.Contains("!Starts(height, { 0x8B, 0x41, 0x1C, 0xC3 })", StringComparison.Ordinal) &&
                reveal.Contains("!Starts(refresh, { 0xC6, 0x41, 0x20, 0x01, 0xC3 })", StringComparison.Ordinal) &&
                reveal.Contains("sizeof(StandIn) == 0x28 && offsetof(StandIn, texture) == 0x08 && offsetof(StandIn, cells) == 0x10", StringComparison.Ordinal),
            "the stand-in object's layout is checked against the game's own accessors before anything is hooked");
        var hooks = Section(reveal, "const Hook hooks[] = {", "};");
        require(Regex.Matches(hooks, @"\{ (\w+), reinterpret_cast").Select(match => match.Groups[1].Value)
                    .SequenceEqual(new[] { "update", "create", "destroy", "inFog" }) &&
                Regex.Matches(reveal, "MH_CreateHook").Count == 1,
            "only the four functions that stand alone are hooked; the accessors whose code the linker shares are only called");

        // What "nothing in the save is changed" rests on.
        var refreshHook = Section(reveal, "inline void __fastcall UpdateTextureHook(void* fog)", "\n    }\n");
        require(refreshHook.Contains("if (refresh == Refresh::Clear) originalUpdateTexture(&standIn);", StringComparison.Ordinal) &&
                refreshHook.Contains("if (refresh == Refresh::Real) originalUpdateTexture(fog);", StringComparison.Ordinal) &&
                refreshHook.IndexOf("AcquireSRWLockExclusive(&lock);", StringComparison.Ordinal) <
                    refreshHook.IndexOf("ledger.OnRefresh(fog, usable)", StringComparison.Ordinal) &&
                reveal.Contains("standIn = { fogVtable, texture, clearCells, width, height, 1 };", StringComparison.Ordinal) &&
                reveal.Contains("inline unsigned char clearCells[MaxCells * 4]{};", StringComparison.Ordinal) &&
                reveal.Contains("static_cast<size_t>(width) * static_cast<size_t>(height) > MaxCells) return false;", StringComparison.Ordinal),
            "a revealed texture is filled from the bridge's own clear cells through a stand-in, never through the game's object");
        require(!new[] { "memset", "memcpy(", "memmove", "WriteProcessMemory", "VirtualProtect", "CreateFile", "fopen" }
                    .Any(call => reveal.Contains(call, StringComparison.Ordinal)) &&
                Regex.Matches(reveal, @"markForRefresh\(").Count == 1 &&
                Section(reveal, "inline void Restore(void* fog)", "\n    }\n").Contains("__try { markForRefresh(fog); }", StringComparison.Ordinal),
            "the bridge never writes the game's fog data; its one write to a game object is the game's own refresh call when the reveal ends");
        var destroyHook = Section(reveal, "inline void __fastcall DestroyHook(void* fog)", "\n    }\n");
        require(destroyHook.IndexOf("ledger.Forget(fog);", StringComparison.Ordinal) is var forgotten && forgotten >= 0 &&
                forgotten < destroyHook.IndexOf("originalDestroy(fog);", StringComparison.Ordinal) &&
                Section(reveal, "inline void __fastcall CreateTextureHook(void* fog)", "\n    }\n").Contains("ledger.Forget(fog);", StringComparison.Ordinal) &&
                Section(reveal, "inline bool Set(bool value)", "\n    }\n")
                    .Contains("else ledger.SwitchOff([](const void* fog) { Restore(const_cast<void*>(fog)); });", StringComparison.Ordinal),
            "only live fog objects are remembered, and switching off restores every remembered one");

        var shutdown = Section(bridge, "if (strcmp(line, \"SHUTDOWN\") == 0)", "g_shutdownRequested = true;");
        var serve = Section(bridge, "void ServeClient(HANDLE pipe)", "DWORD WINAPI PipeThread");
        require(shutdown.Contains("MapReveal::Set(false);", StringComparison.Ordinal) &&
                Regex.Matches(serve, Regex.Escape("MapReveal::Set(false);")).Count == 2 &&
                serve.IndexOf("MapReveal::Set(false);", StringComparison.Ordinal) < serve.IndexOf("ReadFile(", StringComparison.Ordinal) &&
                serve.LastIndexOf("MapReveal::Set(false);", StringComparison.Ordinal) > serve.IndexOf("ReadFile(", StringComparison.Ordinal),
            "the reveal ends when a companion connects, when it disconnects and before the bridge unloads");
        require(bridge.Contains("if (MapReveal::available) strcat_s(capabilities, \"," + MapRevealStatus.Capability + "\");", StringComparison.Ordinal) &&
                bridge.Contains("if (!MapReveal::available) { Reply(pipe, \"ERROR MAP_REVEAL_UNAVAILABLE\"); return; }", StringComparison.Ordinal) &&
                bridge.Contains("Reply(pipe, MapReveal::on.load() ? \"OK MAP_REVEAL 1\" : \"OK MAP_REVEAL 0\"); return;", StringComparison.Ordinal) &&
                bridge.Contains("MapReveal::Initialize(engine); g_ready = true;", StringComparison.Ordinal),
            "the bridge announces map reveal only when it is available and answers every reveal command with its state");
        // strcat_s aborts the game when the capability line outgrows its buffer.
        var capabilityBlock = Section(bridge, "char capabilities[512] = ", "Reply(pipe, capabilities)");
        var longest = Regex.Matches(capabilityBlock, "\"((?:[^\"\\\\]|\\\\.)*)\"").Select(match => match.Groups[1].Value)
            .Where(text => !text.Contains(' ') || text.StartsWith("PONG", StringComparison.Ordinal)).Sum(text => text.Length);
        require(longest is > 300 and < 500, "the longest capability line still fits the bridge's 512-byte buffer with room to spare");

        var appDir = Path.Combine(root, "src", "GrimDawnCompanion.App");
        var window = File.ReadAllText(Path.Combine(appDir, "MainWindow.xaml.cs"));
        var page = File.ReadAllText(Path.Combine(appDir, "MainWindow.MapReveal.cs"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var radarTab = XDocument.Load(Path.Combine(appDir, "MainWindow.xaml")).Descendants(presentation + "TabItem")
            .Single(tab => (string?)tab.Attribute("Header") == "In-Game Radar");
        var box = radarTab.Descendants(presentation + "CheckBox").Single(candidate => (string?)candidate.Attribute(xaml + "Name") == "MapRevealBox");
        require((string?)box.Attribute("Click") == "ToggleMapReveal" && box.Attribute("IsChecked") is null &&
                box.Attribute("Checked") is null && box.Attribute("Unchecked") is null &&
                radarTab.Descendants(presentation + "TextBlock").Any(text => (string?)text.Attribute(xaml + "Name") == "MapRevealStatusText") &&
                radarTab.ToString().Contains("nothing is written to your save", StringComparison.Ordinal),
            "the map reveal switch sits on the In-Game Radar tab, starts unticked and acts on clicks only");
        var settings = window.Split("internal sealed class AppSettings", 2)[1];
        require(settings.Contains("public bool RevealMap { get; set; }\n", StringComparison.Ordinal) &&
                window.Contains("StartGameplayAssistUi();\n            StartMapRevealUi();", StringComparison.Ordinal) &&
                Regex.Matches(window, Regex.Escape("SuspendMapRevealUi();")).Count == 2 &&
                window.Contains("ApplyMapRevealSettings();", StringComparison.Ordinal),
            "the map reveal choice is saved, starts off, is applied after connecting and is dropped on disconnect and on close");
        require(Regex.Matches(page, Regex.Escape("_bridge.SetMapRevealAsync(")).Count == 1 &&
                page.Contains("if (!_bridge.SupportsMapReveal) { MapRevealStatusText.Text = MapRevealUnavailableText; return; }", StringComparison.Ordinal) &&
                page.Contains("MapRevealStatusText.Text = confirmed ? MapRevealOnText : MapRevealOffText;", StringComparison.Ordinal) &&
                !page.Contains("MessageBox", StringComparison.Ordinal),
            "the app sends one reveal command per change, shows what the bridge confirmed and never asks an unsupported bridge");
    }
}
