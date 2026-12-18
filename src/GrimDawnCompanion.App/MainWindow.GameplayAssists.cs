using GrimDawnCompanion.Core;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GrimDawnCompanion.App;

public partial class MainWindow
{
    private DispatcherTimer? _assistTimer, _assistSpeedTimer, _assistSettingsTimer;
    private readonly BookmarkHotkeyEdge _assistSpeedKeyEdge = new();
    private readonly SemaphoreSlim _assistGate = new(1, 1);
    private GameplayAssistStatus? _assistStatus;
    private bool _assistChanging, _assistRendering, _assistSuspended;
    // Suspended because the bridge refused a command: the status is read again until the game confirms all off.
    private bool _assistRecovering;
    private long _assistNextRecheck;
    private string? _assistNotice;
    private int _assistOperation;
    // The highest Movement Speed the connected bridge accepts; the full range while nothing is connected.
    private uint _assistSpeedLimit = GameplayAssistStatus.MaxSpeedPercent;
    // The game reports 100% whenever Movement Speed is off, so the owner's chosen speed is kept in settings.
    // It is never more than the connected bridge accepts; the saved value itself is left alone.
    private uint RememberedAssistSpeed => Math.Clamp(_settings.AssistSpeedPercent, 100u, _assistSpeedLimit);

    private void StartGameplayAssistUi()
    {
        ++_assistOperation;
        _assistSuspended = _assistRecovering = false;
        _assistNotice = null;
        _assistStatus = null;
        // An older bridge that is still loaded in the game keeps its 200% limit until Grim Dawn restarts.
        _assistSpeedLimit = _bridge.SupportsGameplayAssists ? _bridge.MaxAssistSpeedPercent : GameplayAssistStatus.MaxSpeedPercent;
        AssistSpeedLimitNote.Visibility = _assistSpeedLimit < GameplayAssistStatus.MaxSpeedPercent ? Visibility.Visible : Visibility.Collapsed;
        ResetAssistSelection();
        AssistOptionsPanel.IsEnabled = false;
        _assistTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
        _assistTimer.Tick -= PollGameplayAssists;
        _assistTimer.Tick += PollGameplayAssists;
        if (!_bridge.SupportsGameplayAssists)
        {
            AssistStatusText.Text = "Unavailable: reconnect with the new bridge and a supported game build.";
            return;
        }
        _assistTimer.Start();
        PollGameplayAssists(this, EventArgs.Empty);
    }

    private void ResetAssistSelection()
    {
        _assistSpeedTimer?.Stop();
        _assistRendering = true;
        try
        {
            AssistInvincibleBox.IsChecked = AssistEnergyBox.IsChecked = AssistCooldownBox.IsChecked = AssistSpeedBox.IsChecked = false;
            AssistSpeedSlider.Maximum = _assistSpeedLimit;
            AssistSpeedSlider.Value = RememberedAssistSpeed;
        }
        finally { _assistRendering = false; }
        SetAssistIndicator(false);
    }

    private void SetAssistIndicator(bool active, bool stopping = false)
    {
        AssistIndicatorText.Text = stopping ? "Assists Stopping" : active ? "Assists Active" : "Assists Inactive";
        AssistStatusBadge.Background = (Brush)FindResource(active || stopping ? "AccentDark" : "PanelRaised");
        AssistStatusDot.Fill = (Brush)FindResource(active || stopping ? "Accent" : "SecondaryText");
    }

