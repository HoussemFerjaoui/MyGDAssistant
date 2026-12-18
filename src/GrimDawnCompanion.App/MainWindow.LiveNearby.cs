using GrimDawnCompanion.Core;
using System.Windows;
using System.Windows.Threading;

namespace GrimDawnCompanion.App;

public partial class MainWindow
{
    private const string NearbyHint = "Distance is horizontal. A missing enemy does not confirm a kill.";
    private readonly DispatcherTimer _nearbyTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private LiveNearbyFeed _nearbyFeed = new();
    private bool _nearbyBusy;
    private CancellationTokenSource? _nearbySession;
    private bool _nearbyFirstReading;

    private void StartLiveNearbyUi()
    {
        _nearbyFeed = new();
        LiveRadarBox.IsChecked = RadarHeroesBox.IsChecked = false;
        LiveRadiusBox.SelectedIndex = 0;
        LiveNearbyBox.IsEnabled = _bridge.SupportsLiveNearby;
        StopLiveNearby(_bridge.SupportsLiveNearby ? "Ready to track nearby enemies." :
            "Live Nearby is unavailable with this game build or bridge.");
    }

    private void SuspendLiveNearbyUi()
    {
        LiveNearbyBox.IsEnabled = false;
        StopLiveNearby("Connect to Grim Dawn to check availability.");
    }

