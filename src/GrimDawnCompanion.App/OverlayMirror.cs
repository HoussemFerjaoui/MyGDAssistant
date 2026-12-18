using GrimDawnCompanion.Core;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GrimDawnCompanion.App;

// Writes down what a part of the companion's window shows, for the in-game panel, and applies what the
// player did in the panel to the real controls.
//
// Nothing is decided here. A press in the panel raises the real button's Click, a tick sets the real box,
// a typed text goes into the real text box: the window's own code then runs exactly as if the player had
// used the window, with every check and every confirmation it has. The panel is only another way to reach
// the same controls, so it can never offer something the window does not.
//
// It reads the controls as they are at that moment (their texts, whether they are enabled, which row is
// selected), and never keeps any of it.
internal sealed class OverlayMirror
{
    // How many rows of a list are written at once; the panel asks for others as the player scrolls.
    public const int RowWindow = 80;
    public const int MaxListItems = 400;

    // Element kinds that are drawing only and have nothing to say in the panel.
    public static readonly IReadOnlySet<string> Skipped = new HashSet<string>(StringComparer.Ordinal)
        { "Image", "Viewbox", "Ellipse", "Path", "Canvas", "Rectangle" };
    // Element kinds this class writes down. MainWindow.xaml may use no other kind inside a page: a test checks it.
    public static readonly IReadOnlySet<string> Handled = new HashSet<string>(StringComparer.Ordinal)
        { "Grid", "StackPanel", "DockPanel", "WrapPanel", "Border", "ScrollViewer", "TabControl", "TabItem", "Expander",
          "TextBlock", "TextBox", "Button", "CheckBox", "ComboBox", "DataGrid", "Slider", "ProgressBar", "UserControl" };

    private readonly Dictionary<string, FrameworkElement> _elements = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _firstRows = new(StringComparer.Ordinal);
    private readonly List<int> _lists = [];
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Properties = new();
    private static readonly ConditionalWeakTable<object, string> RowKeys = new();
    private static long _rowKeys;

    public OverlayWriter Writer { get; private set; } = new();

    // What the window's styles look like, so that a heading, a faint text, a card and a main button can be told apart.
    public Style? CardStyle { get; set; }
    public Style? MainButtonStyle { get; set; }
    public Color? FaintColor { get; set; }
    public Color? AccentColor { get; set; }
    // Things that are used in the companion's own window only: a button that opens something on the desktop,
    // which nobody inside the game would see, or a part of the window that acts for the desktop alone. The
    // panel shows them greyed, says why, and never presses or changes them.
    public Func<FrameworkElement, bool> DesktopOnly { get; set; } = _ => false;
    public const string DesktopOnlyTip = "Done in MyGDAssistant's own window on the desktop, not here.";

    public void Begin()
    {
        _elements.Clear();
        _lists.Clear();
        Writer = new OverlayWriter();
    }

    // Each list gets an equal share of the page's height.
    public string End()
    {
        foreach (var list in _lists) Writer.Set(list, 5, OverlayWriter.Number(100 / Math.Max(1, _lists.Count)));
        return Writer.ToString();
    }

    public void Walk(FrameworkElement root, string id) => Walk(root, OverlayWriter.Id(id), false);

    private string Register(FrameworkElement element, string path)
    {
        var id = string.IsNullOrEmpty(element.Name) ? path : OverlayWriter.Id(element.Name);
        _elements[id] = element;
        return id;
    }

