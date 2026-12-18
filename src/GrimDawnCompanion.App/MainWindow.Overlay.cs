using GrimDawnCompanion.Core;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GrimDawnCompanion.App;

// The in-game panel: this window, shown inside Grim Dawn. While the panel is open this file writes down
// what the current page shows (OverlayMirror), sends it to the bridge, and applies what the player did in
// the panel to the real controls. The window's own code does everything else, as if the player had used
// the window: the panel adds no feature and takes no decision.
public partial class MainWindow
{
    private const int OverlayPollMilliseconds = 100;
    private const int OverlayFailuresBeforeStopping = 30;
    private const string OverlayWaitingText = "Starts when you connect to the game.";
    private const string OverlayOffText = "Off. Tick the box to use Companion inside the game.";
    private const string OverlayUnavailableText =
        "Not available with this game or bridge. It needs Grim Dawn 1.3.1.2 running with DirectX 11; restart the game if an older bridge is still loaded.";

    private readonly OverlayMirror _overlayMirror = new();
    private readonly List<OverlayQuestion> _overlayQuestions = [];
    // Question ids must differ between runs: the panel remembers the one it answered last.
    private readonly string _overlayRun = Guid.NewGuid().ToString("N")[..8];
    private DispatcherTimer? _overlayTimer, _overlaySettingsTimer;
    // Whether the bridge was told the key and this window is answering the panel.
    private bool _overlayRunning;
    private bool _overlayBusy, _overlayOpen, _overlaySyncBusy, _overlaySyncAgain;
    // Whether the description the bridge has now contains a question.
    private bool _overlaySentQuestion;
    // Whether the panel has the keyboard: the player types in one of its boxes, or a question is open.
    // The companion's own hotkeys rest meanwhile, so that a typed letter is not also a hotkey.
    private bool _overlayTyping;
    // Counts starts and stops, so that a late answer never touches a newer state.
    private int _overlaySession;
    private int _overlayTicks, _overlayFailures, _overlayQuestionCount, _overlayQuestionUnseen;
    private long _overlayTurnStarted;
    private ulong _overlayQuestionFrames;
    private ulong _overlayCursor, _overlayHandled, _overlaySentHandled, _overlaySentOpening;
    private string? _overlaySent, _overlayProblem;
    private OverlayStatus? _overlayStatus;
    // What the MCP server reads to keep its clicks off the panel: see OverlayGate.
    private OverlayGate? _overlayGate;

    private (Button Nav, FrameworkElement Page)[] OverlayPages() =>
    [
        (CatalogNav, CatalogPage), (NavigationNav, NavigationPage), (LootAlarmNav, LootAlarmPage),
        (UtilitiesNav, UtilitiesPage), (CompatibilityNav, CompatibilityPage), (SettingsNav, SettingsPage)
    ];

    // Runs after settings load.
    private void ApplyOverlaySettings()
    {
        OverlayBox.IsChecked = _settings.Overlay;
        OverlayScaleSlider.Value = Math.Clamp(_settings.OverlayScale, 75, 200);
        // Settings written before the panel existed have no key for it and are given F9. Where that key
        // already does something else, the older use stays as it is, and the panel has no key until the
        // player chooses one: one press must never do two things.
        if (OverlayKeys.TakenBy(_settings.OverlayHotkey, _settings.AssistSpeedHotkey, _viewModel.PositionBookmarks.Select(bookmark => (bookmark.Name, bookmark.Hotkey?.Key))) is { } taken)
        {
            OverlayHotkeyNote.Text = $"{_settings.OverlayHotkey} is already used by {taken}, so the panel has no key. Choose another one here, or use Show the Panel Now.";
            _settings.OverlayHotkey = null;
        }
        OverlayHotkeyBox.Text = _settings.OverlayHotkey?.ToString() ?? "No key assigned";
        _overlayMirror.CardStyle = TryFindResource("Card") as Style;
        _overlayMirror.MainButtonStyle = TryFindResource("PrimaryButton") as Style;
        _overlayMirror.FaintColor = (TryFindResource("SecondaryText") as SolidColorBrush)?.Color;
        _overlayMirror.AccentColor = (TryFindResource("Accent") as SolidColorBrush)?.Color;
        // These open a window on the desktop, which nobody inside the game would see. The MCP card is
        // for the desktop as well: see InMcpCard.
        _overlayMirror.DesktopOnly = element => ReferenceEquals(element, LiveNearbyTab) ||
            ReferenceEquals(element, ChooseFolderButton) || ReferenceEquals(element, ViewLicenseButton) ||
            ReferenceEquals(element, ThirdPartyNoticesButton) || InMcpCard(element);
        MessageBox.InGame = AskInGame;
        UpdateOverlayText();
    }