    private void LiveNearbyUnselected(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource == LiveNearbyTab && LiveNearbyBox.IsChecked == true) StopLiveNearby();
    }

    private void StopLiveNearby(string status = "Tracking stopped.")
    {
        var previous = _nearbySession;
        _nearbySession = null;
        previous?.Cancel();
        previous?.Dispose();
        _nearbyTimer.Stop();
        _nearbyTimer.Tick -= PollLiveNearby;
        LiveNearbyBox.IsChecked = false;
        ClearLiveNearby(status);
    }

    private void ClearLiveNearby(string status)
    {
        _nearbyFeed.Clear();
        LiveNearbyGrid.ItemsSource = null;
        LiveNearbyStatusText.Text = status;
        LiveNearbyDetailText.Text = NearbyHint;
    }

    private void ToggleLiveNearby(object sender, RoutedEventArgs e)
    {
        if (LiveNearbyBox.IsChecked != true || !LiveNearbyBox.IsEnabled ||
            !LiveNearbyTab.IsSelected || NavigationPage.Visibility != Visibility.Visible)
        {
            StopLiveNearby();
            return;
        }
        if (_nearbyTimer.IsEnabled) return;
        ClearLiveNearby("Waiting for a fresh reading…");
        _nearbyFeed.Begin(Environment.TickCount64);
        _nearbyFirstReading = true;
        _nearbySession = new();
        _nearbyTimer.Tick += PollLiveNearby;
        _nearbyTimer.Start();
    }

    private async void PollLiveNearby(object? sender, EventArgs e)
    {
        if (!LiveNearbyTab.IsSelected || NavigationPage.Visibility != Visibility.Visible ||
            LiveNearbyBox.IsChecked != true) { StopLiveNearby(); return; }
        if (!_bridge.IsConnected) { SuspendLiveNearbyUi(); return; }

        // Expire old rows even if a previous reply is still outstanding.
        var requested = Environment.TickCount64;
        if (_nearbyFeed.Expire(requested)) ClearLiveNearby("Reading expired. Waiting for a fresh sample…");
        if (_nearbyBusy || _nearbySession is not { } session) return;
        _nearbyBusy = true;
        try
        {
            var reply = await _bridge.GetLiveNearbyAsync(_lifetime.Token, session.Token, LiveRadius);
            if (session != _nearbySession) return;
            // The first request starts sampling. Let the next request report a missing map.
            var first = _nearbyFirstReading;
            _nearbyFirstReading = false;
            if (first && reply.WaitingForMap) return;
            if (reply.WaitingForMap) ClearLiveNearby("Waiting for map data. Keep the minimap or full map visible.");
            else if (reply.Sample is not { } sample) ClearLiveNearby("Waiting for a character to finish loading…");
            else if (_nearbyFeed.Accept(sample, requested, Environment.TickCount64)) ShowLiveNearby();
            else if (_nearbyFeed.Current is null) ClearLiveNearby("Waiting for a fresh reading…");
        }
        catch (Exception ex)
        {
            if (session != _nearbySession) return;
            switch (ex.Message)
            {
                case "ERROR BRIDGE_BUSY":
                    if (_nearbyFeed.Current is null) ClearLiveNearby("Bridge busy. Waiting for a fresh reading…");
                    break;
                case "ERROR LIVE_NEARBY_UNAVAILABLE":
                    LiveNearbyBox.IsEnabled = false;
                    StopLiveNearby("Live Nearby is unavailable. Reconnect with a supported bridge.");
                    break;
                case "ERROR LIVE_NEARBY_FAULT":
                    LiveNearbyBox.IsEnabled = false;
                    StopLiveNearby("Live Nearby stopped after a game read fault. Please report where it happened. Disconnect and reconnect to retry.");
                    break;
                default:
                    StopLiveNearby("Live Nearby stopped. " + ex.Message);
                    break;
            }
        }
        finally { _nearbyBusy = false; }
    }

    private void FilterLiveNearby(object sender, RoutedEventArgs e) => ShowLiveNearby();

    private sealed record NearbyRow(uint PlayerId, uint Id, string Name, string Rank, string Distance, string State, string Record);

    private void ShowLiveNearby()
    {
        if (_nearbyFeed.Expire(Environment.TickCount64)) ClearLiveNearby("Waiting for a fresh reading…");
        if (_nearbyFeed.Current is not { } sample) return;

        var rows = sample.Entries
            .Where(entry => (entry.Alive || LiveInactiveBox.IsChecked == true) &&
                            (entry.Rank != 2 || LiveHeroesBox.IsChecked == true))
            .Select(entry => new NearbyRow(sample.PlayerId, entry.Id, entry.Name,
                entry.Rank switch { 2 => "Hero", 3 => "Boss", 4 => "Quest", _ => "Superboss" },
                entry.DistanceFrom(sample.Player).ToString("0.0"),
                $"{(entry.Alive ? "Alive" : "Inactive")} ({entry.Life})", entry.Record))
            .ToArray();
        if (LiveNearbyGrid.ItemsSource is not NearbyRow[] previous || !previous.SequenceEqual(rows))
        {
            var selected = LiveNearbyGrid.SelectedItem as NearbyRow;
            LiveNearbyGrid.ItemsSource = rows;
            if (selected is not null)
                LiveNearbyGrid.SelectedItem = rows.FirstOrDefault(row => row.PlayerId == selected.PlayerId &&
                    row.Id == selected.Id && row.Record == selected.Record && row.Rank == selected.Rank);
        }
        string warning = sample.Unread != 0 || sample.Truncated
            ? $"   •   Partial sample ({sample.Unread} unreadable{(sample.Truncated ? ", list capped" : "")})"
            : "";
        var source = sample.Regional ? "loaded areas" : LiveRadius == 100 ? "map" : "map fallback";
        LiveNearbyStatusText.Text = $"{rows.Length} shown within {LiveRadius}   •   {sample.Considered} checked   •   {source}{warning}";
        var detail = _nearbyFeed.LastChange is { } change
            ? $"Last change at sample {change.Sequence}   •   {change.Name} (ID {change.Id})   •   Alive ({change.From}) → Inactive ({change.To})"
            : NearbyHint;
        LiveNearbyDetailText.Text = $"Sample {sample.Sequence}   •   {sample.AgeMs} ms old at source   •   {sample.Micros} µs reading this pass\n{detail}";
    }
}