    private void Walk(DependencyObject? node, string path, bool inRow)
    {
        if (node is not FrameworkElement element || element.Visibility != Visibility.Visible) return;
        switch (element)
        {
            case TextBlock text: Text(text); break;
            case CheckBox box:
                Writer.Add('C', Register(box, path), OverlayWriter.Flag(Usable(box)), OverlayWriter.Flag(box.IsChecked == true),
                    OverlayText.Label(box.Content as string), Tip(box));
                break;
            case Button button: WriteButton(button, path); break;
            case ComboBox combo: Combo(combo, path); break;
            case TextBox edit: Edit(edit, path); break;
            case Slider slider:
                Writer.Add('S', Register(slider, path), OverlayWriter.Flag(Usable(slider)), Whole(slider.Minimum), Whole(slider.Maximum),
                    Whole(slider.IsSnapToTickEnabled && slider.TickFrequency >= 1 ? slider.TickFrequency : 1), Whole(slider.Value), Tip(slider));
                break;
            case ProgressBar bar:
                Writer.Add('P', Whole(bar.Maximum > bar.Minimum ? Math.Clamp((bar.Value - bar.Minimum) / (bar.Maximum - bar.Minimum), 0, 1) * 100 : 0));
                break;
            case DataGrid grid: WriteList(grid, path); break;
            case TabControl tabs: Tabs(tabs, path); break;
            case Expander expander:
            {
                var opened = Writer.Add('X', Register(expander, path), OverlayText.Label(expander.Header as string));
                Walk(expander.Content as DependencyObject, path + ".0", false);
                Close(opened, 'x');
                break;
            }
            case ScrollViewer scroll: Walk(scroll.Content as DependencyObject, path + ".0", inRow); break;
            case Viewbox or Image or Shape or Canvas: break;
            case Border border:
                if (CardStyle is not null && ReferenceEquals(border.Style, CardStyle))
                {
                    var opened = Writer.Add('{', path);
                    Walk(border.Child, path + ".0", false);
                    Close(opened, '}');
                }
                else Walk(border.Child, path + ".0", inRow);
                break;
            case Grid grid: Cells(grid, path, inRow); break;
            case StackPanel stack:
                if (stack.Orientation == Orientation.Horizontal) Children(stack.Children.OfType<UIElement>().Select((child, index) => (child, index)), path, '[', ']', true);
                else Children(stack.Children.OfType<UIElement>().Select((child, index) => (child, index)), path, inRow ? '(' : '\0', ')', false);
                break;
            case WrapPanel wrap: Children(wrap.Children.OfType<UIElement>().Select((child, index) => (child, index)), path, '<', '>', true); break;
            case DockPanel dock: Docked(dock, path, inRow); break;
            case Panel panel: Children(panel.Children.OfType<UIElement>().Select((child, index) => (child, index)), path, inRow ? '(' : '\0', ')', false); break;
            case Decorator decorator: Walk(decorator.Child, path + ".0", inRow); break;
            case ContentControl content:
                if (content.Content is string words) { if (OverlayText.Clean(words) is { Length: > 0 } clean) Writer.Add('T', "0", clean); }
                else Walk(content.Content as DependencyObject, path + ".0", inRow);
                break;
        }
    }

    // Writes the children between an opening and a closing record; when nothing was written, neither is kept.
    private void Children(IEnumerable<(UIElement Child, int Index)> children, string path, char open, char close, bool row)
    {
        var opened = open == '\0' ? -1 : Writer.Add(open);
        foreach (var (child, index) in children) Walk(child, path + "." + OverlayWriter.Number(index), row);
        if (opened >= 0) Close(opened, close);
    }

    private void Close(int opened, char close)
    {
        if (Writer.Count == opened + 1) Writer.RemoveFrom(opened);
        else Writer.Add(close);
    }

    private static string Whole(double value) => OverlayWriter.Number((long)Math.Round(double.IsFinite(value) ? Math.Clamp(value, -1e15, 1e15) : 0));
    // Whether the panel may use the thing: it is switched on in the window and not for the desktop only.
    private bool Usable(FrameworkElement element) => element.IsEnabled && !DesktopOnly(element);
    private string Tip(FrameworkElement element) => DesktopOnly(element) ? DesktopOnlyTip : OverlayText.Clean(element.ToolTip as string);