    // The MCP card on the Settings page decides what an AI client may read and do, and its own code saves
    // and copies only while this window is in front. So the panel shows the card and lets nothing on it
    // be used: a button that silently did nothing would mislead, and a tick made in the game would stay
    // behind as an unsaved change for the next visit to the window.
    private static bool InMcpCard(FrameworkElement element)
    {
        for (DependencyObject? node = element; node is not null; node = LogicalTreeHelper.GetParent(node))
            if (node is McpSettings) return true;
        return false;
    }

    private void UpdateOverlayText()
    {
        var key = _settings.OverlayHotkey;
        OverlayShowButton.IsEnabled = _overlayRunning;
        OverlayStatusText.Text =
            _overlayProblem is not null ? _overlayProblem :
            _viewModel.IsConnected && !_bridge.SupportsOverlay ? OverlayUnavailableText :
            !_settings.Overlay ? OverlayOffText :
            !_viewModel.IsConnected || !_overlayRunning ? OverlayWaitingText :
            _overlayStatus is { State: 0 } ? "On, but the game has not shown a picture through DirectX 11 yet. If it stays like this, the game is running with DirectX 9." :
            _overlayStatus is { State: 3 } ? "On, but the panel could not be drawn on the game's picture." :
            _overlayStatus is { State: 1, Listening: false } && key is not null ? "On, but the game's window cannot be heard, so the key does nothing yet. Use Show the Panel Now." :
            (key is null ? "On. No key is set: use Show the Panel Now, or set a key." : $"On. Press {key} in the game to show or hide the panel.") +
                (_overlayStatus is { Open: true, Width: > 0 } shown ? $" Showing now, on a picture of {shown.Width} by {shown.Height}." : "");
    }

    // After connecting. A bridge always starts with the panel hidden and without a key.
    private void StartOverlayUi()
    {
        ++_overlaySession;
        _overlayRunning = false;
        _overlayOpen = _overlayTyping = false;
        _overlayProblem = null;
        _overlayStatus = null;
        _overlayCursor = _overlayHandled = _overlaySentHandled = _overlaySentOpening = 0;
        _overlaySent = null;
        _overlaySentQuestion = false;
        _ = SyncOverlayAsync();
    }

    // Disconnecting or closing. The bridge hides the panel itself when the companion goes away.
    private void SuspendOverlayUi()
    {
        ++_overlaySession;
        _overlayRunning = false;
        _overlayOpen = _overlayTyping = false;
        _overlayProblem = null;
        _overlayStatus = null;
        _overlayTimer?.Stop();
        CancelOverlayQuestions();
        ReleaseOverlayGate();
        UpdateOverlayText();
    }

    // The bridge clears the panel when the connection ends or the panel is switched off, a moment after
    // this window has decided so. Until then the MCP server reads "can be pressed", and only then nothing.
    private void ReleaseOverlayGate()
    {
        if (_overlayGate is not { } gate) return;
        _overlayGate = null;
        gate.Set(true);
        _ = Task.Delay(1500).ContinueWith(_ => gate.Dispose(), TaskScheduler.Default);
    }

