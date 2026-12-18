using System.Windows;

namespace GrimDawnCompanion.App;

public partial class MainWindow
{
    // Counts connections and changes, so that a late answer never overwrites a newer state.
    private int _mapRevealOperation;

    private const string MapRevealOnText = "On. The map and minimap show the whole area. Nothing in your save is changed.";
    private const string MapRevealOffText = "Off. The map shows what your character has explored.";
    private const string MapRevealWaitingText = "Switches on when you connect to the game.";
    private const string MapRevealUnavailableText =
        "Not available with this game version or bridge. It needs Grim Dawn 1.3.1.2; restart the game if an older bridge is still loaded.";

    // Runs after settings load. The checkbox is the saved choice and can be changed without a connection.
    private void ApplyMapRevealSettings()
    {
        MapRevealBox.IsChecked = _settings.RevealMap;
        MapRevealStatusText.Text = _settings.RevealMap ? MapRevealWaitingText : MapRevealOffText;
    }

    // After connecting. A bridge always starts with the reveal off, so the saved choice is applied once.
    private void StartMapRevealUi()
    {
        var operation = ++_mapRevealOperation;
        if (!_bridge.SupportsMapReveal) { MapRevealStatusText.Text = MapRevealUnavailableText; return; }
        if (_settings.RevealMap) _ = ApplyMapRevealAsync(true, operation);
        else MapRevealStatusText.Text = MapRevealOffText;
    }

    // Disconnecting or closing. The bridge ends the reveal itself when the companion goes away.
    private void SuspendMapRevealUi()
    {
        ++_mapRevealOperation;
        MapRevealBox.IsEnabled = true;
        MapRevealStatusText.Text = _settings.RevealMap ? MapRevealWaitingText : MapRevealOffText;
    }

    private async void ToggleMapReveal(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded || _shutdownStarted) return;
        var wanted = MapRevealBox.IsChecked == true;
        _settings.RevealMap = wanted;
        string? saveProblem = null;
        try { await _settings.SaveAsync(); }
        catch (Exception ex) { saveProblem = " The choice could not be saved: " + ex.Message; }
        if (_viewModel.IsConnected && _bridge.SupportsMapReveal) await ApplyMapRevealAsync(wanted, ++_mapRevealOperation);
        else MapRevealStatusText.Text = _viewModel.IsConnected ? MapRevealUnavailableText : wanted ? MapRevealWaitingText : MapRevealOffText;
        if (saveProblem is not null) MapRevealStatusText.Text += saveProblem;
    }

    // One command, no retry. The text shows what the bridge confirmed, not what was asked for.
    private async Task ApplyMapRevealAsync(bool on, int operation)
    {
        MapRevealBox.IsEnabled = false;
        MapRevealStatusText.Text = on ? "Switching on…" : "Switching off…";
        try
        {
            var confirmed = await _bridge.SetMapRevealAsync(on, _lifetime.Token);
            if (operation == _mapRevealOperation) MapRevealStatusText.Text = confirmed ? MapRevealOnText : MapRevealOffText;
        }
        catch (Exception ex)
        {
            if (operation == _mapRevealOperation)
                MapRevealStatusText.Text = "The game did not confirm the change, so the map may be in either state. Untick and tick the box to try again. " + ex.Message;
        }
        finally
        {
            if (operation == _mapRevealOperation) MapRevealBox.IsEnabled = true;
        }
    }
}