    private void Text(TextBlock text)
    {
        var words = OverlayText.Clean(text.Text);
        if (words.Length == 0) return;
        var color = (text.Foreground as SolidColorBrush)?.Color;
        var style = text.FontSize >= 18 ? 1 : color is not null && color == FaintColor ? 3 : color is not null && color == AccentColor ? 2 : 0;
        Writer.Add('T', OverlayWriter.Number(style), words);
    }

    private void WriteButton(Button button, string path)
    {
        var label = OverlayText.Label(button.Content as string);
        if (label.Length == 0) label = OverlayText.Label(AutomationProperties.GetName(button));
        if (label.Length == 0) return;
        Writer.Add('B', Register(button, path), OverlayWriter.Flag(Usable(button)),
            MainButtonStyle is not null && ReferenceEquals(button.Style, MainButtonStyle) ? "1" : "0", label, Tip(button));
    }

    private void Edit(TextBox edit, string path)
    {
        // A box the player cannot type in only shows something. Boxes that wait for a key press (the hotkey
        // boxes) are of this kind: a hotkey is chosen in the companion's own window.
        if (edit.IsReadOnly) { if (OverlayText.Clean(edit.Text) is { Length: > 0 } shown) Writer.Add('T', "0", shown); return; }
        var hint = Tip(edit);
        if (hint.Length == 0) hint = OverlayText.Label(AutomationProperties.GetName(edit));
        Writer.Add('E', Register(edit, path), OverlayWriter.Flag(Usable(edit)), OverlayWriter.Number(Math.Clamp(edit.MaxLength, 0, 250)),
            OverlayText.Label(edit.Text), hint);
    }

    private void Combo(ComboBox combo, string path)
    {
        var fields = new List<string> { Register(combo, path), OverlayWriter.Flag(Usable(combo)), "", Tip(combo) };
        var count = Math.Min(combo.Items.Count, MaxListItems);
        for (var index = 0; index < count; index++) fields.Add(ItemLabel(combo, index));
        fields[2] = OverlayWriter.Number(combo.SelectedIndex >= 0 && combo.SelectedIndex < count ? combo.SelectedIndex : -1);
        Writer.Add('O', fields.ToArray());
    }

    // What a drop-down list shows for one of its items.
    private static string ItemLabel(ComboBox combo, int index)
    {
        var item = combo.Items[index];
        var textPath = TextSearch.GetTextPath(combo);
        return OverlayText.Label(item as string ?? Value(item, "Display")?.ToString() ??
            (string.IsNullOrEmpty(textPath) ? null : Value(item, textPath)?.ToString()) ?? item?.ToString());
    }

    private static List<DataGridColumn> ShownColumns(DataGrid grid) =>
        grid.Columns.Where(column => column.Visibility == Visibility.Visible).Take(16).ToList();

    private void WriteList(DataGrid grid, string path)
    {
        var id = Register(grid, path);
        var columns = ShownColumns(grid);
        if (columns.Count == 0) return;
        var total = grid.Items.Count;
        var rows = Math.Min(total, RowWindow);
        var first = Math.Clamp(_firstRows.GetValueOrDefault(id), 0, total - rows);
        var chosen = grid.SelectedIndex >= 0 && grid.SelectedIndex < total;
        var fields = new List<string>(9 + columns.Count * 2 + rows * (columns.Count + 1))
        {
            id, OverlayWriter.Flag(Usable(grid)), OverlayWriter.Number(total),
            OverlayWriter.Number(chosen ? grid.SelectedIndex : -1),
            OverlayWriter.Number(first), "100", OverlayWriter.Number(columns.Count), OverlayWriter.Number(rows),
            // Which row is selected and what it shows, also when it is not among the rows written: see OverlayWriter.Selections.
            OverlayWriter.Number(chosen ? OverlayWriter.Mark(Row(grid.Items[grid.SelectedIndex], columns)) : 0)
        };
        foreach (var column in columns)
        {
            fields.Add(OverlayText.Label(column.Header?.ToString()));
            // A column that shares the free width weighs 100 for each share; one of a fixed width, its pixels.
            fields.Add(Whole(Math.Clamp(column.Width.IsStar ? column.Width.Value * 100 : column.Width.IsAbsolute ? column.Width.Value * 0.6 : 80, 20, 600)));
        }
        for (var row = first; row < first + rows; row++) fields.AddRange(Row(grid.Items[row], columns));
        _lists.Add(Writer.Add('G', fields.ToArray()));
    }

