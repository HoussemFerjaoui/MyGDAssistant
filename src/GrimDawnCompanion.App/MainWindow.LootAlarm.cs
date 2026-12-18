using GrimDawnCompanion.Core;
using System.ComponentModel;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Threading;

namespace GrimDawnCompanion.App;

// The loot alarm: a sound when the game drops an item from the owner's list. The bridge only reports which
// items the game put into the world; matching them against the list, the sound and the list are all here.
public partial class MainWindow
{
    private const int LootPollMilliseconds = 250;
    private const int LootStatusEveryPolls = 40;
    private const int LootFailuresBeforeStopping = 12;
    private const int LootDropRowLimit = 200;
    private const int LootAlarmLineLimit = 8;
    private const string LootAlarmOffText = "Off. Tick the box to hear watched items drop.";
    private const string LootAlarmEmptyText = "The list is empty. Pick an item in the Item Catalog and choose Watch For This Drop.";
    private const string LootAnyAffixText = "Any";
    private const string LootAlarmWaitingText = "Starts when you connect to the game.";
    private const string LootAlarmUnavailableText =
        "Not available with this game version or bridge. It needs Grim Dawn 1.3.1.2; restart the game if an older bridge is still loaded.";

    private static readonly byte[] LootAlarmWave = LootAlarmSound.CreateWave();
    private static readonly object LootAlarmSoundLock = new();

    private LootWatchIndex _lootIndex = new([], []);
    private DispatcherTimer? _lootTimer;
    // Whether the bridge confirmed that it is noting drops for this connection.
    private bool _lootWatching;
    private bool _lootSyncBusy, _lootSyncAgain, _lootPollBusy;
    // Counts starts and stops, so that a late answer never touches a newer state.
    private int _lootSession;
    private int _lootPolls, _lootFailures;
    private ulong _lootCursor, _lootSeen, _lootLost, _lootUnread, _lootUnreadAtStart;
    private string? _lootLastName, _lootProblem;
    // The latest watched drops, newest first, one line each. One sound can cover several of them.
    private readonly List<string> _lootAlarmLines = [];

    // Runs after settings load. The list and the box are the saved choice and can be changed without a connection.
    private void ApplyLootAlarmSettings()
    {
        LootAlarmBox.IsChecked = _settings.LootAlarm;
        _viewModel.PropertyChanged -= LootAlarmViewChanged;
        _viewModel.PropertyChanged += LootAlarmViewChanged;
        RefreshLootWatchList();
    }

