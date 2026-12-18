using GrimDawnCompanion.Core;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GrimDawnCompanion.App;

public partial class McpSettings : UserControl
{
    public McpSettings() => InitializeComponent();

    // Attach once to the existing Settings host. No changes to the six desktop
    // pages, the server-only startup path or the game bridge.
    internal static void Register() =>
        EventManager.RegisterClassHandler(typeof(MainWindow),LoadedEvent,new RoutedEventHandler(Attach));

    private static void Attach(object sender, RoutedEventArgs e)
    {
        if (sender is MainWindow window && window.SettingsPage.Content is StackPanel host &&
            !host.Children.OfType<McpSettings>().Any()) host.Children.Insert(0,new McpSettings());
    }

    private McpSetupState? _mcpConfig;
    private DispatcherTimer? _mcpPoll;
    private int _mcpGeneration;
    private bool _mcpLoading, _mcpRefreshRunning, _mcpWriting;
    private bool _mcpSettingFields, _mcpDraft, _mcpVisionPreference;
    private string? _mcpMessage;
    private static string McpExecutable => Environment.ProcessPath ?? "";
    private bool McpHere => string.Equals(_mcpConfig?.Entry?.Command,McpExecutable,StringComparison.OrdinalIgnoreCase);

    private void McpVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) { _mcpPoll?.Stop(); return; }
        if (_mcpPoll == null)
        {
            _mcpPoll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
            _mcpPoll.Tick += (_,_) => UpdateSessions();
        }
        _mcpPoll.Start();
        UpdateSessions();
        if (!_mcpDraft && !_mcpWriting) LoadMcp();
    }

    private void McpUnloaded(object sender, RoutedEventArgs e) => _mcpPoll?.Stop();

    // Status covers every cooperating local client. Only the Codex launch entry is editable.
    private async void UpdateSessions()
    {
        if (_mcpRefreshRunning || !IsVisible) return;
        _mcpRefreshRunning = true;
        try
        {
            var all = await Task.Run(() => McpSessions.Active());
            if (!IsVisible) return;
            var here = all.Where(s => s.SameBuild).ToArray();
            int others = all.Length - here.Length;
            McpLive.Text = here.Length switch
            {
                0 when others > 0 => "Connected elsewhere",
                0 => "No session detected",
                1 => "Connected",
                _ => $"{here.Length} connections"
            };
            McpDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,here.Length > 0 ? "Accent" : "SecondaryText");
            static string Permissions(McpSession session)
            {
                var modes = new List<string> { "Read saves" };
                if (session.Notes) modes.Add("save decisions");
                if (session.Vision) modes.Add("capture");
                if (session.Control) modes.Add("control");
                return string.Join(", ",modes);
            }
            string detail = here.Length == 0 ? "Your AI client starts the server. MyGDAssistant can stay closed." :
                "Active in this build · " + string.Join("  /  ",here.Select(Permissions).Distinct());
            if (others > 0) detail += $"  {others} connected to other builds.";
            McpSessionLine.Text = detail;
        }
        finally { _mcpRefreshRunning = false; }
    }

    private void SetMcpBusy(bool busy)
    {
        McpCharacter.IsEnabled = McpNotesBox.IsEnabled = McpControlBox.IsEnabled = !busy;
        McpVisionBox.IsEnabled = !busy && McpControlBox.IsChecked != true;
        McpApply.IsEnabled = McpDisable.IsEnabled = !busy;
    }

    private async void LoadMcp()
    {
        int generation = ++_mcpGeneration;
        _mcpLoading = true;
        SetMcpBusy(true);
        _mcpDraft = false;
        _mcpConfig = null;
        _mcpMessage = null;
        McpConfigured.Text = "Reading configuration…";
        McpFeedback.Text = "";
        try
        {
            var setup = McpSetup.Codex();
            McpConfigured.ToolTip = setup.FileName;
            var loaded = await Task.Run(setup.Read);
            if (generation != _mcpGeneration) return;
            _mcpConfig = loaded;
        }
        catch (Exception)
        {
            if (generation != _mcpGeneration) return;
            _mcpMessage = "Could not safely read this configuration. Use Copy JSON or Copy TOML for manual setup. No files changed.";
        }
        if (generation != _mcpGeneration) return;
        ShowMcpOptions();
        _mcpLoading = false;
        SetMcpBusy(false);
        DescribeMcp();
    }

    private void ShowMcpOptions()
    {
        _mcpSettingFields = true;
        var options = _mcpConfig?.Options ?? new McpLaunch();
        McpCharacter.Text = options.Character ?? "";
        McpNotesBox.IsChecked = options.Notes;
        McpControlBox.IsChecked = options.Control;
        McpVisionBox.IsChecked = options.Vision;
        _mcpVisionPreference = options.Vision && !options.Control;
        _mcpSettingFields = false;
    }

    private McpLaunch SelectedOptions() => new(string.IsNullOrWhiteSpace(McpCharacter.Text) ? null : McpCharacter.Text.Trim(),
        McpVisionBox.IsChecked == true || McpControlBox.IsChecked == true,McpControlBox.IsChecked == true,McpNotesBox.IsChecked == true);

    private void McpEdited(object sender, RoutedEventArgs e)
    {
        if (_mcpSettingFields || _mcpWriting || _mcpLoading || !IsLoaded) return;
        if (sender == McpVisionBox) _mcpVisionPreference = McpVisionBox.IsChecked == true;
        if (sender == McpControlBox)
        {
            _mcpSettingFields = true;
            McpVisionBox.IsChecked = _mcpVisionPreference || McpControlBox.IsChecked == true;
            _mcpSettingFields = false;
        }
        McpVisionBox.IsEnabled = McpControlBox.IsChecked != true;
        _mcpMessage = null;
        DescribeMcp();
    }

    private void DescribeMcp()
    {
        var saved = _mcpConfig?.Entry;
        var draft = SelectedOptions();
        _mcpDraft = draft != (_mcpConfig?.Options ?? new McpLaunch());
        bool enabled = saved?.Enabled == true;
        McpConfigured.Text = _mcpConfig == null ? "Manual setup only" : saved == null ? "Not configured" :
            !enabled ? "Disabled in client" : McpHere ? "Enabled for this build" : "Enabled for another build";
        McpConfigured.ToolTip = saved == null ? McpSetup.Codex().FileName :
            McpSetup.Codex().FileName + Environment.NewLine + saved.Command;
        McpToolCount.Text = $"{draft.ToolCount} tools" + (_mcpDraft ? " · unsaved" : "");
        McpRisk.Visibility = draft.Control ? Visibility.Visible : Visibility.Collapsed;
        McpDisable.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        McpDisable.IsEnabled = enabled && !_mcpWriting;
        McpApply.Content = saved == null ? "Set up MCP" : !enabled ? "Enable MCP" :
            !McpHere ? "Use this build" : "Apply changes";
        McpApply.IsEnabled = _mcpConfig != null && !_mcpWriting && (!enabled || !McpHere || _mcpDraft);
        McpApply.ToolTip = McpExecutable;

        McpFeedback.Text = _mcpMessage ?? (_mcpConfig == null ?
            "Use Copy JSON or Copy TOML to configure this client manually." :
            _mcpDraft ? "Save to update this client, then fully restart it. Existing sessions keep their permissions until closed." :
            enabled && McpHere ? "Ask your client to check your Grim Dawn inventory. If no session appears, fully quit and reopen the client." :
            enabled ? "Switch the client to this executable and restart it. Changes apply to future sessions." :
            "Set up MCP, restart your client and ask it to check your Grim Dawn inventory. No API key needed here.");
    }

    private void McpRefreshClicked(object sender,RoutedEventArgs e)
    {
        if (!_mcpWriting) { LoadMcp(); UpdateSessions(); }
    }

    private void McpApplyClicked(object sender,RoutedEventArgs e) => SaveMcp(true);
    private void McpDisableClicked(object sender,RoutedEventArgs e) => SaveMcp(false);

    private async void SaveMcp(bool enable)
    {
        // Explicit desktop actions only. Never apply edits via a mirrored button in the game.
        if (Window.GetWindow(this)?.IsActive != true || _mcpWriting || _mcpLoading || _mcpConfig == null) return;
        var shown = _mcpConfig;
        var options = SelectedOptions();
        _mcpWriting = true;
        SetMcpBusy(true);
        McpFeedback.Text = "Saving client configuration…";
        try
        {
            var setup = McpSetup.Codex();
            _mcpConfig = await Task.Run(() => setup.Save(shown,McpExecutable,options,enable));
            ShowMcpOptions();
            _mcpMessage = enable ?
                "Saved. Fully quit and reopen your AI client. Ask it to check your inventory to start a session." :
                "Disabled for future sessions. Quit your AI client to end any existing connection.";
            if (shown.Revision != "absent" && _mcpConfig.Revision != shown.Revision)
                _mcpMessage += " A backup is beside the client file.";
        }
        catch (Exception)
        {
            _mcpMessage = "Could not confirm the change. Refresh to check the file. If it is locked or customized, copy the setup for manual use.";
        }
        finally
        {
            _mcpWriting = false;
            SetMcpBusy(false);
            DescribeMcp();
            UpdateSessions();
        }
    }

    private void McpCopyJson(object sender,RoutedEventArgs e) => CopyMcp(false);
    private void McpCopyToml(object sender,RoutedEventArgs e) => CopyMcp(true);

    private void CopyMcp(bool toml)
    {
        if (Window.GetWindow(this)?.IsActive != true || _mcpLoading || _mcpWriting) return;
        try
        {
            var options = SelectedOptions();
            Clipboard.SetText(toml ? McpSetup.CopyToml(McpExecutable,options) : McpSetup.CopyJson(McpExecutable,options));
            _mcpMessage = (toml ? "TOML" : "JSON") + " copied. Add the grim_dawn entry to your client and restart it.";
        }
        catch (Exception) { _mcpMessage = "Could not copy. Check the character name and try again."; }
        DescribeMcp();
    }
}