    // A row as the panel gets it and as it is marked: its key, then its cells.
    private static IEnumerable<string> Row(object? item, List<DataGridColumn> columns) =>
        columns.Select(column => Cell(item, column)).Prepend(RowKey(item));

    // What tells a row from another one that shows the same texts. Two bookmarks saved in the same minute
    // under the same name look alike, and a choice or a press meant for one must never reach the other.
    // It is the item's own Id when it has one, which also holds when the list is read again from disk;
    // else a number given to the object the first time it is written. The panel never shows it.
    private static string RowKey(object? item)
    {
        if (item is null or string || item.GetType().IsValueType) return "";
        if (Value(item, "Id") is { } id && OverlayText.Label(id.ToString()) is { Length: > 0 and <= 64 } own) return own;
        return RowKeys.GetValue(item, _ => "#" + OverlayWriter.Number(Interlocked.Increment(ref _rowKeys)));
    }

    private static string Cell(object? item, DataGridColumn column)
    {
        if (item is null || column is not DataGridBoundColumn { Binding: Binding { Path.Path: { Length: > 0 } path } binding }) return "";
        var value = Value(item, path);
        if (value is null) return "";
        if (column is DataGridCheckBoxColumn) return value is true ? "Yes" : "";
        var format = binding.StringFormat;
        try
        {
            return OverlayText.Label(string.IsNullOrEmpty(format) ? Convert.ToString(value, CultureInfo.CurrentCulture)
                : string.Format(CultureInfo.CurrentCulture, format.Contains('{') ? format : "{0:" + format + "}", value));
        }
        catch (FormatException) { return OverlayText.Label(value.ToString()); }
    }

    // A property of an object, by name; "A.B" reads B of A.
    private static object? Value(object? item, string path)
    {
        foreach (var name in path.Split('.'))
        {
            if (item is null) return null;
            var property = Properties.GetOrAdd((item.GetType(), name), key => key.Item1.GetProperty(key.Item2, BindingFlags.Public | BindingFlags.Instance));
            if (property is null || property.GetIndexParameters().Length != 0) return null;
            try { item = property.GetValue(item); }
            catch (TargetInvocationException) { return null; }
        }
        return item;
    }

    private void Tabs(TabControl tabs, string path)
    {
        var items = tabs.Items.OfType<TabItem>().Where(item => item.Visibility == Visibility.Visible).ToList();
        if (items.Count == 0) return;
        var selected = Math.Max(0, items.IndexOf(tabs.SelectedItem as TabItem ?? items[0]));
        var fields = new List<string> { Register(tabs, path), OverlayWriter.Number(selected) };
        fields.AddRange(items.Select(item => OverlayText.Label(item.Header as string) is { Length: > 0 } label ? label : "Tab"));
        Writer.Add('A', fields.ToArray());
        // The panel can redisplay its last model after reopening. Never cache time-sensitive desktop rows there.
        if (DesktopOnly(items[selected])) Writer.Add('T', "0", DesktopOnlyTip);
        else Walk(items[selected].Content as DependencyObject, path + "." + OverlayWriter.Number(tabs.Items.IndexOf(items[selected])), false);
        Writer.Add('a');
    }