    private void RenderAssistStatus(GameplayAssistStatus state, bool forceSelection = false)
    {
        if (forceSelection || (!_assistChanging && (_assistStatus is null || state.PlayerId != _assistStatus.PlayerId || state.Mask != _assistStatus.Mask || state.SpeedPercent != _assistStatus.SpeedPercent)))
        {
            _assistSpeedTimer?.Stop();
            _assistRendering = true;
            try
            {
                AssistInvincibleBox.IsChecked = (state.Mask & 1) != 0;
                AssistEnergyBox.IsChecked = (state.Mask & 2) != 0;
                AssistCooldownBox.IsChecked = (state.Mask & 4) != 0;
                AssistSpeedBox.IsChecked = (state.Mask & 8) != 0;
                // Adopt a confirmed speed only when it is not simply the saved speed held down by the bridge's limit.
                if ((state.Mask & 8) != 0 && state.SpeedPercent != RememberedAssistSpeed) _settings.AssistSpeedPercent = state.SpeedPercent;
                AssistSpeedSlider.Value = RememberedAssistSpeed;
            }
            finally { _assistRendering = false; }
        }
        _assistStatus = state;
        SetAssistIndicator(state.Active);
        AssistStatusText.Text = state.PlayerId == 0 ? "Load a single-player character to use assists." :
            state.Active ? "Assists active for the current character. Uncheck an assist to turn it off." : _assistNotice ?? "All assists are off.";
        AssistOptionsPanel.IsEnabled = state.PlayerId != 0 && !_assistSuspended && !_assistChanging;
    }

    private void FailGameplayAssistUi(string message, Exception ex)
    {
        // Never retry an enable or renew a stale lease after uncertainty.
        var mayBeActive = _assistStatus?.Active == true || _assistChanging;
        var speedWasOn = _assistStatus is { } last && (last.Mask & 8) != 0;
        _assistStatus = null;
        _assistSuspended = true;
        ResetAssistSelection();
        if (mayBeActive) SetAssistIndicator(false, stopping: true);
        AssistOptionsPanel.IsEnabled = false;
        // Renewal stops either way. After a refusal from the bridge the status is read again; nothing is re-enabled.
        var recheck = GameplayAssistStatus.RecheckDelay(ex);
        _assistRecovering = recheck is not null;
        _assistNextRecheck = Environment.TickCount64 + (long)(recheck ?? TimeSpan.Zero).TotalMilliseconds;
        AssistStatusText.Text = message + (_assistRecovering
            ? " Renewal has stopped; overrides expire within four seconds. Companion is checking again and makes assists available once the game confirms they are off. Nothing is switched back on. "
            : " Connection renewal has stopped; overrides expire within four seconds. Resume the game to finish movement cleanup, then disconnect and reconnect to recheck. ") + ex.Message;
        // Tell the player in the game that Movement Speed was stopped. A failed change reports itself.
        if (speedWasOn && !_assistChanging) PlayAssistCue(AssistCue.Off);
    }

    // After the bridge refused a command: read the status, and make the controls available again only when the
    // game confirms that every assist is off. No heartbeat and no change is sent from here.
    private async void RecheckGameplayAssists()
    {
        if (_shutdownStarted || Environment.TickCount64 < _assistNextRecheck || !_assistGate.Wait(0)) return;
        var operation = _assistOperation;
        try
        {
            var state = await _bridge.GetGameplayAssistsAsync(_lifetime.Token);
            if (operation != _assistOperation || !_assistRecovering) return;
            if (!state.CanResumeAfterRefusal) { _assistNextRecheck = Environment.TickCount64 + 1000; return; }
            _assistRecovering = _assistSuspended = false;
            _assistNotice = "All assists are off: the game stopped them, or a change was refused. Switch them on again when you want them.";
            RenderAssistStatus(state, true);
        }
        catch (Exception ex)
        {
            if (operation != _assistOperation || !_assistRecovering) return;
            if (GameplayAssistStatus.RecheckDelay(ex) is { } delay) _assistNextRecheck = Environment.TickCount64 + (long)delay.TotalMilliseconds;
            else
            {
                _assistRecovering = false;
                AssistStatusText.Text = "Assists are off or stopping, and the connection check was lost. Disconnect and reconnect to recheck. " + ex.Message;
            }
        }
        finally { _assistGate.Release(); }
    }