    // The panel is offered while the companion is connected and the box is ticked.
    // One change at a time; a request made meanwhile is applied afterwards.
    private async Task SyncOverlayAsync()
    {
        if (_overlaySyncBusy) { _overlaySyncAgain = true; return; }
        _overlaySyncBusy = true;
        try
        {
            do
            {
                _overlaySyncAgain = false;
                if (!_viewModel.IsConnected || !_bridge.SupportsOverlay || _shutdownStarted) break;
                var wanted = _settings.Overlay;
                var session = ++_overlaySession;
                if (wanted && _overlayGate is null)
                {
                    // The MCP server must be able to see when something of the panel can be pressed. Where
                    // that cannot be published, the panel is not offered: the bridge gets no key and no page.
                    try { _overlayGate = OverlayGate.Publish(_bridge.ProcessId ?? throw new InvalidOperationException("The game's process is not known.")); }
                    catch (Exception ex)
                    {
                        _overlayRunning = false;
                        _overlayProblem = "Off: Companion could not publish when the panel is shown, which keeps the clicks of an AI client off it. " + ex.Message;
                        break;
                    }
                }
                try
                {
                    // Without a key, and hidden, the bridge draws nothing and holds no input back.
                    await _bridge.SetOverlayKeyAsync(wanted ? _settings.OverlayHotkey : null, _lifetime.Token);
                    await _bridge.SetOverlayScaleAsync(Math.Clamp(_settings.OverlayScale, 75, 200), _lifetime.Token);
                    if (!wanted)
                    {
                        // Hidden, and without a page: a question that was still showing goes with it.
                        await _bridge.ShowOverlayAsync(false, _lifetime.Token);
                        await _bridge.SetOverlayAsync("", 0, 0, _lifetime.Token);
                    }
                    if (session != _overlaySession) continue;
                    _overlayProblem = null;
                    _overlayRunning = wanted;
                    if (!wanted) { _overlayOpen = _overlayTyping = _overlaySentQuestion = false; _overlaySent = null; _overlayTimer?.Stop(); CancelOverlayQuestions(); ReleaseOverlayGate(); continue; }
                    _overlayFailures = 0;
                    _overlayTimer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(OverlayPollMilliseconds) };
                    _overlayTimer.Tick -= PollOverlay;
                    _overlayTimer.Tick += PollOverlay;
                    _overlayTimer.Start();
                }
                catch (Exception ex)
                {
                    if (session != _overlaySession) continue;
                    _overlayRunning = false;
                    _overlayProblem = "The game did not confirm the change. Untick and tick the box to try again. " + ex.Message;
                    break;
                }
            } while (_overlaySyncAgain);
        }
        finally
        {
            _overlaySyncBusy = false;
            UpdateOverlayText();
        }
    }

    private async void PollOverlay(object? sender, EventArgs e)
    {
        if (!_overlayRunning || _shutdownStarted) return;
        if (_overlayBusy)
        {
            // A turn waits up to ten seconds for an answer of the game. A question does not wait that long
            // behind a game that has stopped answering.
            if (_overlayQuestions.Count > 0 && OverlayTurns.GiveUpQuestion(true, Environment.TickCount64 - _overlayTurnStarted)) DropOverlayQuestions();
            return;
        }
        // A hidden panel is asked three times a second, an open one ten times.
        if (++_overlayTicks % 3 != 0 && !_overlayOpen && _overlayQuestions.Count == 0 && !_overlaySentQuestion) return;
        _overlayBusy = true;
        _overlayTurnStarted = Environment.TickCount64;
        var session = _overlaySession;
        try
        {
            var poll = await _bridge.PollOverlayAsync(_overlayCursor, _lifetime.Token);
            if (session != _overlaySession) return;
            _overlayCursor = poll.Last;
            var changed = poll.Open != _overlayOpen;
            _overlayOpen = poll.Open;
            _overlayTyping = poll.Typing;
            // Before the bridge gets a page that can be pressed, the MCP server must be able to see that.
            if (poll.Open || _overlayQuestions.Count > 0 || _overlaySentQuestion) _overlayGate?.Set(true);
            if (poll.Lost > 0)
            {
                // The bridge keeps the last 256 things the player did. Some were gone before this poll read
                // them, so what is left may have been done on a page that looked different by then: none
                // of it is applied, and the panel gets the page as it really is.
                _overlayHandled = Math.Max(_overlayHandled, poll.Last);
                _overlaySent = null;
                SetStatus("In-game panel", "Some of what you did in the panel was lost before Companion read it, so none of it was done. Look at the page and do it again.", 0);
            }
            // Each action runs by itself, after this poll: one of them may ask a question and wait for
            // its answer, and the answer arrives through a later poll.
            else foreach (var action in poll.Events)
                _ = Dispatcher.InvokeAsync(() => ApplyOverlayAction(action, session), DispatcherPriority.Normal);
            // A question is drawn whether the panel is open or not. So when one has gone (answered, or
            // given up), the bridge is told so also while the panel is closed: otherwise it would draw
            // the old question again the next time the game shows a picture.
            if (poll.Open || _overlayQuestions.Count > 0 || _overlaySentQuestion)
            {
                var description = DescribeOverlay();
                var asks = _overlayQuestions.Count > 0;
                var handled = _overlayHandled;
                // A panel that was opened shows what was written before and lets nothing be pressed until it
                // gets a description written for that opening: send one even if nothing changed. The opening
                // has a number, so that hiding and showing the panel between two polls is not missed.
                if (description != _overlaySent || handled != _overlaySentHandled || (poll.Open && poll.Opening != _overlaySentOpening))
                {
                    await _bridge.SetOverlayAsync(description, handled, poll.Opening, _lifetime.Token);
                    if (session != _overlaySession) return;
                    _overlaySent = description;
                    _overlaySentHandled = handled;
                    _overlaySentOpening = poll.Opening;
                    _overlaySentQuestion = asks;
                }
            }
            // The bridge has confirmed that the panel is closed, and it holds no question of this window.
            // Nothing of the panel can be pressed now, nor before this window has written a page for a new
            // opening, which it does only after saying so above.
            if (!poll.Open && _overlayQuestions.Count == 0 && !_overlaySentQuestion) _overlayGate?.Set(false);
            if (changed || _overlayTicks % 20 == 0 || (_overlayQuestions.Count > 0 && _overlayTicks % 10 == 0))
            {
                _overlayStatus = await _bridge.GetOverlayStatusAsync(_lifetime.Token);
                if (session != _overlaySession) return;
                UpdateOverlayText();
                WatchOverlayQuestion(_overlayStatus);
            }
            // Only a whole turn that worked clears the count: a bridge that answers but refuses every
            // description must stop the panel too, or a question would wait for ever behind it.
            _overlayFailures = 0;
        }
        catch (Exception ex)
        {
            // Closing the companion or ending this connection cuts a turn off, and that is no failure. A
            // command the game did not answer within its ten seconds is cut off too, and that one is.
            if (!OverlayTurns.Failed(_shutdownStarted || _lifetime.IsCancellationRequested, session != _overlaySession)) return;
            // The first turn that fails answers a waiting question with No or Cancel: the game may not
            // be showing it any more, and the window must not stay disabled behind it.
            if (_overlayQuestions.Count > 0) DropOverlayQuestions();
            // One failed answer is not the end: the next poll asks after the same number again.
            if (++_overlayFailures < OverlayFailuresBeforeStopping) return;
            ++_overlaySession;
            _overlayRunning = false;
            _overlayOpen = _overlayTyping = false;
            _overlayTimer?.Stop();
            CancelOverlayQuestions();
            _overlayProblem = "Stopped: the game no longer answers. Untick and tick the box to try again. " + ex.Message;
            UpdateOverlayText();
        }
        finally { _overlayBusy = false; }
    }

    // A question nobody can see must not keep the window waiting. It is answered with No or Cancel when
    // the player has come to this window instead, and when the game has not drawn the panel for about
    // three seconds (the game is minimised, or drawing failed).
    private void WatchOverlayQuestion(OverlayStatus status)
    {
        if (_overlayQuestions.Count == 0) { _overlayQuestionUnseen = 0; _overlayQuestionFrames = status.Frames; return; }
        var seen = status.State == 2 && status.Frames != _overlayQuestionFrames;
        _overlayQuestionFrames = status.Frames;
        _overlayQuestionUnseen = seen ? 0 : _overlayQuestionUnseen + 1;
        if (!IsActive && _overlayQuestionUnseen < 3) return;
        _overlayQuestionUnseen = 0;
        DropOverlayQuestions();
    }

    // A question nobody will answer in the game gets the answer that changes nothing, and the window says so.
    private void DropOverlayQuestions()
    {
        CancelOverlayQuestions();
        SetStatus("In-game panel", "A question in the game's panel was not answered there. Nothing was changed.", 0);
    }

    // What the panel shows: the pages as tabs, the current page, the status line, and a waiting question.
    private string DescribeOverlay()
    {
        var pages = OverlayPages();
        var selected = Math.Max(0, Array.FindIndex(pages, page => page.Page.Visibility == Visibility.Visible));
        _overlayMirror.Begin();
        var writer = _overlayMirror.Writer;
        var tabs = new List<string> { "nav", OverlayWriter.Number(selected) };
        tabs.AddRange(pages.Select(page => OverlayText.Label(page.Nav.Content as string) is { Length: > 0 } label ? label : "Page"));
        writer.Add('A', tabs.ToArray());
        writer.Add('W', OverlayText.Label(PageTitle.Text), OverlayText.Label(PageSubtitle.Text));
        _overlayMirror.Walk(pages[selected].Page, "p" + OverlayWriter.Number(selected));
        writer.Add('a');
        writer.Add('-');
        writer.Add('[');
        writer.Add('T', "2", OverlayText.Label(_viewModel.StatusTitle));
        writer.Add('T', "3", OverlayText.Label(_viewModel.StatusDetail));
        writer.Add(']');
        writer.Add('P', OverlayWriter.Number((long)Math.Clamp(_viewModel.Progress, 0, 100)));
        if (_overlayQuestions.Count > 0)
        {
            var question = _overlayQuestions[^1];
            var fields = new List<string>
            {
                question.Id, OverlayText.Label(question.Caption.Length > 0 ? question.Caption : "MyGDAssistant"), OverlayText.Clean(question.Text),
                OverlayWriter.Number(question.Usual), OverlayWriter.Number(question.Cautious)
            };
            foreach (var button in question.Buttons) { fields.Add(OverlayQuestion.Label(button)); fields.Add(OverlayQuestion.Label(button)); }
            writer.Add('D', fields.ToArray());
        }
        return _overlayMirror.End();
    }

    private void ApplyOverlayAction(OverlayEvent action, int session)
    {
        if (session != _overlaySession || _shutdownStarted) return;
        try
        {
            if (action.Action == 'd') AnswerOverlayQuestion(action.Id, action.Value);
            // While a question waits, nothing else the player did counts: the panel lets nothing through
            // either, so such an action was made before the question appeared.
            else if (_overlayQuestions.Count > 0) { }
            else if (action.Id == "nav")
            {
                var pages = OverlayPages();
                if (action.Action == 'a' && int.TryParse(action.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page >= 0 && page < pages.Length)
                    pages[page].Nav.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pages[page].Nav));
            }
            else if (action.Action == 'c')
            {
                // A press counts only if what is selected on the page now is what was selected on the
                // picture the player pressed on. Writing the page down again also makes sure the press
                // goes to a control of the page as it is now.
                DescribeOverlay();
                if (action.Value == OverlayWriter.Number(_overlayMirror.Writer.Selections())) _overlayMirror.Apply(action);
                else SetStatus("In-game panel", "The page changed before that press arrived, so nothing was done. Press again.", 0);
            }
            else _overlayMirror.Apply(action);
        }
        catch (Exception ex) { SetStatus("In-game panel", ex.Message, 0); }
        finally { if (action.Number > _overlayHandled) _overlayHandled = action.Number; }
    }

    // A message box of this window, asked inside the game instead. Returns nothing when it belongs on the
    // desktop: the player is looking at this window, or the panel is not open.
    private MessageBoxResult? AskInGame(string text, string caption, MessageBoxButton buttons, MessageBoxResult usual)
    {
        if (!_overlayRunning || !_overlayOpen || IsActive || _shutdownStarted || !Dispatcher.CheckAccess()) return null;
        var question = new OverlayQuestion($"q{_overlayRun}-{++_overlayQuestionCount}", caption, text, buttons, usual);
        _overlayGate?.Set(true);
        _overlayQuestions.Add(question);
        // Like a message box, the question keeps the rest of the window from being used until it is answered.
        var enabled = IsEnabled;
        IsEnabled = false;
        try { Dispatcher.PushFrame(question.Frame); }
        finally
        {
            IsEnabled = enabled;
            _overlayQuestions.Remove(question);
        }
        return question.Answer ?? question.Buttons[question.Cautious];
    }

    private void AnswerOverlayQuestion(string id, string answer)
    {
        if (_overlayQuestions.FirstOrDefault(question => question.Id == id) is not { } asked) return;
        // An answer the question did not offer is the cautious one.
        asked.Answer = asked.Buttons.Where(button => OverlayQuestion.Label(button) == answer).Cast<MessageBoxResult?>().FirstOrDefault() ?? asked.Buttons[asked.Cautious];
        asked.Frame.Continue = false;
    }

    // The panel is going away: every waiting question gets the answer that changes nothing.
    private void CancelOverlayQuestions()
    {
        foreach (var question in _overlayQuestions.ToArray()) question.Frame.Continue = false;
    }

    private async void OverlayChanged(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded || _shutdownStarted) return;
        _settings.Overlay = OverlayBox.IsChecked == true;
        await SaveOverlaySettingsAsync();
    }

    private void OverlayScaleChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_settingsLoaded || _shutdownStarted) return;
        _settings.OverlayScale = (int)Math.Clamp(Math.Round(e.NewValue), 75, 200);
        // Dragging gives many values: the last one is saved and sent once the slider rests.
        _overlaySettingsTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _overlaySettingsTimer.Tick -= CommitOverlayScale;
        _overlaySettingsTimer.Tick += CommitOverlayScale;
        _overlaySettingsTimer.Stop();
        _overlaySettingsTimer.Start();
    }

    private async void CommitOverlayScale(object? sender, EventArgs e)
    {
        _overlaySettingsTimer?.Stop();
        if (_shutdownStarted) return;
        await SaveOverlaySettingsAsync();
    }

    private void CaptureOverlayHotkey(object sender, KeyEventArgs e)
    {
        // Preserve normal keyboard navigation out of the capture control.
        if (e.Key == Key.Tab) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (e.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        _ = SetOverlayHotkeyAsync(key is Key.Delete or Key.Back ? null : new AssistHotkey(KeyInterop.VirtualKeyFromKey(key), (int)Keyboard.Modifiers));
    }

    private async Task SetOverlayHotkeyAsync(AssistHotkey? hotkey)
    {
        if (!_settingsLoaded || _shutdownStarted || hotkey == _settings.OverlayHotkey) return;
        if (hotkey is not null)
        {
            try { hotkey.Validate(); }
            catch (InvalidDataException ex) { OverlayHotkeyNote.Text = ex.Message; return; }
            var key = hotkey.Key;
            if (_settings.AssistSpeedHotkey?.Key == key)
            { OverlayHotkeyNote.Text = "That key is already used by the Movement Speed hotkey. Choose a different one."; return; }
            if (_viewModel.PositionBookmarks.FirstOrDefault(bookmark => bookmark.Hotkey?.Key == key) is { } taken)
            { OverlayHotkeyNote.Text = $"That key is already used by the bookmark “{taken.Name}”. Choose a different one."; return; }
        }
        _settings.OverlayHotkey = hotkey;
        OverlayHotkeyBox.Text = hotkey?.ToString() ?? "No key assigned";
        OverlayHotkeyNote.Text = hotkey is null ? "Key removed." : $"Saved. {hotkey} shows and hides the panel while Grim Dawn has focus.";
        await SaveOverlaySettingsAsync();
    }

    private async Task SaveOverlaySettingsAsync()
    {
        _overlayProblem = null;
        try { await _settings.SaveAsync(); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Could not save setting", MessageBoxButton.OK, MessageBoxImage.Warning); }
        await SyncOverlayAsync();
    }

    // For a first look, or when no key is set: the panel is there the next time the game has focus.
    private async void ShowOverlayNow(object sender, RoutedEventArgs e)
    {
        if (!_overlayRunning || _shutdownStarted) return;
        try
        {
            await _bridge.ShowOverlayAsync(true, _lifetime.Token);
            SetStatus("In-game panel", "The panel is open. Switch to Grim Dawn to see it.", 100);
        }
        catch (Exception ex) { SetStatus("In-game panel", ex.Message, 0); }
    }
}