    // A grid's cells. With one column in use its children simply follow each other. Otherwise the columns
    // stand side by side; a grid that has several rows and no cell reaching over more than one row is
    // written row by row, so that what was side by side stays side by side.
    private void Cells(Grid grid, string path, bool inRow)
    {
        var children = grid.Children.OfType<FrameworkElement>().Select((child, index) => (Child: child, Index: index))
            .Where(entry => entry.Child.Visibility == Visibility.Visible).ToList();
        var columns = children.Select(entry => Grid.GetColumn(entry.Child)).Distinct().OrderBy(column => column).ToList();
        if (columns.Count <= 1)
        {
            Children(children.OrderBy(entry => Grid.GetRow(entry.Child)).Select(entry => ((UIElement)entry.Child, entry.Index)), path, inRow ? '(' : '\0', ')', false);
            return;
        }
        var rows = children.Select(entry => Grid.GetRow(entry.Child)).Distinct().OrderBy(row => row).ToList();
        if (rows.Count == 1 || children.Any(entry => Grid.GetRowSpan(entry.Child) > 1))
        {
            Columns(grid, path, columns, children);
            return;
        }
        foreach (var row in rows)
        {
            var inThisRow = children.Where(entry => Grid.GetRow(entry.Child) == row).ToList();
            var used = inThisRow.Select(entry => Grid.GetColumn(entry.Child)).Distinct().OrderBy(column => column).ToList();
            if (used.Count == 1) foreach (var (child, index) in inThisRow) Walk(child, path + "." + OverlayWriter.Number(index), false);
            else Columns(grid, path + ".r" + OverlayWriter.Number(row), used, inThisRow);
        }
    }

    private void Columns(Grid grid, string id, List<int> columns, List<(FrameworkElement Child, int Index)> children)
    {
        columns = columns.Take(8).ToList();
        // As wide as the window shows them, when it has been laid out; otherwise as its markup says.
        var actual = columns.All(column => column < grid.ColumnDefinitions.Count && grid.ColumnDefinitions[column].ActualWidth > 1);
        var fields = new List<string> { id };
        foreach (var column in columns)
        {
            var definition = column < grid.ColumnDefinitions.Count ? grid.ColumnDefinitions[column] : null;
            var weight = definition is null ? 100 : actual ? definition.ActualWidth / 4
                : definition.Width.IsStar ? definition.Width.Value * 100 : definition.Width.IsAbsolute ? definition.Width.Value / 7 : 25;
            fields.Add(Whole(Math.Clamp(weight, 5, 1000)));
        }
        var opened = Writer.Add('N', fields.ToArray());
        var first = true;
        foreach (var column in columns)
        {
            if (!first) Writer.Add('|');
            first = false;
            foreach (var (child, index) in children.Where(entry => Grid.GetColumn(entry.Child) == column).OrderBy(entry => Grid.GetRow(entry.Child)))
                Walk(child, id + "." + OverlayWriter.Number(index), false);
        }
        Writer.Add('n');
        // Columns with nothing in them are not kept.
        if (Enumerable.Range(opened + 1, Writer.Count - opened - 2).All(record => Writer.Kind(record) == '|')) Writer.RemoveFrom(opened);
    }

    // A dock panel puts its children against its edges and gives the last one the room that is left. With
    // only small things in it, it is a row: left ones, the one that fills, right ones. Otherwise its
    // children follow each other, the filling one first.
    private void Docked(DockPanel dock, string path, bool inRow)
    {
        var children = dock.Children.OfType<UIElement>().Select((child, index) => (Child: child, Index: index)).ToList();
        if (children.Count == 0) return;
        var fill = dock.LastChildFill ? children[^1] : default;
        var docked = dock.LastChildFill ? children.Take(children.Count - 1).ToList() : children;
        static bool Small(UIElement element) => element is TextBlock or TextBox or Button or CheckBox or ComboBox or Slider or Shape or Image or Viewbox;
        var row = children.All(entry => Small(entry.Child)) && docked.All(entry => DockPanel.GetDock(entry.Child) is Dock.Left or Dock.Right);
        var ordered = new List<(UIElement Child, int Index)>();
        if (row)
        {
            ordered.AddRange(docked.Where(entry => DockPanel.GetDock(entry.Child) == Dock.Left));
            if (fill.Child is not null) ordered.Add(fill);
            ordered.AddRange(docked.Where(entry => DockPanel.GetDock(entry.Child) == Dock.Right));
            Children(ordered, path, '[', ']', true);
            return;
        }
        if (fill.Child is not null) ordered.Add(fill);
        ordered.AddRange(docked);
        Children(ordered, path, inRow ? '(' : '\0', ')', false);
    }