    private void LootAlarmViewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.SelectedItem) or nameof(MainViewModel.SelectedPrefix) or nameof(MainViewModel.SelectedSuffix))
            UpdateLootWatchButton();
        else if (e.PropertyName is nameof(MainViewModel.IsConnected) or nameof(MainViewModel.SelectedLootWatch)) UpdateLootAlarmText();
    }

    // Rebuilds the list against the catalogue. Runs whenever the list or the catalogue changes.
    private void RefreshLootWatchList()
    {
        _lootIndex = new LootWatchIndex(_settings.LootWatchItems, _document?.Items ?? [], _document?.AffixRecords);
        var selected = _viewModel.SelectedLootWatch?.Entry;
        _viewModel.LootWatchItems.Clear();
        foreach (var entry in _settings.LootWatchItems)
            _viewModel.LootWatchItems.Add(new LootWatchRow(entry, _lootIndex.ItemName(entry),
                entry.Prefix is null ? LootAnyAffixText : _lootIndex.AffixName(entry.Prefix),
                entry.Suffix is null ? LootAnyAffixText : _lootIndex.AffixName(entry.Suffix),
                _lootIndex.Item(entry.RecordPath)?.Classification ?? "", _lootIndex.Versions(entry).ToString()));
        _viewModel.SelectedLootWatch = _viewModel.LootWatchItems.FirstOrDefault(row => row.Entry == selected);
        UpdateLootWatchButton();
        UpdateLootAlarmText();
    }

    private void UpdateLootWatchButton()
    {
        var item = _viewModel.SelectedItem;
        LootWatchButton.IsEnabled = item is not null;
        LootWatchButton.Content = item is not null &&
            _lootIndex.Find(item.RecordPath, _viewModel.SelectedPrefix.RecordPath, _viewModel.SelectedSuffix.RecordPath) is not null
            ? "Stop Watching This Drop" : "Watch For This Drop";
    }

    private void UpdateLootAlarmText()
    {
        var entries = _settings.LootWatchItems.Count;
        LootAlarmStatusText.Text =
            _lootProblem is not null ? _lootProblem :
            _viewModel.IsConnected && !_bridge.SupportsLootWatch ? LootAlarmUnavailableText :
            !_settings.LootAlarm ? LootAlarmOffText :
            entries == 0 ? LootAlarmEmptyText :
            !_viewModel.IsConnected || !_lootWatching ? LootAlarmWaitingText :
            $"On. Listening for {entries:N0} {(entries == 1 ? "item" : "items")} ({_lootIndex.RecordCount:N0} game records).";
        var drops = _lootSeen == 0
            ? _lootWatching ? "Nothing has dropped since the alarm started. Every drop is listed here, watched or not."
                : "Drops are listed here while the alarm is on."
            : $"{_lootSeen:N0} {(_lootSeen == 1 ? "drop" : "drops")} seen since the alarm started. Last: {_lootLastName}.";
        if (_lootLost > 0) drops += $" {_lootLost:N0} more were not listed because the companion was busy.";
        if (_lootUnread > 0) drops += $" {_lootUnread:N0} could not be read.";
        LootDropsText.Text = drops;
        LootWatchRemoveButton.IsEnabled = _viewModel.SelectedLootWatch is not null;
        LootWatchClearButton.IsEnabled = entries > 0;
    }

    // After connecting. A bridge always starts with the watch off.
    private void StartLootAlarmUi()
    {
        ++_lootSession;
        _lootWatching = false;
        _lootProblem = null;
        _lootSeen = _lootLost = _lootUnread = 0;
        _lootLastName = null;
        _viewModel.LootDrops.Clear();
        _lootAlarmLines.Clear();
        LootLastAlarmText.Visibility = LootRecentAlarmsText.Visibility = Visibility.Collapsed;
        LootLastAlarmText.Text = LootRecentAlarmsText.Text = "";
        _ = SyncLootWatchAsync();
    }

    // Disconnecting or closing. The bridge ends the watch itself when the companion goes away.
    private void SuspendLootAlarmUi()
    {
        ++_lootSession;
        _lootWatching = false;
        _lootProblem = null;
        _lootTimer?.Stop();
        UpdateLootAlarmText();
    }

    // The watch runs while the companion is connected, the box is ticked and the list has an entry.
    // One change at a time; a request made meanwhile is applied afterwards.
    private async Task SyncLootWatchAsync()
    {
        if (_lootSyncBusy) { _lootSyncAgain = true; return; }
        _lootSyncBusy = true;
        try
        {
            do
            {
                _lootSyncAgain = false;
                var wanted = _viewModel.IsConnected && _bridge.SupportsLootWatch && !_shutdownStarted &&
                    _settings.LootAlarm && _settings.LootWatchItems.Count > 0;
                if (wanted == _lootWatching) continue;
                var session = ++_lootSession;
                _lootTimer?.Stop();
                try
                {
                    var status = await _bridge.SetLootWatchAsync(wanted, _lifetime.Token);
                    if (session != _lootSession) continue;
                    _lootProblem = null;
                    _lootWatching = status.On;
                    if (!status.On) continue;
                    // Only what drops from now on counts.
                    _lootCursor = status.Newest;
                    _lootUnreadAtStart = status.Unread;
                    _lootPolls = _lootFailures = 0;
                    _lootTimer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(LootPollMilliseconds) };
                    _lootTimer.Tick -= PollLoot;
                    _lootTimer.Tick += PollLoot;
                    _lootTimer.Start();
                }
                catch (Exception ex)
                {
                    if (session != _lootSession) continue;
                    _lootWatching = false;
                    _lootProblem = "The game did not confirm the change. Untick and tick the box to try again. " + ex.Message;
                    break;
                }
            } while (_lootSyncAgain);
        }
        finally
        {
            _lootSyncBusy = false;
            UpdateLootAlarmText();
        }
    }

    private async void PollLoot(object? sender, EventArgs e)
    {
        if (_lootPollBusy || !_lootWatching || _shutdownStarted) return;
        _lootPollBusy = true;
        var session = _lootSession;
        try
        {
            var poll = await _bridge.PollLootAsync(_lootCursor, _lifetime.Token);
            if (session != _lootSession) return;
            _lootFailures = 0;
            _lootCursor = poll.Last;
            var changed = poll.Drops.Count > 0 || poll.Lost > 0;
            _lootSeen += (ulong)poll.Drops.Count + poll.Lost;
            _lootLost += poll.Lost;
            string? firstHit = null;
            var hits = 0;
            var time = DateTime.Now.ToString("HH:mm:ss");
            var names = new List<string>();
            var lines = new List<string>();
            foreach (var drop in poll.Drops)
            {
                var name = _lootIndex.DisplayName(drop);
                var entry = _lootIndex.Match(drop);
                _lootLastName = name;
                _viewModel.LootDrops.Insert(0, new LootDropRow(time, name, entry is not null ? "Watched" : ""));
                if (entry is null) continue;
                firstHit ??= name;
                hits++;
                names.Add(name);
                lines.Add(LootAlarmSummary.Line(time, name, _lootIndex.Rarity(drop), _lootIndex.AskedFor(_lootIndex.Narrowest(drop) ?? entry)));
            }
            while (_viewModel.LootDrops.Count > LootDropRowLimit) _viewModel.LootDrops.RemoveAt(_viewModel.LootDrops.Count - 1);
            if (firstHit is not null)
            {
                // One alarm for a burst of drops.
                PlayLootAlarm();
                SetStatus("Loot alarm", hits == 1 ? $"{firstHit} dropped." : $"{firstHit} and {hits - 1:N0} more watched {(hits == 2 ? "item" : "items")} dropped.", 100);
                ShowLootAlarms(time, names, lines);
            }
            if (++_lootPolls % LootStatusEveryPolls == 0)
            {
                var status = await _bridge.GetLootWatchStatusAsync(_lifetime.Token);
                if (session != _lootSession) return;
                var unread = status.Unread >= _lootUnreadAtStart ? status.Unread - _lootUnreadAtStart : 0;
                changed |= unread != _lootUnread;
                _lootUnread = unread;
                // Something else switched the watch off: ask for it again.
                if (!status.On) { _lootWatching = false; _lootTimer?.Stop(); _ = SyncLootWatchAsync(); return; }
            }
            if (changed) UpdateLootAlarmText();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            // One failed answer is not the end: the next poll asks after the same number again.
            if (session != _lootSession || ++_lootFailures < LootFailuresBeforeStopping) return;
            ++_lootSession;
            _lootWatching = false;
            _lootTimer?.Stop();
            _lootProblem = "Stopped: the game no longer answers. Untick and tick the box to try again. " + ex.Message;
            UpdateLootAlarmText();
        }
        finally { _lootPollBusy = false; }
    }

    // Says which items the alarm rang for. The record of every drop cannot: a fight pushes a watched item down
    // that list and out of it within seconds. So the top of the page's side card names the latest alarm, in the
    // accent colour, and lists the last few watched drops under it with their rarity and the entry of the list
    // each one met.
    // It is text in the side card, not a third list: the page has no room for one at the smallest window, and
    // the in-game panel draws every list nearly a page tall, which would push it off the first screen. Nothing
    // is selected: a selection in the list of watched items arms "Stop Watching Selected".
    private void ShowLootAlarms(string time, IReadOnlyList<string> names, IReadOnlyList<string> lines)
    {
        foreach (var line in lines) _lootAlarmLines.Insert(0, line);
        if (_lootAlarmLines.Count > LootAlarmLineLimit) _lootAlarmLines.RemoveRange(LootAlarmLineLimit, _lootAlarmLines.Count - LootAlarmLineLimit);
        LootLastAlarmText.Text = LootAlarmSummary.Text(time, names);
        LootRecentAlarmsText.Text = string.Join("\n", _lootAlarmLines);
        LootLastAlarmText.Visibility = LootRecentAlarmsText.Visibility = Visibility.Visible;
    }

    // The sound is made by the companion, not the game, so it is as loud as Windows plays this app.
    private static void PlayLootAlarm()
    {
        _ = Task.Run(() =>
        {
            // One alarm at a time: a drop while it sounds is covered by the alarm already playing.
            if (!Monitor.TryEnter(LootAlarmSoundLock)) return;
            try
            {
                try
                {
                    using var stream = new MemoryStream(LootAlarmWave);
                    using var player = new SoundPlayer(stream);
                    player.PlaySync();
                }
                catch
                {
                    // No wave output: fall back to the tones the Movement Speed hotkey uses.
                    for (var round = 0; round < 2; round++) { Console.Beep(659, 110); Console.Beep(831, 110); Console.Beep(988, 110); Thread.Sleep(100); }
                }
            }
            catch { /* No sound device at all: the list of drops still shows what dropped. */ }
            finally { Monitor.Exit(LootAlarmSoundLock); }
        });
    }

    private void TestLootAlarmSound(object sender, RoutedEventArgs e) => PlayLootAlarm();

    private async void ToggleLootAlarm(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded || _shutdownStarted) return;
        _settings.LootAlarm = LootAlarmBox.IsChecked == true;
        await SaveLootAlarmAsync();
    }

    // The button on the Item Catalog page: puts the selected item on the list, or takes it off. The Prefix and
    // Suffix boxes of that page narrow the entry; left on None, every drop of the item counts.
    private async void ToggleLootWatch(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded || _shutdownStarted || _viewModel.SelectedItem is not { } item) return;
        var prefix = _viewModel.SelectedPrefix;
        var suffix = _viewModel.SelectedSuffix;
        var existing = _lootIndex.Find(item.RecordPath, prefix.RecordPath, suffix.RecordPath);
        var entry = existing ?? new LootWatchEntry(LootWatchIndex.Normalize(item.RecordPath), item.Name)
        {
            Prefix = prefix.RecordPath.Length == 0 ? null : new LootWatchAffix(LootWatchIndex.Normalize(prefix.RecordPath), prefix.Name),
            Suffix = suffix.RecordPath.Length == 0 ? null : new LootWatchAffix(LootWatchIndex.Normalize(suffix.RecordPath), suffix.Name)
        };
        if (existing is not null) _settings.LootWatchItems.Remove(existing);
        else _settings.LootWatchItems.Add(entry);
        var name = _lootIndex.DisplayName(entry);
        await SaveLootAlarmAsync();
        SetStatus("Loot alarm", existing is null
            ? entry.Prefix is null && entry.Suffix is null ? $"Watching for every {name}." : $"Watching for {name}."
            : $"No longer watching for {name}.", 100);
    }

    private async void RemoveLootWatch(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded || _shutdownStarted || _viewModel.SelectedLootWatch is not { } row) return;
        _settings.LootWatchItems.Remove(row.Entry);
        await SaveLootAlarmAsync();
    }

    private async void ClearLootWatch(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded || _shutdownStarted || _settings.LootWatchItems.Count == 0) return;
        if (MessageBox.Show(this, "Remove every item from the loot alarm's list?", "Loot alarm", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _settings.LootWatchItems.Clear();
        await SaveLootAlarmAsync();
    }

    private async Task SaveLootAlarmAsync()
    {
        _lootProblem = null;
        RefreshLootWatchList();
        try { await _settings.SaveAsync(); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Could not save setting", MessageBoxButton.OK, MessageBoxImage.Warning); }
        await SyncLootWatchAsync();
    }

    private void ShowLootAlarm(object sender, RoutedEventArgs e) =>
        ShowPage(LootAlarmPage, "Loot Alarm", "Hear it when an item you are farming drops.", LootAlarmNav);
}
