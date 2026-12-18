using GrimDawnCompanion.App;
using GrimDawnCompanion.Core;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Xml.Linq;

// The in-game panel, as far as it can be checked without a game: the text the companion writes for the
// bridge, the answers it reads, the mirror of real window controls, and the places the feature is wired in.
internal static class OverlayRegression
{
    private sealed record Row(string Id, string Name, int Level, DateTime Seen, bool Found);
    // Without an Id, and equal to another one with the same name: only being another object tells two apart.
    private sealed record Plain(string Name);

    public static void Run(string root, Action<bool, string> require)
    {
        Protocol(require);
        Gate(require);
        Exception? failure = null;
        var thread = new Thread(() => { try { Mirror(require); } catch (Exception ex) { failure = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        require(failure is null, "in-game panel: the mirror of window controls ran without an error" + (failure is null ? "" : ": " + failure));
        Source(root, require);
    }

    private static void Protocol(Action<bool, string> require)
    {
        require(OverlayText.Clean("• A — B…\r\n“q” ‘r’ 3 × 4\tend ✦") == "- A - B...\n\"q\" 'r' 3 x 4 end" && OverlayText.Clean(null) == "" &&
                OverlayText.Clean("café ½") == "café ½",
            "in-game panel: characters the panel's font lacks are replaced by plain ones or left out; Latin letters stay");
        require(OverlayText.Label("⌕   Item Catalog") == "Item Catalog" && OverlayText.Label("a\nb   c") == "a b c",
            "in-game panel: a label is one line without the gaps a removed symbol leaves");
        require(OverlayWriter.Escape("a\\b\nc\u001Fd\u001Ee\tf") == "a\\\\b\\ncdef" && OverlayWriter.Id("Catalog Page/1") == "Catalog_Page_1" &&
                OverlayWriter.Id("") == "_" && OverlayWriter.Id(new string('x', 200)).Length == 120,
            "in-game panel: a field keeps line breaks and backslashes and nothing that could end it; an id is plain");
        var writer = new OverlayWriter();
        var first = writer.Add('T', "0", "one\ntwo");
        writer.Add('[');
        var open = writer.Add('(');
        writer.RemoveFrom(open);
        writer.Add(']');
        writer.Set(first, 0, "3");
        var fs = OverlayWriter.FieldSeparator; var rs = OverlayWriter.RecordSeparator;
        require(writer.ToString() == $"T{fs}3{fs}one\\ntwo{rs}[{rs}]{rs}" && writer.Count == 3 && writer.Kind(1) == '[',
            "in-game panel: a description is its records in order, and a record can be changed or taken back before it is sent");
        var longText = string.Concat(Enumerable.Repeat("aé€😀", 900));
        var pieces = OverlayWriter.Pieces(longText).ToArray();
        require(string.Concat(pieces) == longText && pieces.Length > 1 && pieces.All(piece => Encoding.UTF8.GetByteCount(piece) <= 3000 &&
                !char.IsLowSurrogate(piece[0]) && !char.IsHighSurrogate(piece[^1])) && !OverlayWriter.Pieces("").Any(),
            "in-game panel: a description is cut into pieces of at most 3,000 bytes, never inside a character");

        var poll = OverlayPoll.Parse($"OK UI 1 7 2 5\tgo{fs}c{fs}\tname{fs}t{fs}a b");
        require(poll is { Open: true, Last: 7, Lost: 2, Opening: 5 } && poll.Events.Count == 2 && poll.Events[0] == new OverlayEvent(6, "go", 'c', "") &&
                poll.Events[1] == new OverlayEvent(7, "name", 't', "a b") && OverlayPoll.Command(7) == "UI\tPOLL\t7",
            "in-game panel: the player's actions are read with their numbers, ids and values");
        require(OverlayPoll.Parse("OK UI 0 0 0 0") is { Open: false, Typing: false, Last: 0, Opening: 0, Events.Count: 0 }, "in-game panel: an answer without actions is read");
        require(poll is { Typing: false } && OverlayPoll.Parse("OK UI 3 0 0 9") is { Open: true, Typing: true, Opening: 9 } && OverlayPoll.Parse("OK UI 2 0 0 0") is { Open: false, Typing: true },
            "in-game panel: the answer says whether the panel is open and whether it has the keyboard");
        require(OverlayWriter.Mark("") == 2166136261u && OverlayWriter.Mark("Item 3" + fs + "3") == 2419152213u && OverlayWriter.Mark(new[] { "Item 3", "3" }) == 2419152213u &&
                OverlayWriter.Mark("café") != OverlayWriter.Mark("cafe"),
            "in-game panel: the mark of a text is the same number the bridge computes for it");
        foreach (var bad in new[] { "OK UI 4 0 0 0", "OK UI 1 0 0", "OK UI 1 0 0 x", "OK UI 1 1 0 0\tgo", $"OK UI 1 0 0 0\tgo{fs}c{fs}", $"OK UI 1 1 0 0\t{fs}c{fs}", $"OK UI 1 1 0 0\tgo{fs}cc{fs}", "ERROR OVERLAY_UNAVAILABLE", "" })
        {
            var refused = false;
            try { OverlayPoll.Parse(bad); } catch (InvalidOperationException) { refused = true; }
            require(refused, "in-game panel: a malformed answer is refused: " + bad.Replace(fs, '|').Replace('\t', ' '));
        }
        require(OverlayStatus.Parse("OK UI_STATUS 2 1 4242 1920 1080 1") == new OverlayStatus(2, true, 4242, 1920, 1080, true) &&
                OverlayStatus.Parse("OK UI_STATUS 1 0 7 0 0 0") is { State: 1, Open: false, Listening: false }, "in-game panel: the status is read");
        foreach (var bad in new[] { "OK UI_STATUS 4 1 0 0 0 0", "OK UI_STATUS 2 1 4242 1920 1080", "OK UI_STATUS 2 1 0 0 0 2" })
        {
            var statusRefused = false;
            try { OverlayStatus.Parse(bad); } catch (InvalidOperationException) { statusRefused = true; }
            require(statusRefused, "in-game panel: a status that is not one is refused: " + bad);
        }
        var small = new OverlayWriter();
        small.Add('A', "nav", "2", "One", "Two", "Three");
        small.Add('C', "box", "1", "1", "Box", "");
        small.Add('B', "go", "1", "0", "Go", "");
        small.Add('a');
        var listed = new OverlayWriter();
        listed.Add('O', "kind", "1", "1", "", "All", "Weapons");
        listed.Add('O', "none", "1", "-1", "", "All");
        listed.Add('G', "rows", "1", "5", "2", "0", "100", "1", "0", "77", "NAME", "100");
        listed.Add('T', "0", "text does not count");
        listed.Add('E', "q", "1", "0", "two words", "");
        listed.Add('S', "speed", "1", "100", "500", "5", "150", "");
        require(small.Selections() == 3280950970u && small.Selections() == OverlayWriter.Mark("nav=2;box=1;") &&
                listed.Selections() == OverlayWriter.Mark("kind=" + OverlayWriter.Mark("Weapons") + ";none=0;rows=77;q=two words;speed=150;"),
            "in-game panel: the mark of what is set on a page (rows, list items, tick boxes, tabs, text boxes, sliders) is the number the bridge computes for the same page");
        require(OverlayWriter.Mark(new[] { "k3", "Item 3", "3" }) == 3243551200u, "in-game panel: the mark of a row, its key and its cells, is the number the bridge computes for it");

        // Settings from before the panel existed: it would get F9 (0x78).
        var panelKey = new AssistHotkey(0x78, 0);
        var noBookmarks = Array.Empty<(string Name, int? Key)>();
        require(OverlayKeys.TakenBy(panelKey, new AssistHotkey(0x78, 0), noBookmarks) == "the Movement Speed hotkey" &&
                OverlayKeys.TakenBy(panelKey, new AssistHotkey(0x78, 4), noBookmarks) is not null,
            "in-game panel: where Movement Speed is already on F9, alone or with another key held, the panel does not take F9 as well");
        require(OverlayKeys.TakenBy(panelKey, null, new (string Name, int? Key)[] { ("Camp", 0x41), ("Home", 0x78) }) == "the bookmark “Home”",
            "in-game panel: where a bookmark is already on Ctrl+Alt+F9, the panel does not take F9 as well");
        require(OverlayKeys.TakenBy(panelKey, new AssistHotkey(0x77, 0), new (string Name, int? Key)[] { ("Camp", 0x41), ("None", null) }) is null &&
                OverlayKeys.TakenBy(null, new AssistHotkey(0x78, 0), noBookmarks) is null,
            "in-game panel: a free key stays the panel's, and a panel without a key clashes with nothing");

        var asked = new OverlayQuestion("q1", "Caption", "Text", MessageBoxButton.YesNo, MessageBoxResult.None);
        var defaulted = new OverlayQuestion("q2", "Caption", "Text", MessageBoxButton.YesNo, MessageBoxResult.Yes);
        var only = new OverlayQuestion("q3", "Caption", "Text", MessageBoxButton.OK, MessageBoxResult.None);
        var three = new OverlayQuestion("q4", "Caption", "Text", MessageBoxButton.YesNoCancel, MessageBoxResult.No);
        require(asked.Buttons.SequenceEqual(new[] { MessageBoxResult.Yes, MessageBoxResult.No }) && asked is { Usual: 1, Cautious: 1 } &&
                defaulted is { Usual: 0, Cautious: 1 } && only is { Usual: 0, Cautious: 0 } && only.Buttons.Count == 1 &&
                three is { Usual: 1, Cautious: 2 } && OverlayQuestion.Label(MessageBoxResult.Cancel) == "Cancel",
            "in-game panel: Escape answers a question with No or Cancel, and so does Enter unless the question names another default");
    }

    private sealed class Clock : TimeProvider
    {
        public long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
    }

    // A game window that never changes, and counts what is done to it.
    private sealed class Game : IMcpSurface
    {
        public int Points, Clicks, Process = 42;
        public McpScreen Grab(CancellationToken token) => new(100, Process, 256, 256, new byte[256 * 256 * 4], () => "ZmFrZQ==");
        public bool Point(McpScreen screen, int x, int y) { Points++; return true; }
        public bool Click(McpScreen screen, int x, int y, bool right) { Clicks++; return true; }
        public void Settle(CancellationToken token) { }
    }

    // The MCP server's Game control and the panel. The server clicks at a pixel its client chose in the game's
    // window; while the panel or one of its questions can be pressed there, it must point at nothing and
    // click nothing.
    private static void Gate(Action<bool, string> require)
    {
        // What the companion publishes, read back the way the server reads it. The number is no game's.
        var game = 0x40000000 + Environment.ProcessId % 0x10000000;
        require(OverlayGate.Read(game) is { Published: false, Blocked: false }, "in-game panel: with no companion connected nothing is published for the MCP server, and nothing is held back");
        using (var gate = OverlayGate.Publish(game))
        {
            var idle = OverlayGate.Read(game);
            gate.Set(true);
            var up = OverlayGate.Read(game);
            gate.Set(true);
            gate.Set(false);
            var down = OverlayGate.Read(game);
            gate.Set(true);
            var again = OverlayGate.Read(game);
            require(idle is { Published: true, Blocked: false } && up is { Published: true, Blocked: true } && up.Showings == idle.Showings + 1 &&
                    down is { Blocked: false } && down.Showings == up.Showings && again is { Blocked: true } && again.Showings == up.Showings + 1,
                "in-game panel: the companion publishes when something of the panel can be pressed, and counts each time it becomes so");
            using var second = OverlayGate.Publish(game);
            require(OverlayGate.Read(game) is { Published: true, Blocked: false }, "in-game panel: a companion that connects anew starts from nothing pressable");
        }
        require(!OverlayGate.Read(game).Published, "in-game panel: what was published goes when the companion goes");

        var window = new Game();
        var clock = new Clock();
        var state = new OverlayGate.State(true, false, 7);
        var control = new McpControl(window, true, clock, _ => state);
        var hero = new McpSnapshot(new string('A', 64), "A", "", 24, 123, 1, 1, 1, 4, false, [], []);
        var stamp = clock.GetUtcNow();
        McpReply Act(string name, object arguments) => control.Act(name, JsonSerializer.SerializeToElement(arguments), hero, stamp, _ => "", default, () => true);
        string Frame() => JsonSerializer.Deserialize<JsonElement>(control.Capture(default).Text).GetProperty("frame").GetString()!;
        McpReply Preview() => Act("preview_action", new { frame = Frame(), action = "navigate", x = 40, y = 40, target = "Close" });
        McpReply Commit(McpReply preview) => Act("commit_action", new
        {
            token = JsonSerializer.Deserialize<JsonElement>(preview.Text).GetProperty("result").GetProperty("token").GetString(),
            panel = "navigation", observedTarget = "Close"
        });

        var free = Preview();
        require(!free.IsError && window.Points == 1 && !Commit(free).IsError && window.Clicks == 1,
            "in-game panel: with the panel hidden the MCP server points and clicks as before");

        state = new(true, true, 8);
        var held = Preview();
        require(!control.Capture(default).IsError && held.IsError && held.Text.Contains("in-game panel", StringComparison.Ordinal) && window.Points == 1 && window.Clicks == 1,
            "in-game panel: while the panel is open the MCP server still captures, but points at nothing and clicks nothing");

        state = new(true, false, 8);
        var before = Preview();
        state = new(true, true, 9);
        require(!before.IsError && window.Points == 2 && Commit(before).IsError && window.Clicks == 1,
            "in-game panel: a preview made with the panel hidden is not committed when the panel was opened in between");

        state = new(true, false, 9);
        var earlier = Preview();
        state = new(true, false, 10);
        require(!earlier.IsError && Commit(earlier).IsError && window.Clicks == 1,
            "in-game panel: nor when the panel was opened and hidden again in between");

        // A question shows with the main panel hidden. The companion publishes that the same way; here the
        // server reads what is really published for the game the window belongs to.
        window.Process = game;
        using (var asks = OverlayGate.Publish(game))
        {
            var real = new McpControl(window, true, clock, OverlayGate.Read);
            McpReply Try() => real.Act("preview_action", JsonSerializer.SerializeToElement(new
            {
                frame = JsonSerializer.Deserialize<JsonElement>(real.Capture(default).Text).GetProperty("frame").GetString(),
                action = "navigate", x = 40, y = 40, target = "Yes"
            }), hero, stamp, _ => "", default, () => true);
            asks.Set(true);
            var points = window.Points;
            require(Try().IsError && window.Points == points && window.Clicks == 1,
                "in-game panel: while a question of the companion shows, with the panel itself hidden, the MCP server points at nothing and clicks nothing");
            asks.Set(false);
            require(!Try().IsError && window.Points == points + 1, "in-game panel: once it is answered the MCP server may point again");
        }
        var alone = new McpControl(window, true, clock);
        require(!alone.Act("preview_action", JsonSerializer.SerializeToElement(new
            {
                frame = JsonSerializer.Deserialize<JsonElement>(alone.Capture(default).Text).GetProperty("frame").GetString(),
                action = "navigate", x = 40, y = 40, target = "Close"
            }), hero, stamp, _ => "", default, () => true).IsError,
            "in-game panel: a server that was given nothing to ask behaves as it did");
    }

    private static List<string[]> Records(string description) => description
        .Split(OverlayWriter.RecordSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(record => record.Split(OverlayWriter.FieldSeparator)).ToList();

    private static void Mirror(Action<bool, string> require)
    {
        var card = new Style(typeof(Border));
        var main = new Style(typeof(Button));
        var faint = Color.FromRgb(0x9A, 0xAA, 0xC2);
        var clicks = new List<string>();
        var page = new StackPanel();

        page.Children.Add(new TextBlock { Text = "Heading", FontSize = 19 });
        page.Children.Add(new TextBlock { Text = "• Bullet — text", Foreground = new SolidColorBrush(faint) });
        page.Children.Add(new TextBlock { Text = "" });

        var filters = new Grid();
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        var search = new TextBox { Name = "Search", Text = "rift", MaxLength = 60, ToolTip = "Search items" };
        var category = new ComboBox { Name = "Category" };
        foreach (var item in new[] { "All", "Weapons", "Armor" }) category.Items.Add(item);
        category.SelectedIndex = 1;
        Grid.SetColumn(category, 2);
        filters.Children.Add(search);
        filters.Children.Add(category);
        page.Children.Add(filters);

        var box = new CheckBox { Name = "Box", Content = "Tick me" };
        box.Click += (_, _) => clicks.Add("Box:" + box.IsChecked);
        var go = new Button { Name = "Go", Content = "⌕   Go", Style = main };
        go.Click += (_, _) => clicks.Add("Go");
        var folder = new Button { Name = "Folder", Content = "Choose Folder" };
        folder.Click += (_, _) => clicks.Add("Folder");
        var grey = new Button { Name = "Grey", Content = "Not Now", IsEnabled = false };
        grey.Click += (_, _) => clicks.Add("Grey");
        var inCard = new StackPanel();
        inCard.Children.Add(box); inCard.Children.Add(go); inCard.Children.Add(folder); inCard.Children.Add(grey);
        inCard.Children.Add(new Button { Content = "Hidden", Visibility = Visibility.Collapsed });
        page.Children.Add(new Border { Style = card, Child = inCard });

        var speed = new Slider { Name = "Speed", Minimum = 100, Maximum = 500, TickFrequency = 5, IsSnapToTickEnabled = true, Value = 150 };
        var percent = new TextBlock { Text = "150%" };
        DockPanel.SetDock(percent, Dock.Right);
        var dock = new DockPanel();
        dock.Children.Add(percent); dock.Children.Add(speed);
        page.Children.Add(dock);

        var wrap = new WrapPanel();
        wrap.Children.Add(new CheckBox { Content = "Vendors", IsChecked = true });
        wrap.Children.Add(new CheckBox { Content = "Lore notes" });
        page.Children.Add(wrap);

        var rows = Enumerable.Range(0, 200).Select(index => new Row("r" + index, "Item " + index, index, new DateTime(2026, 1, 2), index % 2 == 0)).ToList();
        var list = new DataGrid { Name = "Items", AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = rows };
        list.Columns.Add(new DataGridTextColumn { Header = "NAME", Binding = new Binding("Name"), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        list.Columns.Add(new DataGridTextColumn { Header = "LEVEL", Binding = new Binding("Level") { StringFormat = "X" }, Width = new DataGridLength(70) });
        list.Columns.Add(new DataGridCheckBoxColumn { Header = "OK", Binding = new Binding("Found") });
        list.Columns.Add(new DataGridTextColumn { Header = "GONE", Binding = new Binding("Missing") });
        page.Children.Add(list);

        var tabs = new TabControl { Name = "Tabs" };
        tabs.Items.Add(new TabItem { Header = "One", Content = new TextBlock { Text = "first" } });
        tabs.Items.Add(new TabItem { Header = "Two", Content = new TextBlock { Text = "second" } });
        tabs.SelectedIndex = 0;
        page.Children.Add(tabs);

        page.Children.Add(new Expander { Name = "More", Header = "More", Content = new TextBlock { Text = "inside" } });
        var pictures = new StackPanel { Orientation = Orientation.Horizontal };
        pictures.Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6 });
        page.Children.Add(pictures);
        page.Children.Add(new TextBox { IsReadOnly = true, Text = "F9" });
        page.Children.Add(new ProgressBar { Minimum = 0, Maximum = 200, Value = 80 });

        // A part of the window that acts for the desktop only, as the MCP card on the Settings page does.
        var allow = new CheckBox { Name = "Allow", Content = "Allow clicks" };
        allow.Click += (_, _) => clicks.Add("Allow");
        var who = new TextBox { Name = "Who" };
        var apply = new Button { Name = "Apply", Content = "Apply" };
        apply.Click += (_, _) => clicks.Add("Apply");
        var desktopPart = new StackPanel();
        desktopPart.Children.Add(allow); desktopPart.Children.Add(who); desktopPart.Children.Add(apply);
        var desktopCard = new UserControl { Content = desktopPart };
        page.Children.Add(desktopCard);
        bool InDesktopCard(DependencyObject? node)
        {
            for (; node is not null; node = LogicalTreeHelper.GetParent(node)) if (ReferenceEquals(node, desktopCard)) return true;
            return false;
        }

        var mirror = new OverlayMirror { CardStyle = card, MainButtonStyle = main, FaintColor = faint, DesktopOnly = element => ReferenceEquals(element, folder) || InDesktopCard(element) };
        List<string[]> Describe()
        {
            mirror.Begin();
            mirror.Walk(page, "p0");
            return Records(mirror.End());
        }
        string Line(string[] record) => string.Join('|', record);

        var records = Describe();
        var lines = records.Select(Line).ToList();
        require(lines[0] == "T|1|Heading" && lines[1] == "T|3|- Bullet - text" && lines.Count(line => line.StartsWith("T|", StringComparison.Ordinal) && line.EndsWith("|", StringComparison.Ordinal)) == 0,
            "in-game panel: texts are written with their look (heading, faint), cleaned, and an empty one is left out");
        var columns = lines.FindIndex(line => line.StartsWith("N|", StringComparison.Ordinal));
        require(columns == 2 && lines[2] == "N|p0.3|100|49" && lines[3] == "E|Search|1|60|rift|Search items" && lines[4] == "|" &&
                lines[5] == "O|Category|1|1||All|Weapons|Armor" && lines[6] == "n",
            "in-game panel: a grid's columns stand side by side with their widths, an empty column is skipped, and boxes carry their state: " + string.Join(" / ", lines.Skip(2).Take(5)));
        require(lines[7] == "{|p0.4" && lines[8] == "C|Box|1|0|Tick me|" && lines[9] == "B|Go|1|1|Go|" &&
                lines[10] == "B|Folder|0|0|Choose Folder|" + OverlayMirror.DesktopOnlyTip && lines[11] == "B|Grey|0|0|Not Now|" && lines[12] == "}",
            "in-game panel: a card holds its things; a button that opens a desktop window and one that is switched off cannot be pressed; a hidden one is not there");
        require(lines[13] == "[" && lines[14] == "S|Speed|1|100|500|5|150|" && lines[15] == "T|0|150%" && lines[16] == "]",
            "in-game panel: a dock panel of small things is a row: what fills it first, what is docked right after it");
        require(lines[17] == "<" && lines[18] == "C|p0.6.0|1|1|Vendors|" && lines[19] == "C|p0.6.1|1|0|Lore notes|" && lines[20] == ">",
            "in-game panel: a wrap panel wraps, and things without a name get an id from where they are");
        var table = records[21];
        require(table[0] == "G" && table[1] == "Items" && table[3] == "200" && table[4] == "-1" && table[5] == "0" && table[6] == "100" && table[7] == "4" && table[8] == "80" &&
                table[9] == "0" && string.Join('|', table.Skip(10).Take(8)) == "NAME|200|LEVEL|42|OK|80|GONE|80" && table.Length == 10 + 8 + 80 * 5 &&
                string.Join('|', table.Skip(18).Take(10)) == "r0|Item 0|0|Yes||r1|Item 1|1||" && table[18 + 5 * 26 + 2] == "1A",
            "in-game panel: a list is written with its columns and the first 80 rows, each with its key; a format, a yes/no column and a missing value are handled");
        require(lines[22] == "A|Tabs|0|One|Two" && lines[23] == "T|0|first" && lines[24] == "a" && lines[25] == "X|More|More" && lines[26] == "T|0|inside" && lines[27] == "x",
            "in-game panel: tabs carry their labels and only the selected tab's content; a folding part carries its content");
        require(lines[28] == "T|0|F9" && lines[29] == "P|40" && lines.Count == 33,
            "in-game panel: a row with only a picture is left out, a read-only box is a text, and progress is a percentage");
        require(lines[30] == "C|Allow|0|0|Allow clicks|" + OverlayMirror.DesktopOnlyTip && lines[31] == "E|Who|0|0||" + OverlayMirror.DesktopOnlyTip &&
                lines[32] == "B|Apply|0|0|Apply|" + OverlayMirror.DesktopOnlyTip,
            "in-game panel: a part of the window that is for the desktop only is shown, greyed, with the reason: " + string.Join(" / ", lines.Skip(30)));

        bool Act(string id, char action, string value) => mirror.Apply(new OverlayEvent(1, id, action, value));
        require(Act("Go", 'c', "") && clicks.SequenceEqual(new[] { "Go" }), "in-game panel: pressing a button in the panel raises the real button's Click");
        require(Act("Folder", 'c', "") && Act("Grey", 'c', "") && clicks.Count == 1, "in-game panel: a desktop-only or switched-off button is never pressed from the panel");
        require(Act("Allow", 'k', "1") && allow.IsChecked != true && Act("Who", 't', "someone") && who.Text == "" && Act("Apply", 'c', "") && clicks.Count == 1,
            "in-game panel: nothing on a desktop-only part of the window is ticked, typed in or pressed from the panel, whatever the panel sends");
        require(Act("Box", 'k', "1") && box.IsChecked == true && clicks[^1] == "Box:True" && Act("Box", 'k', "1") && clicks.Count == 2 && Act("Box", 'k', "x") && box.IsChecked == true,
            "in-game panel: ticking a box sets the real box, then raises Click, once; a value that is neither 0 nor 1 does nothing");
        require(Act("Search", 't', new string('y', 70)) && search.Text == new string('y', 60), "in-game panel: typed text goes into the real box, within its length");
        require(Act("Category", 'o', "2:" + OverlayWriter.Mark("Armor")) && category.SelectedIndex == 2 && Act("Category", 'o', "0:" + OverlayWriter.Mark("Weapons")) &&
                Act("Category", 'o', "3:" + OverlayWriter.Mark("Armor")) && Act("Category", 'o', "0") && Act("Category", 'o', "-1:1") && category.SelectedIndex == 2,
            "in-game panel: choosing a list item selects it; one that no longer shows what the player saw, or does not exist, does nothing");
        require(Act("Speed", 's', "9999") && speed.Value == 500 && Act("Speed", 's', "205") && speed.Value == 205, "in-game panel: a slider is moved within its range");
        var row150 = OverlayWriter.Mark(new[] { "r150", "Item 150", "96", "Yes", "" });
        require(Act("Items", 'g', "150:" + row150) && list.SelectedIndex == 150 && ReferenceEquals(list.SelectedItem, rows[150]) &&
                Act("Items", 'g', "151:" + row150) && Act("Items", 'g', "200:" + row150) && Act("Items", 'g', "3") && list.SelectedIndex == 150,
            "in-game panel: choosing a row selects that row of the real list, but not a row that now shows something else");
        require(Act("Items", 'v', "130") && Describe()[21] is var moved && moved[5] == "120" && moved[4] == "150" && moved[18] == "r120" && moved[19] == "Item 120" && moved[9] == row150.ToString(),
            "in-game panel: asked for later rows, the list is written from there, never past its end, and it says what its selected row shows");
        Describe();
        var pressedOn = mirror.Writer.Selections();
        list.SelectedIndex = 151;
        Describe();
        require(mirror.Writer.Selections() != pressedOn, "in-game panel: selecting another row changes the mark a press must carry, so a press made on the older picture is told apart");
        list.SelectedIndex = 150;
        Describe();
        var typedOn = mirror.Writer.Selections();
        search.Text = "10";
        Describe();
        require(mirror.Writer.Selections() != typedOn, "in-game panel: changing what a text box holds changes the mark a press must carry, so a Spawn pressed on a picture that showed another quantity is told apart");
        search.Text = "ab ";
        var spaced = Describe().Single(record => record[0] == "E" && record[1] == "Search");
        search.Text = "a\u0142b";
        var dropped = Describe().Single(record => record[0] == "E" && record[1] == "Search");
        require(spaced[4] == "ab" && dropped[4] == "ab", "in-game panel: a text box is written without a space at its end and without a letter the panel's font lacks; the panel holds what was typed until then, so a press in that moment is refused, not misapplied");

        // Two bookmarks that look alike: same name, same place, same minute. Only their ids differ.
        var twins = new System.Collections.ObjectModel.ObservableCollection<Row>
            { new("a", "Camp", 1, new DateTime(2026, 1, 2), true), new("b", "Camp", 1, new DateTime(2026, 1, 2), true) };
        var twinList = new DataGrid { Name = "Twins", AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = twins };
        twinList.Columns.Add(new DataGridTextColumn { Header = "NAME", Binding = new Binding("Name") });
        var twinPage = new StackPanel();
        twinPage.Children.Add(twinList);
        var twinMirror = new OverlayMirror();
        string[] Twins() { twinMirror.Begin(); twinMirror.Walk(twinPage, "t0"); return Records(twinMirror.End()).Single(); }
        twinList.SelectedIndex = 0;
        var both = Twins();
        var pressedOnA = twinMirror.Writer.Selections();
        var choiceOfA = "0:" + OverlayWriter.Mark(new[] { "a", "Camp" });
        require(string.Join('|', both.Skip(12)) == "a|Camp|b|Camp" && both[9] == OverlayWriter.Mark(new[] { "a", "Camp" }).ToString(),
            "in-game panel: two rows that show the same are written with different keys: " + string.Join('|', both.Skip(12)));
        // A is deleted. B moves into its place, shows the same, and the window selects it, as after Delete.
        twins.RemoveAt(0);
        twinList.SelectedIndex = 0;
        Twins();
        require(twinMirror.Writer.Selections() != pressedOnA,
            "in-game panel: a Delete pressed while A was selected is told apart once B, which looks the same, is selected instead");
        twinList.SelectedIndex = -1;
        require(twinMirror.Apply(new OverlayEvent(1, "Twins", 'g', choiceOfA)) && twinList.SelectedIndex == -1 &&
                twinMirror.Apply(new OverlayEvent(2, "Twins", 'g', "0:" + OverlayWriter.Mark(new[] { "b", "Camp" }))) && twinList.SelectedIndex == 0,
            "in-game panel: a choice of A's row does not select B, which now stands in its place and shows the same; a choice of B's own row does");

        var plain = new List<Plain> { new("Same"), new("Same") };
        var plainList = new DataGrid { Name = "Plain", AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = plain };
        plainList.Columns.Add(new DataGridTextColumn { Header = "NAME", Binding = new Binding("Name") });
        var plainPage = new StackPanel();
        plainPage.Children.Add(plainList);
        string[] Plains() { twinMirror.Begin(); twinMirror.Walk(plainPage, "t1"); return Records(twinMirror.End()).Single(); }
        var first = Plains();
        var again = Plains();
        require(first[12].StartsWith('#') && first[14].StartsWith('#') && first[12] != first[14] && first[13] == "Same" && first[15] == "Same" &&
                again[12] == first[12] && again[14] == first[14],
            "in-game panel: rows of things without an Id are told apart by being different objects, and each keeps its key from one writing to the next");
        require(Act("Tabs", 'a', "1") && tabs.SelectedIndex == 1 && Describe().Select(Line).Contains("T|0|second"), "in-game panel: choosing a tab selects it, and its content is written");
        inCard.Visibility = Visibility.Collapsed;
        var before = clicks.Count;
        require(Act("Go", 'c', "") && clicks.Count == before, "in-game panel: something on a part of the window that was hidden meanwhile is not pressed");
        inCard.Visibility = Visibility.Visible;
        require(!Act("Nowhere", 'c', ""), "in-game panel: an action for something that is not on the page is reported as such");
        mirror.DesktopOnly = element => ReferenceEquals(element, tabs.SelectedItem);
        var desktopTab = Describe().Select(Line).ToArray();
        require(desktopTab.Contains("T|0|" + OverlayMirror.DesktopOnlyTip) && !desktopTab.Contains("T|0|second"),
            "in-game panel: a desktop-only tab never copies its contents into the cached panel");
    }

    private static void Source(string root, Action<bool, string> require)
    {
        string Read(params string[] path) => File.ReadAllText(Path.Combine(new[] { root }.Concat(path).ToArray())).Replace("\r\n", "\n");
        var bridge = Read("src", "GrimDawnBridge", "Bridge.cpp");
        var overlay = Read("src", "GrimDawnBridge", "Overlay.h");
        var config = Read("src", "GrimDawnBridge", "OverlayConfig.h");
        var window = Read("src", "GrimDawnCompanion.App", "MainWindow.xaml.cs");
        var panel = Read("src", "GrimDawnCompanion.App", "MainWindow.Overlay.cs");
        var questions = Read("src", "GrimDawnCompanion.App", "OverlayQuestions.cs");
        var cmake = Read("src", "GrimDawnBridge", "CMakeLists.txt");
        var workflow = Read(".github", "workflows", "build.yml");

        require(bridge.Contains("if (Overlay::available) strcat_s(capabilities, \",OVERLAY2\");", StringComparison.Ordinal) && OverlayStatus.Capability == "OVERLAY2" &&
                bridge.Contains("if (strncmp(line, \"UI\\t\", 3) == 0)", StringComparison.Ordinal) &&
                bridge.Contains("if (!Overlay::available) { Reply(pipe, \"ERROR OVERLAY_UNAVAILABLE\"); return; }", StringComparison.Ordinal) &&
                Regex.Matches(bridge, Regex.Escape("Overlay::Reset();")).Count == 2,
            "in-game panel: the bridge announces the panel only when it verified the game, refuses its commands otherwise, and clears it when a companion comes or goes");
        var unload = bridge.Split("Overlay::Stop();", 2)[1].Split("FreeLibraryAndExitThread", 2)[0];
        require(unload.IndexOf("const bool hooksOff = MH_DisableHook(MH_ALL_HOOKS) == MH_OK;", StringComparison.Ordinal) is >= 0 and var disabled &&
                unload.IndexOf("if (!Overlay::Finish(hooksOff) || !hooksOff) return 1;", StringComparison.Ordinal) is var finished && finished > disabled &&
                unload.IndexOf("MH_RemoveHook(MH_ALL_HOOKS);", StringComparison.Ordinal) > finished &&
                overlay.Contains("if (!MayUnload(hooksOff, !listenerStuck.load(std::memory_order_acquire), callbacks)) return false;", StringComparison.Ordinal),
            "in-game panel: before unloading, the panel is stopped first; while a thread is still inside it, or a hook could not be switched off, nothing is removed and the bridge stays loaded");
        var hooks = new[] { "LRESULT CALLBACK MessageHook(", "void __fastcall PresentSurfaceHook(", "int __fastcall KeyEventsHook(", "int __fastcall MouseEventsHook(", "bool __fastcall ButtonDownHook(" };
        require(hooks.All(hook => Regex.IsMatch(overlay, Regex.Escape(hook) + @"[^{]*\{\s*const Callbacks::Inside inside\(callbacks\);")) &&
                Regex.Matches(overlay, Regex.Escape("const Callbacks::Inside inside(callbacks);")).Count == hooks.Length &&
                !overlay.Contains("UnhookWindowsHookEx(hook)", StringComparison.Ordinal) && Regex.Matches(overlay, @"UnhookWindowsHookEx\(").Count == 1 &&
                overlay.Contains("if (old && !UnhookWindowsHookEx(old) && GetLastError() != ERROR_INVALID_HOOK_HANDLE) listenerStuck.store(true, std::memory_order_release);", StringComparison.Ordinal),
            "in-game panel: each of its five hooks in the game counts itself as in use from its first statement, the three input hooks included, and the listener is taken away in one place that checks the result");
        require(panel.Contains("if (description != _overlaySent || handled != _overlaySentHandled || (poll.Open && poll.Opening != _overlaySentOpening))", StringComparison.Ordinal) &&
                panel.Contains("await _bridge.SetOverlayAsync(description, handled, poll.Opening, _lifetime.Token);", StringComparison.Ordinal) &&
                overlay.Contains("if (show && !open.load(std::memory_order_acquire)) openings.Open();", StringComparison.Ordinal) &&
                overlay.Contains("openings.Described(parsed.second);", StringComparison.Ordinal) &&
                overlay.Contains("const bool stale = wantOpen && openings.Stale();", StringComparison.Ordinal) &&
                panel.Contains("if (action.Value == OverlayWriter.Number(_overlayMirror.Writer.Selections())) _overlayMirror.Apply(action);", StringComparison.Ordinal),
            "in-game panel: a just-opened panel waits for a fresh description, and a press counts only on the selections it was made on");
        var turnStart = panel.Split("private async void PollOverlay", 2)[1];
        require(turnStart.IndexOf("if (poll.Lost > 0)", StringComparison.Ordinal) is > 0 and var gap &&
                turnStart.IndexOf("else foreach (var action in poll.Events)", StringComparison.Ordinal) is var applied && applied > gap &&
                turnStart.IndexOf("_overlaySent = null;", gap, StringComparison.Ordinal) is var resent && resent > gap && resent < applied,
            "in-game panel: when some of the player's actions were lost before they were read, none of the rest is applied and the panel gets the page again");
        var turn = panel.Split("private async void PollOverlay", 2)[1].Split("private void WatchOverlayQuestion", 2)[0];
        require(Regex.Matches(turn, Regex.Escape("_overlayFailures = 0;")).Count == 1 &&
                turn.IndexOf("_overlayFailures = 0;", StringComparison.Ordinal) > turn.IndexOf("await _bridge.SetOverlayAsync(", StringComparison.Ordinal) &&
                panel.Contains("if (!IsActive && _overlayQuestionUnseen < 3) return;", StringComparison.Ordinal),
            "in-game panel: only a whole turn that worked clears the failure count, and a question nobody can see is answered No");
        // A bridge that keeps the pipe open and stops answering: the command gives up after its own ten
        // seconds, which arrives as a cancellation while the companion's own token is still live.
        using (var own = new CancellationTokenSource())
        using (var command = CancellationTokenSource.CreateLinkedTokenSource(own.Token))
        {
            command.Cancel();
            var timedOut = false;
            try { command.Token.ThrowIfCancellationRequested(); } catch (OperationCanceledException) { timedOut = !own.IsCancellationRequested; }
            require(timedOut && OverlayTurns.Failed(own.IsCancellationRequested, false) && !OverlayTurns.Failed(true, false) && !OverlayTurns.Failed(false, true),
                "in-game panel: a command the game did not answer in time is a failed turn; only the companion closing or the connection ending is not");
        }
        require(!OverlayTurns.GiveUpQuestion(true, 2999) && OverlayTurns.GiveUpQuestion(true, 3001) && !OverlayTurns.GiveUpQuestion(false, 60000),
            "in-game panel: a question waits three seconds for a turn that does not come back, and as long as the player likes otherwise");
        require(!turn.Contains("catch (OperationCanceledException) { }", StringComparison.Ordinal) &&
                turn.Contains("if (!OverlayTurns.Failed(_shutdownStarted || _lifetime.IsCancellationRequested, session != _overlaySession)) return;", StringComparison.Ordinal) &&
                turn.IndexOf("if (_overlayQuestions.Count > 0) DropOverlayQuestions();", StringComparison.Ordinal) is > 0 and var dropped &&
                dropped < turn.IndexOf("if (++_overlayFailures < OverlayFailuresBeforeStopping) return;", StringComparison.Ordinal) &&
                turn.Contains("if (_overlayQuestions.Count > 0 && OverlayTurns.GiveUpQuestion(true, Environment.TickCount64 - _overlayTurnStarted)) DropOverlayQuestions();", StringComparison.Ordinal),
            "in-game panel: no failed turn is swallowed; the first one answers a waiting question with No, and so does a turn that hangs");
        require(turn.IndexOf("if (poll.Open || _overlayQuestions.Count > 0 || _overlaySentQuestion)", StringComparison.Ordinal) is > 0 and var flushes &&
                turn.IndexOf("var asks = _overlayQuestions.Count > 0;", flushes, StringComparison.Ordinal) is var asked && asked > flushes &&
                turn.IndexOf("_overlaySentQuestion = asks;", StringComparison.Ordinal) > turn.IndexOf("await _bridge.SetOverlayAsync(", StringComparison.Ordinal) &&
                turn.Contains("&& _overlayQuestions.Count == 0 && !_overlaySentQuestion) return;", StringComparison.Ordinal),
            "in-game panel: when a question has gone, the bridge is told so also while the panel is closed, so that it cannot draw the old question again");
        var entry = Read("src", "GrimDawnCompanion.App", "McpEntry.cs");
        var input = Read("src", "GrimDawnCompanion.App", "McpInput.cs");
        var ready = input.Split("private static bool Ready(", 2)[1];
        require(entry.Contains("new McpControl(new McpInput(),control,null,OverlayGate.Read)", StringComparison.Ordinal) &&
                ready.Contains("return GetForegroundWindow() == window && !OverlayGate.Read(frame.ProcessId).Blocked;", StringComparison.Ordinal) &&
                input.Contains("=> Ready(frame,x,y,out var pixel) && SetCursorPos(pixel.X,pixel.Y);", StringComparison.Ordinal) &&
                input.IndexOf("if (!Ready(frame,x,y,out var pixel)", StringComparison.Ordinal) is > 0 and var checkedLast &&
                checkedLast < input.IndexOf("uint sent = SendInput(2,pair,size);", StringComparison.Ordinal),
            "in-game panel: the MCP server asks about the panel before it moves the pointer and once more right before it clicks");
        require(turn.IndexOf("if (poll.Open || _overlayQuestions.Count > 0 || _overlaySentQuestion) _overlayGate?.Set(true);", StringComparison.Ordinal) is > 0 and var published &&
                published < turn.IndexOf("await _bridge.SetOverlayAsync(", StringComparison.Ordinal) &&
                turn.IndexOf("if (!poll.Open && _overlayQuestions.Count == 0 && !_overlaySentQuestion) _overlayGate?.Set(false);", StringComparison.Ordinal) > turn.IndexOf("_overlaySentQuestion = asks;", StringComparison.Ordinal) &&
                Regex.Matches(panel, Regex.Escape("_overlayGate?.Set(false)")).Count == 1 &&
                panel.Contains("_overlayGate?.Set(true);\n        _overlayQuestions.Add(question);", StringComparison.Ordinal) &&
                panel.IndexOf("try { _overlayGate = OverlayGate.Publish(", StringComparison.Ordinal) is > 0 and var gated &&
                gated < panel.IndexOf("await _bridge.SetOverlayKeyAsync(", StringComparison.Ordinal),
            "in-game panel: the companion says that the panel can be pressed before it sends a page that can be, takes it back only when the bridge has confirmed that nothing is shown, and offers no panel where it cannot say so");
        require(overlay.Contains("SupportedBuilds::Engine(engine) != SupportedBuilds::Build::V1312", StringComparison.Ordinal) &&
                overlay.Contains("IsBuild(renderer, 0x6AF77434, 0x28000)", StringComparison.Ordinal) && overlay.Contains("IsBuild(inputModule, 0x6AF77439, 0x13000)", StringComparison.Ordinal) &&
                Regex.Matches(overlay, @"!Fingerprint\(").Count == 5 && Regex.Matches(overlay, @"!Starts\(").Count == 2 &&
                overlay.IndexOf("!Fingerprint(", StringComparison.Ordinal) < overlay.IndexOf("MH_CreateHook(", StringComparison.Ordinal),
            "in-game panel: every game function it hooks or calls is checked against the 1.3.1.2 files before anything is hooked");
        var frame = overlay.Split("inline void Frame(void* self)", 2)[1].Split("inline void __fastcall PresentSurfaceHook", 2)[0];
        require(frame.IndexOf("Listen(self, wanted || hotkey.load(std::memory_order_acquire) != 0);", StringComparison.Ordinal) is > 0 and var listens &&
                listens < frame.IndexOf("if (!wanted) { Hide();", StringComparison.Ordinal) &&
                overlay.Split("inline void Reset()", 2)[1].Split("inline void Command", 2)[0].Contains("hotkey.store(0, std::memory_order_release);", StringComparison.Ordinal),
            "in-game panel: the key is listened for before anything is drawn, since the key is what opens the panel, and it is forgotten when the companion goes away");
        require(overlay.Contains("if (!HotkeyToggles(hotkey.load(std::memory_order_acquire), hotkeyModifiers.load(std::memory_order_acquire), key, HeldModifiers(), repeated, Holding(wantText))) return false;", StringComparison.Ordinal) &&
                overlay.Contains("wantText.store(io.WantTextInput, std::memory_order_release);", StringComparison.Ordinal) &&
                overlay.Contains("wantText.store(false, std::memory_order_release);", StringComparison.Ordinal),
            "in-game panel: while the player types in one of its boxes, a key that types a character does not also hide the panel");
        require(frame.IndexOf("if (stopping.load(std::memory_order_acquire))", StringComparison.Ordinal) is >= 0 and var stops &&
                frame.IndexOf("Hide();", stops, StringComparison.Ordinal) is var hides && hides > stops &&
                hides < frame.IndexOf("if (released.load(std::memory_order_acquire)) return;", StringComparison.Ordinal),
            "in-game panel: when the bridge is told to stop, the game gets its input back at once, also if the bridge then stays loaded");
        require(Read("src", "GrimDawnCompanion.App", "MainWindow.Bookmarks.cs").Contains("var focused = BookmarkGameHasFocus() && !_overlayTyping;", StringComparison.Ordinal) &&
                panel.Contains("_overlayTyping = poll.Typing;", StringComparison.Ordinal),
            "in-game panel: while the player types in the panel, the companion's own hotkeys rest");
        require(overlay.Contains("return Holding(wantKeyboard) ? 0 : originalKeyEvents(input);", StringComparison.Ordinal) &&
                overlay.Contains("return Holding(wantMouse) ? 0 : originalMouseEvents(input);", StringComparison.Ordinal) &&
                overlay.Contains("GetTickCount64() - frameTick.load(std::memory_order_acquire) < 400", StringComparison.Ordinal),
            "in-game panel: the game is kept from input only while the panel wants it and is being drawn right now");
        require(!Regex.IsMatch(overlay, @"CreateFile|fopen|std::ofstream|std::ifstream|ShellExecute|CreateProcess|WSAStartup|socket\(|Clipboard", RegexOptions.IgnoreCase) &&
                overlay.Contains("io.IniFilename = nullptr;", StringComparison.Ordinal) && overlay.Contains("io.LogFilename = nullptr;", StringComparison.Ordinal),
            "in-game panel: the panel's code opens no file, starts nothing and has no network or clipboard call");
        foreach (var off in new[] { "IMGUI_DISABLE_FILE_FUNCTIONS", "IMGUI_DISABLE_DEFAULT_SHELL_FUNCTIONS", "IMGUI_DISABLE_WIN32_DEFAULT_CLIPBOARD_FUNCTIONS", "IMGUI_DISABLE_WIN32_DEFAULT_IME_FUNCTIONS" })
            require(Regex.IsMatch(config, @"^#define " + off + @"\b", RegexOptions.Multiline), "in-game panel: the drawing library is built without " + off);
        require(cmake.Contains("target_compile_definitions(imgui PUBLIC IMGUI_USER_CONFIG=\"OverlayConfig.h\")", StringComparison.Ordinal) &&
                !cmake.Contains("imgui_demo", StringComparison.Ordinal) && !cmake.Contains("imgui_impl_win32", StringComparison.Ordinal) &&
                workflow.Contains("Check bundled Dear ImGui against the official release", StringComparison.Ordinal) &&
                workflow.Contains("IMGUI_COMMIT: 1ddd7ee13d12cf2663ca175141e38398fab39711", StringComparison.Ordinal),
            "in-game panel: the drawing library is built with this project's settings, and its files are compared with the official release in every build");

        require(window.Contains("StartLootAlarmUi();\n            StartOverlayUi();", StringComparison.Ordinal) &&
                Regex.Matches(window, Regex.Escape("SuspendOverlayUi();")).Count == 2 && window.Contains("ApplyOverlaySettings();", StringComparison.Ordinal) &&
                window.Contains("public bool Overlay { get; set; } = true;", StringComparison.Ordinal) &&
                window.Contains("public AssistHotkey? OverlayHotkey { get; set; } = new(0x78, 0);", StringComparison.Ordinal),
            "in-game panel: it starts with the connection, stops with it and when the companion closes, and its key is F9 unless changed");
        var applied2 = panel.Split("private void ApplyOverlaySettings()", 2)[1].Split("private static bool InMcpCard", 2)[0];
        require(applied2.IndexOf("if (OverlayKeys.TakenBy(_settings.OverlayHotkey, _settings.AssistSpeedHotkey, _viewModel.PositionBookmarks.Select(bookmark => (bookmark.Name, bookmark.Hotkey?.Key))) is { } taken)", StringComparison.Ordinal) is > 0 and var clash &&
                applied2.IndexOf("_settings.OverlayHotkey = null;", clash, StringComparison.Ordinal) is var cleared && cleared > clash &&
                cleared < applied2.IndexOf("OverlayHotkeyBox.Text = _settings.OverlayHotkey?.ToString() ?? \"No key assigned\";", StringComparison.Ordinal) &&
                window.IndexOf("ShowStoredBookmarks(await _bookmarkStore.LoadAsync(_lifetime.Token));", StringComparison.Ordinal) is > 0 and var bookmarksLoaded &&
                bookmarksLoaded < window.IndexOf("ApplyOverlaySettings();", StringComparison.Ordinal),
            "in-game panel: after settings and bookmarks are loaded, a panel key that something else already uses is taken from the panel, not from the older use, and Settings says so");
        require(panel.Contains("if (!_overlayRunning || !_overlayOpen || IsActive || _shutdownStarted || !Dispatcher.CheckAccess()) return null;", StringComparison.Ordinal) &&
                panel.Contains("return question.Answer ?? question.Buttons[question.Cautious];", StringComparison.Ordinal) &&
                panel.Contains("else if (_overlayQuestions.Count > 0) { }", StringComparison.Ordinal) &&
                !panel.Contains("_bridge.SpawnItemAsync", StringComparison.Ordinal) && !panel.Contains("RunLua", StringComparison.Ordinal) &&
                !Regex.IsMatch(panel, @"Prepare\w+Async|Commit\w+Async|SetTokenAsync"),
            "in-game panel: a question goes into the game only while the panel is in use, an unanswered one counts as No, and the panel's own code changes nothing in the game");
        var shows = Regex.Matches(questions, @"public static MessageBoxResult Show\(").Count;
        require(shows == 10 && questions.Contains("internal static class MessageBox", StringComparison.Ordinal) &&
                questions.Contains("if (InGame?.Invoke(text, caption, buttons, usual) is { } answer) return answer;", StringComparison.Ordinal) &&
                questions.Contains("System.Windows.MessageBox.Show(owner, text, caption, buttons, image, usual)", StringComparison.Ordinal),
            "in-game panel: every message box of the companion passes one place, which falls back to the Windows message box");

        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var markup = XDocument.Load(Path.Combine(root, "src", "GrimDawnCompanion.App", "MainWindow.xaml"));
        XElement Named(string name) => markup.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == name);
        var pages = new[] { "CatalogPage", "NavigationPage", "LootAlarmPage", "UtilitiesPage", "CompatibilityPage", "SettingsPage" }.Select(Named).ToArray();
        // Property elements (Grid.RowDefinitions) and what they hold describe a control; they are not controls.
        // The MCP card is its own file and is put on the Settings page when the window loads: the panel walks it too.
        var mcpCard = XDocument.Load(Path.Combine(root, "src", "GrimDawnCompanion.App", "McpSettings.xaml")).Root!;
        var unknown = pages.SelectMany(page => page.DescendantsAndSelf()).Concat(mcpCard.DescendantsAndSelf())
            .Where(element => element.Name.Namespace == presentation && !element.Name.LocalName.Contains('.') &&
                !element.Ancestors().Any(ancestor => ancestor.Name.LocalName.Contains('.') && ancestor.Name.LocalName != "TabItem.Content"))
            .Select(element => element.Name.LocalName).Distinct()
            .Where(kind => !OverlayMirror.Handled.Contains(kind) && !OverlayMirror.Skipped.Contains(kind)).ToArray();
        require(unknown.Length == 0, "in-game panel: every kind of control the pages use is one the panel can show: " + string.Join(", ", unknown));
        foreach (var name in pages.Select(page => (string)page.Attribute(xaml + "Name")!))
            require(panel.Contains(name + ")", StringComparison.Ordinal) || panel.Contains(name + "),", StringComparison.Ordinal), "in-game panel: the page " + name + " is offered in the panel");
        var settings = Named("SettingsPage");
        require(Named("LiveNearbyGrid").Ancestors().Contains(Named("LiveNearbyTab")) &&
                panel.Contains("ReferenceEquals(element, LiveNearbyTab)", StringComparison.Ordinal),
            "in-game panel: the live list is available only in the desktop window");
        var boxName = Named("OverlayBox");
        require(boxName.Ancestors().Contains(settings) && (string?)boxName.Attribute("Click") == "OverlayChanged" && (string?)boxName.Attribute("IsChecked") == "True" &&
                (string?)Named("OverlayHotkeyBox").Attribute("PreviewKeyDown") == "CaptureOverlayHotkey" && (string?)Named("OverlayHotkeyBox").Attribute("IsReadOnly") == "True" &&
                (string?)Named("OverlayScaleSlider").Attribute("ValueChanged") == "OverlayScaleChanged" && (string?)Named("OverlayShowButton").Attribute("Click") == "ShowOverlayNow" &&
                Named("OverlayStatusText").Ancestors().Contains(settings) && Named("OverlayHotkeyNote").Ancestors().Contains(settings),
            "in-game panel: Settings has its switch, its key, its text size and its status");
        require((string?)Named("ChooseFolderButton").Attribute("Click") == "ChooseGameFolder" && (string?)Named("ViewLicenseButton").Attribute("Click") == "OpenLicenseNotice" &&
                (string?)Named("ThirdPartyNoticesButton").Attribute("Click") == "OpenLicenseNotice" &&
                panel.Contains("ReferenceEquals(element, ChooseFolderButton) || ReferenceEquals(element, ViewLicenseButton) ||", StringComparison.Ordinal),
            "in-game panel: the buttons that open a window on the desktop are named, and the panel does not offer them");
        require(mcpCard.Name.LocalName == "UserControl" && (string?)mcpCard.Attribute(xaml + "Class") == "GrimDawnCompanion.App.McpSettings" &&
                panel.Contains("ReferenceEquals(element, ThirdPartyNoticesButton) || InMcpCard(element);", StringComparison.Ordinal) &&
                panel.Contains("if (node is McpSettings) return true;", StringComparison.Ordinal),
            "in-game panel: the MCP card, which decides what an AI client may do, is shown in the panel and nothing on it can be used from there");
    }
}
