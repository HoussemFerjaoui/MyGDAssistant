using GrimDawnCompanion.Core;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

internal static class AssistHotkeyRegression
{
    private static bool Valid(AssistHotkey hotkey)
    {
        try { hotkey.Validate(); return true; }
        catch (InvalidDataException) { return false; }
    }

    public static void Run(string root, Action<bool, string> require)
    {
        require(new[] { new AssistHotkey(0x75, 0), new AssistHotkey(0x41, 0), new AssistHotkey(0x39, 4), new AssistHotkey(0x60, 2),
                new AssistHotkey(0x69, 7), new AssistHotkey(AssistHotkey.MouseSide1, 0), new AssistHotkey(AssistHotkey.MouseSide2, 1) }.All(Valid),
            "assist hotkeys accept letters, numbers, F-keys, numpad numbers and mouse side buttons, alone or with Ctrl, Alt or Shift");
        // Escape, Space, Tab, Backspace, Delete, the three main mouse buttons, numpad *, F13, the Windows modifier.
        require(!new[] { new AssistHotkey(0x1B, 0), new AssistHotkey(0x20, 0), new AssistHotkey(0x09, 0), new AssistHotkey(0x08, 0),
                new AssistHotkey(0x2E, 0), new AssistHotkey(0x01, 0), new AssistHotkey(0x02, 0), new AssistHotkey(0x04, 0),
                new AssistHotkey(0x6A, 0), new AssistHotkey(0x7C, 0), new AssistHotkey(0, 0), new AssistHotkey(0x75, 8),
                new AssistHotkey(0x75, -1) }.Any(Valid),
            "assist hotkeys reject navigation keys, main mouse buttons, the Windows modifier and unknown keys");
        require(new AssistHotkey(0x75, 0).ToString() == "F6" && new AssistHotkey(0x70, 0).ToString() == "F1" &&
                new AssistHotkey(0x7B, 1).ToString() == "Alt+F12" && new AssistHotkey(0x41, 7).ToString() == "Ctrl+Alt+Shift+A" &&
                new AssistHotkey(0x30, 0).ToString() == "0" && new AssistHotkey(0x60, 2).ToString() == "Ctrl+Num0" &&
                new AssistHotkey(0x69, 0).ToString() == "Num9" && new AssistHotkey(AssistHotkey.MouseSide1, 0).ToString() == "Mouse4" &&
                new AssistHotkey(AssistHotkey.MouseSide2, 4).ToString() == "Shift+Mouse5",
            "assist hotkeys have readable stable labels");
        require(Enumerable.Range(0, 16).All(new AssistHotkey(0x75, 0).Matches) &&
                new[] { 2, 3, 6, 7, 10 }.All(new AssistHotkey(0x75, 2).Matches) &&
                !new[] { 0, 1, 4, 5, 8 }.Any(new AssistHotkey(0x75, 2).Matches),
            "an assist hotkey needs its own modifiers held and ignores extra ones such as Shift");
        require(JsonSerializer.Deserialize<AssistHotkey>(JsonSerializer.Serialize(new AssistHotkey(0x75, 4))) == new AssistHotkey(0x75, 4),
            "assist hotkey survives a settings round trip");

        var off = new GameplayAssistStatus(7, 42, 1, 100);
        var turnedOn = GameplayAssistSelection.Toggle(off, 8, true, 165);
        var on = new GameplayAssistStatus(8, 42, turnedOn.Mask, turnedOn.SpeedPercent);
        var turnedOff = GameplayAssistSelection.Toggle(on, 8, false, 165);
        require(turnedOn == new GameplayAssistSelection(9, 165) && turnedOff == new GameplayAssistSelection(1, 100) &&
                GameplayAssistSelection.Toggle(new GameplayAssistStatus(9, 42, turnedOff.Mask, turnedOff.SpeedPercent), 8, true, 165) == turnedOn,
            "toggling Movement Speed off and on returns to the remembered speed and leaves other assists alone");

        // What happens after a failed assist command is decided in Core, so it runs here instead of being pinned as text.
        static TimeSpan? Recheck(string reply)
        {
            try { GameplayAssistStatus.Parse(reply); return TimeSpan.MinValue; }
            catch (Exception failure) { return GameplayAssistStatus.RecheckDelay(failure); }
        }
        require(new[] { "ERROR ASSISTS_EXPIRED_OR_STOPPED", "ERROR ASSISTS_CONTEXT_CHANGED_OR_EXPIRED", "ERROR ASSISTS_SPEED_CLEANUP_PENDING" }
                .All(reply => Recheck(reply) == TimeSpan.FromSeconds(1)) &&
                new[] { "ERROR GAME_THREAD_TIMEOUT", "ERROR QUEUE_FULL" }.All(reply => Recheck(reply) == TimeSpan.FromSeconds(10)),
            "a refusal sent by the bridge allows the status to be read again, and only rarely while the game is stalled");
        require(new[] { "OK ASSISTS 0 42 1 100", "OK ASSISTS 1 42 16 100", "PONG 38 READY", "", "ERROR", "error assists_expired" }
                .All(reply => Recheck(reply) is null) &&
                new Exception[] { new OperationCanceledException(), new TaskCanceledException(), new TimeoutException("ERROR GAME_THREAD_TIMEOUT"),
                    new IOException("ERROR ASSISTS_EXPIRED_OR_STOPPED"), new ObjectDisposedException("pipe"),
                    new InvalidOperationException("The game bridge is disconnected.") }
                .All(failure => GameplayAssistStatus.RecheckDelay(failure) is null),
            "a timeout, a cancelled call, a broken pipe or an unreadable reply is never rechecked automatically");
        require(Enumerable.Range(0, 16).All(mask =>
                    new GameplayAssistStatus(3, 42, (uint)mask, (mask & 8) == 0 ? 100u : 150u).CanResumeAfterRefusal == (mask == 0)) &&
                new GameplayAssistStatus(3, 0, 0, 100).CanResumeAfterRefusal,
            "controls come back after a refusal only when the game confirms that every assist is off");

        var appDir = Path.Combine(root, "src", "GrimDawnCompanion.App");
        var assists = File.ReadAllText(Path.Combine(appDir, "MainWindow.GameplayAssists.cs"));
        var bookmarks = File.ReadAllText(Path.Combine(appDir, "MainWindow.Bookmarks.cs"));
        var window = File.ReadAllText(Path.Combine(appDir, "MainWindow.xaml.cs"));
        static string Body(string source, string signature) => source.Split(signature, 2)[1].Split("\n    private ", 2)[0];
        var press = Body(assists, "private void PollAssistSpeedHotkey(");
        require(assists.Contains("await ChangeGameplayAssistsAsync(status,", StringComparison.Ordinal) &&
                assists.Contains("GameplayAssistSelection.Toggle(status, 8, (status.Mask & 8) == 0, RememberedAssistSpeed)", StringComparison.Ordinal) &&
                press.Contains("if (_assistChanging || _shutdownStarted) return;", StringComparison.Ordinal) &&
                press.Contains("if (_assistSuspended || _assistStatus is not { } status) { PlayAssistCue(AssistCue.Unavailable); return; }", StringComparison.Ordinal) &&
                press.Contains("if (status.PlayerId == 0) return;", StringComparison.Ordinal) &&
                press.IndexOf("if (status.PlayerId == 0) return;", StringComparison.Ordinal) <
                    press.IndexOf("ToggleAssistSpeedFromHotkeyAsync(status)", StringComparison.Ordinal),
            "the hotkey uses the confirmed-state change path, only for a loaded character and never during a change or after uncertainty");
        require(bookmarks.Contains("PollAssistSpeedHotkey(focused && _ownsBookmarkHotkeys, modifiers);", StringComparison.Ordinal) &&
                press.Contains("if (!_assistSpeedKeyEdge.Update(AssistKeyPressed(hotkey.Key), hotkeysLive && hotkey.Matches(heldModifiers))) return;", StringComparison.Ordinal),
            "the hotkey fires once per press and only while Grim Dawn has focus and this instance owns hotkeys");
        var recheck = Body(assists, "private async void RecheckGameplayAssists()");
        require(recheck.Contains("await _bridge.GetGameplayAssistsAsync(_lifetime.Token)", StringComparison.Ordinal) &&
                recheck.Contains("if (!state.CanResumeAfterRefusal)", StringComparison.Ordinal) &&
                recheck.IndexOf("if (!state.CanResumeAfterRefusal)", StringComparison.Ordinal) <
                    recheck.IndexOf("_assistRecovering = _assistSuspended = false;", StringComparison.Ordinal) &&
                !new[] { "PulseGameplayAssistsAsync", "SetGameplayAssistsAsync", "StopGameplayAssistsAsync", "ChangeGameplayAssistsAsync" }
                    .Any(command => recheck.Contains(command, StringComparison.Ordinal)),
            "rechecking after a refusal only reads the status and resumes only when the game confirms all assists are off");
        require(Body(assists, "private void FailGameplayAssistUi(").Contains("_assistRecovering = recheck is not null;", StringComparison.Ordinal) &&
                Body(assists, "private void FailGameplayAssistUi(").Contains("GameplayAssistStatus.RecheckDelay(ex)", StringComparison.Ordinal) &&
                Body(assists, "private async void PollGameplayAssists(").Contains("if (_assistRecovering) { RecheckGameplayAssists(); return; }", StringComparison.Ordinal) &&
                Body(assists, "private void StartGameplayAssistUi()").Contains("_assistSuspended = _assistRecovering = false;", StringComparison.Ordinal) &&
                Body(assists, "private void SuspendGameplayAssistUi()").Contains("_assistRecovering = false;", StringComparison.Ordinal),
            "only a bridge refusal starts rechecking, the poll sends nothing else meanwhile, and connecting or disconnecting ends it");
        require(assists.Contains("bookmark.Hotkey?.Key == key", StringComparison.Ordinal) &&
                bookmarks.Contains("_settings.AssistSpeedHotkey?.Key == hotkey.Key", StringComparison.Ordinal),
            "the Movement Speed hotkey and bookmark hotkeys cannot share a key in either direction");
        var settings = window.Split("internal sealed class AppSettings", 2)[1];
        require(Regex.Matches(settings, @"public \S+ (Assist\w+) \{ get; set; \}").Select(match => match.Groups[1].Value)
                .SequenceEqual(new[] { "AssistSpeedHotkey", "AssistSpeedPercent", "AssistHotkeySound" }),
            "only the hotkey, the chosen speed and the tone option are saved; whether an assist is on is never saved");

        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var assistsTab = XDocument.Load(Path.Combine(appDir, "MainWindow.xaml")).Descendants(presentation + "TabItem")
            .Single(tab => (string?)tab.Attribute("Header") == "Gameplay Assists");
        var box = assistsTab.Descendants(presentation + "TextBox").Single();
        require((string?)box.Attribute(xaml + "Name") == "AssistSpeedHotkeyBox" && (string?)box.Attribute("IsReadOnly") == "True" &&
                (string?)box.Attribute("PreviewKeyDown") == "CaptureAssistSpeedHotkey" &&
                (string?)box.Attribute("PreviewMouseDown") == "CaptureAssistSpeedMouseHotkey" &&
                !box.Ancestors(presentation + "StackPanel").Any(panel => (string?)panel.Attribute(xaml + "Name") == "AssistOptionsPanel") &&
                assistsTab.Descendants(presentation + "Slider").Single().Attribute("IsEnabled") is null,
            "the hotkey can be assigned without a connection, and the speed can be chosen while Movement Speed is off");
        var toneBox = XDocument.Load(Path.Combine(appDir, "MainWindow.xaml")).Descendants(presentation + "CheckBox")
            .Single(candidate => (string?)candidate.Attribute(xaml + "Name") == "AssistHotkeySoundBox");
        require((string?)toneBox.Attribute("Click") == "AssistHotkeySoundChanged" &&
                toneBox.Ancestors().Any(element => (string?)element.Attribute(xaml + "Name") == "SettingsPage") &&
                assists.Contains("if (!_settings.AssistHotkeySound || _settings.AssistSpeedHotkey is null) return;", StringComparison.Ordinal),
            "hotkey tones can be turned off in Settings and never play without an assigned hotkey");

        // One Movement Speed limit for the bridge, the capability that announces it, Core and the slider.
        uint max = GameplayAssistStatus.MaxSpeedPercent, legacy = GameplayAssistStatus.LegacyMaxSpeedPercent;
        require(legacy == 200 && max > legacy &&
                GameplayAssistStatus.Parse($"OK ASSISTS 3 42 8 {max}").SpeedPercent == max &&
                Recheck($"OK ASSISTS 3 42 8 {max + 1}") is null &&
                GameplayAssistSelection.Toggle(new GameplayAssistStatus(3, 42, 0, 100), 8, true, max) == new GameplayAssistSelection(8, max),
            "the app accepts Movement Speed up to the shared limit and nothing above it");

        // Not connected, so nothing is sent: a speed either fails the range check before sending or passes it.
        static string SendOutcome(GameBridgeClient client, uint speed)
        {
            try { client.SetGameplayAssistsAsync(1, 8, speed).GetAwaiter().GetResult(); return "sent"; }
            catch (ArgumentOutOfRangeException) { return "refused before sending"; }
            catch (InvalidOperationException) { return "passed the range check"; }
        }
        var handshake = typeof(GameBridgeClient).GetMethod("ParseHandshake",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var bridgeClient = new GameBridgeClient();
        try
        {
            handshake.Invoke(bridgeClient, new object[] { "PONG 38 READY CAPS=GAMEPLAY_ASSISTS" });
            require(bridgeClient.MaxAssistSpeedPercent == legacy && SendOutcome(bridgeClient, legacy) == "passed the range check" &&
                    SendOutcome(bridgeClient, legacy + 5) == "refused before sending" && SendOutcome(bridgeClient, max) == "refused before sending",
                "a bridge without the speed capability is never sent more than 200%");
            handshake.Invoke(bridgeClient, new object[] { "PONG 38 READY CAPS=GAMEPLAY_ASSISTS," + GameplayAssistStatus.ExtendedSpeedCapability });
            require(bridgeClient.MaxAssistSpeedPercent == max && SendOutcome(bridgeClient, max) == "passed the range check" &&
                    SendOutcome(bridgeClient, max + 1) == "refused before sending" && SendOutcome(bridgeClient, 99) == "refused before sending",
                "a bridge that announces the speed capability is sent up to the shared limit and nothing above it");
        }
        finally { bridgeClient.DisposeAsync().AsTask().GetAwaiter().GetResult(); }

        var bridgeDir = Path.Combine(root, "src", "GrimDawnBridge");
        var stateHeader = File.ReadAllText(Path.Combine(bridgeDir, "GameplayAssistState.h"));
        var bridgeSource = File.ReadAllText(Path.Combine(bridgeDir, "Bridge.cpp"));
        var headerMax = Regex.Match(stateHeader, @"constexpr unsigned MaxSpeed = (\d+);");
        require(headerMax.Success && uint.Parse(headerMax.Groups[1].Value) == max &&
                GameplayAssistStatus.ExtendedSpeedCapability == "ASSIST_SPEED_" + max &&
                stateHeader.Contains("speed < 100 || speed > MaxSpeed ||", StringComparison.Ordinal) &&
                bridgeSource.Contains("request->assistSpeed < 100 || request->assistSpeed > GameplayAssists::MaxSpeed)", StringComparison.Ordinal) &&
                bridgeSource.Contains("\",GAMEPLAY_ASSISTS," + GameplayAssistStatus.ExtendedSpeedCapability + "\"", StringComparison.Ordinal) &&
                bridgeSource.Contains("static_assert(GameplayAssists::MaxSpeed == " + max + ",", StringComparison.Ordinal) &&
                !Regex.IsMatch(stateHeader + bridgeSource, @"[sS]peed\s*>\s*200\b"),
            "bridge, capability name and app share one Movement Speed limit, and no 200 bound is left in the bridge");

        var slider = assistsTab.Descendants(presentation + "Slider").Single();
        var limitNote = assistsTab.Descendants(presentation + "TextBlock")
            .Single(text => (string?)text.Attribute(xaml + "Name") == "AssistSpeedLimitNote");
        require((string?)slider.Attribute("Maximum") == max.ToString() && (string?)slider.Attribute("Minimum") == "100" &&
                (string?)limitNote.Attribute("Visibility") == "Collapsed" &&
                ((string?)limitNote.Attribute("Text") ?? "").Contains(legacy + "%", StringComparison.Ordinal) &&
                assists.Contains("AssistSpeedSlider.Maximum = _assistSpeedLimit;", StringComparison.Ordinal) &&
                assists.Contains("Math.Clamp(_settings.AssistSpeedPercent, 100u, _assistSpeedLimit)", StringComparison.Ordinal) &&
                Body(assists, "private void StartGameplayAssistUi()").Contains("_bridge.MaxAssistSpeedPercent", StringComparison.Ordinal) &&
                Body(assists, "private void SuspendGameplayAssistUi()").Contains("_assistSpeedLimit = GameplayAssistStatus.MaxSpeedPercent;", StringComparison.Ordinal),
            "the slider offers the shared limit, but only what the connected bridge accepts");
    }
}