    private async void PollGameplayAssists(object? sender, EventArgs e)
    {
        if (_assistRecovering) { RecheckGameplayAssists(); return; }
        if (_assistSuspended || _shutdownStarted || !_assistGate.Wait(0)) return;
        var operation = _assistOperation;
        try
        {
            var state = _assistStatus?.Active == true
                ? await _bridge.PulseGameplayAssistsAsync(_assistStatus.Revision, _lifetime.Token)
                : await _bridge.GetGameplayAssistsAsync(_lifetime.Token);
            if (operation == _assistOperation && !_assistSuspended) RenderAssistStatus(state);
        }
        catch (Exception ex)
        {
            if (operation == _assistOperation && !_assistSuspended)
                FailGameplayAssistUi("Assists stopped or connection check lost.", ex);
        }
        finally { _assistGate.Release(); }
    }

    private async void ToggleGameplayAssist(object sender, RoutedEventArgs e)
    {
        // Click is user-only: rendering checked states must never issue commands.
        if (_assistChanging || _assistSuspended || _assistStatus is null || _assistStatus.PlayerId == 0) return;
        var box = (CheckBox)sender;
        uint flag = box == AssistInvincibleBox ? 1u : box == AssistEnergyBox ? 2u : box == AssistCooldownBox ? 4u : 8u;
        var change = GameplayAssistSelection.Toggle(_assistStatus, flag, box.IsChecked == true, (uint)AssistSpeedSlider.Value);
        await ChangeGameplayAssistsAsync(_assistStatus, change);
    }