    // Rows the panel shows of a list, as it last asked. Other ids and other actions change the controls.
    // Returns false when the thing is no longer on the page.
    public bool Apply(OverlayEvent action)
    {
        if (!_elements.TryGetValue(action.Id, out var element)) return false;
        if (action.Action == 'v')
        {
            if (element is DataGrid && int.TryParse(action.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var first)) _firstRows[action.Id] = first;
            return true;
        }
        // It may have been switched off, or its page hidden, since the panel drew it. And what is for the
        // desktop only is never used from the panel, whatever the panel sent.
        if (!element.IsEnabled || !Shown(element) || DesktopOnly(element)) return true;
        switch (action.Action, element)
        {
            case ('c', Button button):
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
                break;
            case ('k', CheckBox box) when action.Value is "0" or "1":
                // As a click does it: the box changes first, then Click is raised.
                if ((box.IsChecked == true) == (action.Value == "1")) break;
                box.SetCurrentValue(ToggleButton.IsCheckedProperty, action.Value == "1");
                box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, box));
                break;
            case ('t', TextBox edit) when !edit.IsReadOnly:
                edit.SetCurrentValue(TextBox.TextProperty, edit.MaxLength > 0 && action.Value.Length > edit.MaxLength ? action.Value[..edit.MaxLength] : action.Value);
                break;
            // A chosen item or row counts only if it is still the one the player saw: the list may have
            // changed between the picture they clicked on and now. For a row that means the same key and
            // the same texts.
            case ('o', ComboBox combo) when Chosen(action.Value, Math.Min(combo.Items.Count, MaxListItems)) is var (item, mark) &&
                mark == OverlayWriter.Mark(ItemLabel(combo, item)):
                combo.SetCurrentValue(Selector.SelectedIndexProperty, item);
                break;
            case ('s', Slider slider) when double.TryParse(action.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value):
                slider.SetCurrentValue(RangeBase.ValueProperty, Math.Clamp(value, slider.Minimum, slider.Maximum));
                break;
            case ('g', DataGrid grid) when Chosen(action.Value, grid.Items.Count) is var (row, mark) &&
                mark == OverlayWriter.Mark(Row(grid.Items[row], ShownColumns(grid))):
                grid.SetCurrentValue(Selector.SelectedIndexProperty, row);
                break;
            case ('a', TabControl tabs):
            {
                var items = tabs.Items.OfType<TabItem>().Where(item => item.Visibility == Visibility.Visible).ToList();
                if (Position(action.Value, items.Count) is { } tab && items[tab].IsEnabled) tabs.SetCurrentValue(Selector.SelectedItemProperty, items[tab]);
                break;
            }
        }
        return true;
    }

    // Whether nothing above the thing is hidden. Not UIElement.IsVisible: the companion's window is usually
    // minimised or behind the game while the panel is in use.
    private static bool Shown(DependencyObject? node)
    {
        for (; node is not null; node = LogicalTreeHelper.GetParent(node) ?? (node is Visual ? VisualTreeHelper.GetParent(node) : null))
            if (node is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    // "<number>:<mark>" of a chosen item or row.
    private static (int Index, uint Mark)? Chosen(string text, int count)
    {
        var colon = text.IndexOf(':');
        return colon > 0 && Position(text[..colon], count) is { } index &&
            uint.TryParse(text.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var mark) ? (index, mark) : null;
    }

    private static int? Position(string text, int count) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index >= 0 && index < count ? index : null;
}