    private void GameplayAssistSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_assistRendering || _assistChanging || _assistSuspended || _assistStatus is null) return;
        // A slider move by the user is the remembered speed whether or not Movement Speed is on.
        _settings.AssistSpeedPercent = (uint)AssistSpeedSlider.Value;
        QueueAssistSettingsSave();
        if ((_assistStatus.Mask & 8) == 0) return;
        _assistSpeedTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _assistSpeedTimer.Tick -= CommitGameplayAssistSpeed;
        _assistSpeedTimer.Tick += CommitGameplayAssistSpeed;
        _assistSpeedTimer.Stop();
        _assistSpeedTimer.Start();
    }

    private async void CommitGameplayAssistSpeed(object? sender, EventArgs e)
    {
        _assistSpeedTimer?.Stop();
        if (_assistChanging || _assistSuspended || _assistStatus is null || (_assistStatus.Mask & 8) == 0) return;
        await ChangeGameplayAssistsAsync(_assistStatus,
            GameplayAssistSelection.Toggle(_assistStatus, 8, true, (uint)AssistSpeedSlider.Value));
    }

    private async Task ChangeGameplayAssistsAsync(GameplayAssistStatus inspected, GameplayAssistSelection change)
    {
        _assistSpeedTimer?.Stop();
        _assistChanging = true;
        _assistNotice = null;
        AssistOptionsPanel.IsEnabled = false;
        var operation = _assistOperation;
        var gateHeld = false;
        try
        {
            // Queue behind an in-flight status check instead of silently dropping a click.
            await _assistGate.WaitAsync(_lifetime.Token);
            gateHeld = true;
            if (operation != _assistOperation || _assistSuspended || _shutdownStarted || !change.MatchesContext(inspected, _assistStatus)) return;
            if (change.Mask == inspected.Mask && change.SpeedPercent == inspected.SpeedPercent) return;
            AssistStatusText.Text = "Updating gameplay assist…";
            var result = change.Mask == 0
                ? await _bridge.StopGameplayAssistsAsync(_lifetime.Token)
                : await _bridge.SetGameplayAssistsAsync(inspected.Revision, change.Mask, change.SpeedPercent, _lifetime.Token);
            if (operation == _assistOperation && !_assistSuspended) RenderAssistStatus(result, true);
        }
        catch (Exception ex)
        {
            if (operation == _assistOperation && !_assistSuspended)
                FailGameplayAssistUi("The assist change was not confirmed.", ex);
        }
        finally
        {
            if (gateHeld) _assistGate.Release();
            _assistChanging = false;
            // A stale context restores the latest confirmed state.
            if (!_assistSuspended && _assistStatus is not null) RenderAssistStatus(_assistStatus, true);
        }
    }

    private void SuspendGameplayAssistUi()
    {
        var mayBeActive = _assistStatus?.Active == true || _assistChanging;
        ++_assistOperation;
        _assistSuspended = true;
        _assistRecovering = false;
        _assistNotice = null;
        _assistSpeedLimit = GameplayAssistStatus.MaxSpeedPercent;
        AssistSpeedLimitNote.Visibility = Visibility.Collapsed;
        _assistTimer?.Stop();
        _assistStatus = null;
        ResetAssistSelection();
        if (mayBeActive) SetAssistIndicator(false, stopping: true);
        AssistOptionsPanel.IsEnabled = false;
        AssistStatusText.Text = "Gameplay assists are off or stopping. Reconnect to check availability.";
    }

    // Runs after settings load. Only the hotkey and the chosen speed are kept; the assist itself always starts off.
    private void ApplyAssistSettings()
    {
        try { _settings.AssistSpeedHotkey?.Validate(); }
        catch (InvalidDataException) { _settings.AssistSpeedHotkey = null; }
        _settings.AssistSpeedPercent = RememberedAssistSpeed;
        AssistHotkeySoundBox.IsChecked = _settings.AssistHotkeySound;
        ShowAssistSpeedHotkey();
        if (_assistStatus is not null && (_assistStatus.Mask & 8) != 0) return;
        _assistRendering = true;
        try { AssistSpeedSlider.Value = RememberedAssistSpeed; }
        finally { _assistRendering = false; }
    }

    private void QueueAssistSettingsSave()
    {
        if (_assistSettingsTimer is null)
        {
            _assistSettingsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _assistSettingsTimer.Tick += SaveAssistSettings;
        }
        _assistSettingsTimer.Stop();
        _assistSettingsTimer.Start();
    }

    private async void SaveAssistSettings(object? sender, EventArgs e)
    {
        _assistSettingsTimer?.Stop();
        // Never start a write the closing process could cut short.
        if (!_settingsLoaded || _shutdownStarted) return;
        try { await _settings.SaveAsync(); }
        catch (Exception ex) { AssistSpeedHotkeyNote.Text = "The chosen speed could not be saved: " + ex.Message; }
    }

    private void ShowAssistSpeedHotkey() =>
        AssistSpeedHotkeyBox.Text = _settings.AssistSpeedHotkey?.ToString() ?? "No hotkey assigned";

    private void CaptureAssistSpeedHotkey(object sender, KeyEventArgs e)
    {
        // Preserve normal keyboard navigation out of the capture control.
        if (e.Key == Key.Tab) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (e.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var remove = key is Key.Delete or Key.Back;
        _ = SetAssistSpeedHotkeyAsync(remove ? null : new AssistHotkey(KeyInterop.VirtualKeyFromKey(key), (int)Keyboard.Modifiers));
    }

    private void CaptureAssistSpeedMouseHotkey(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton is not (MouseButton.XButton1 or MouseButton.XButton2)) return;
        e.Handled = true;
        _ = SetAssistSpeedHotkeyAsync(new AssistHotkey(
            e.ChangedButton == MouseButton.XButton1 ? AssistHotkey.MouseSide1 : AssistHotkey.MouseSide2, (int)Keyboard.Modifiers));
    }

    private async Task SetAssistSpeedHotkeyAsync(AssistHotkey? hotkey)
    {
        if (!_settingsLoaded || _shutdownStarted || hotkey == _settings.AssistSpeedHotkey) return;
        if (hotkey is not null)
        {
            try { hotkey.Validate(); }
            catch (InvalidDataException ex) { AssistSpeedHotkeyNote.Text = ex.Message; return; }
            // The toggle ignores extra modifiers, so sharing a key would travel and toggle on one press.
            var key = hotkey.Key;
            if (_viewModel.PositionBookmarks.FirstOrDefault(bookmark => bookmark.Hotkey?.Key == key) is { } taken)
            {
                AssistSpeedHotkeyNote.Text = $"That key is already used by the bookmark “{taken.Name}”. Choose a different one.";
                return;
            }
            if (_settings.OverlayHotkey?.Key == key)
            {
                AssistSpeedHotkeyNote.Text = "That key already shows and hides the in-game panel. Choose a different one.";
                return;
            }
        }
        _settings.AssistSpeedHotkey = hotkey;
        // A new hotkey never fires from the press that assigned it.
        if (hotkey is not null) _assistSpeedKeyEdge.Update(AssistKeyPressed(hotkey.Key), false);
        ShowAssistSpeedHotkey();
        try
        {
            await _settings.SaveAsync();
            AssistSpeedHotkeyNote.Text = hotkey is null ? "Hotkey removed."
                : $"Saved. {hotkey} switches Movement Speed on and off while Grim Dawn has focus.";
        }
        catch (Exception ex) { AssistSpeedHotkeyNote.Text = "In use until Companion closes, but it could not be saved: " + ex.Message; }
    }

    // Down now, or pressed since the previous poll: a quick tap can begin and end between two polls.
    // Windows may hand that second bit to another program instead, which only means the tap is missed.
    private static bool AssistKeyPressed(int key) => (BookmarkGetAsyncKeyState(key) & 0x8001) != 0;

    // Called from the shared hotkey poll. hotkeysLive is true only while Grim Dawn is the foreground
    // window and this Companion instance owns hotkeys.
    private void PollAssistSpeedHotkey(bool hotkeysLive, int heldModifiers)
    {
        if (_settings.AssistSpeedHotkey is not { } hotkey) return;
        // Presses outside the game are consumed too, so a held key cannot toggle when focus returns.
        if (!_assistSpeedKeyEdge.Update(AssistKeyPressed(hotkey.Key), hotkeysLive && hotkey.Matches(heldModifiers))) return;
        // A change is already on its way, or Companion is closing.
        if (_assistChanging || _shutdownStarted) return;
        // Suspended, still being rechecked, or not supported for this game build: say so instead of staying silent.
        if (_assistSuspended || _assistStatus is not { } status) { PlayAssistCue(AssistCue.Unavailable); return; }
        // Main menu or loading: there is no character to act on.
        if (status.PlayerId == 0) return;
        _ = ToggleAssistSpeedFromHotkeyAsync(status);
    }

    private async Task ToggleAssistSpeedFromHotkeyAsync(GameplayAssistStatus status)
    {
        // The same confirmed-state path as the checkbox: one attempt, never a retry.
        await ChangeGameplayAssistsAsync(status,
            GameplayAssistSelection.Toggle(status, 8, (status.Mask & 8) == 0, RememberedAssistSpeed));
        // Report what the game confirmed, not what was asked for.
        var confirmed = _assistSuspended ? null : _assistStatus;
        PlayAssistCue(confirmed is null ? AssistCue.Unavailable : (confirmed.Mask & 8) != 0 ? AssistCue.On : AssistCue.Off);
    }

    private enum AssistCue { On, Off, Unavailable }
    private static readonly object AssistCueLock = new();

    // Tones for the Movement Speed hotkey, because nothing in the game shows its state: rising when speed is
    // on, falling when it is off or the game stopped it, low when the key cannot act right now.
    private void PlayAssistCue(AssistCue cue)
    {
        if (!_settings.AssistHotkeySound || _settings.AssistSpeedHotkey is null) return;
        _ = Task.Run(() =>
        {
            try
            {
                // Console.Beep blocks for the length of the tone, so it stays off the UI thread.
                lock (AssistCueLock)
                {
                    if (cue == AssistCue.Unavailable) { Console.Beep(220, 160); return; }
                    Console.Beep(660, 45);
                    Console.Beep(cue == AssistCue.On ? 990 : 440, 70);
                }
            }
            catch { /* No sound device or no beep service: the tone is optional. */ }
        });
    }
}
