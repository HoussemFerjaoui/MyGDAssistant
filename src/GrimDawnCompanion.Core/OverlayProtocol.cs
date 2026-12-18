using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace GrimDawnCompanion.Core;

// The in-game panel shows the companion's own window inside Grim Dawn. The companion writes down what its
// window shows as a description: a list of records, one per text, button, box, list or tab. The bridge
// draws the description and reports what the player did with it. The format is defined in the bridge's
// OverlayModel.h; this file writes it and reads the answers.
public static class OverlayText
{
    // The panel's built-in font has the Latin letters only. Other characters the window uses are replaced by
    // their nearest plain form; anything else is left out.
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var clean = new StringBuilder(text.Length);
        foreach (var c in text.Replace("\r\n", "\n"))
        {
            switch (c)
            {
                case '\n': clean.Append('\n'); break;
                case '\t': clean.Append(' '); break;
                case '•': case '·': case '–': case '—': case '−': clean.Append('-'); break;
                case '‘': case '’': clean.Append('\''); break;
                case '“': case '”': clean.Append('"'); break;
                case '…': clean.Append("..."); break;
                case '×': clean.Append('x'); break;
                case ' ': clean.Append(' '); break;
                default:
                    if (c >= ' ' && c <= '~' || c >= '¡' && c <= 'ÿ') clean.Append(c);
                    break;
            }
        }
        return clean.ToString().Trim(' ');
    }

    // A label: one line, with the spaces a removed symbol left behind collapsed.
    public static string Label(string? text) =>
        string.Join(' ', Clean(text).Replace('\n', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

// Tells the local MCP server, which is another process, whether the panel or one of its questions is on
// the game's screen and can be pressed. The server clicks at a pixel its client chose in the game's window,
// and nothing there tells a client's click from the player's. So while something of Companion's can be
// pressed, the server points at nothing and clicks nothing; the player's own use of the panel is untouched.
//
// The companion that is connected to the game publishes eight bytes under a name made of the game's process
// number. It says "can be pressed" before it sends the description that makes anything pressable (a panel
// that was just opened, and a question, take presses only after such a description), and "cannot" only
// after the bridge has confirmed that the panel is closed and holds no question. So the server never reads
// "cannot" while something can be pressed. With no companion connected nothing is published, and nothing of
// Companion's is on the screen either: the bridge clears the panel when its companion goes.
public sealed class OverlayGate : IDisposable
{
    // Published: a companion is connected to that game. Blocked: something of it can be pressed, or what
    // is published cannot be read. Showings: goes up each time something becomes pressable, so that a
    // server that looked before can tell that the panel was shown in between, also if it is hidden again.
    public readonly record struct State(bool Published, bool Blocked, int Showings);

    private const int Size = 8, Signature = 0x47440200;
    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private bool _pressable;
    private int _showings;

    private OverlayGate(MemoryMappedFile file)
    {
        _file = file;
        _view = file.CreateViewAccessor(0, Size, MemoryMappedFileAccess.ReadWrite);
        // Starts from the clock, so that a later companion never repeats the numbers of an earlier one.
        _showings = (int)(Environment.TickCount64 / 1000 & 0x3FFFFFFF);
        _view.Write(4, _showings);
        _view.Write(0, Signature);
    }

    private static string Name(int gameProcessId) => @"Local\MyGDAssistant.Panel.1." + gameProcessId.ToString(CultureInfo.InvariantCulture);

    // Throws when nothing can be published. The panel is then not offered at all.
    public static OverlayGate Publish(int gameProcessId)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        return new(MemoryMappedFile.CreateOrOpen(Name(gameProcessId), Size));
    }

    public void Set(bool pressable)
    {
        if (pressable == _pressable) return;
        _pressable = pressable;
        // The count first: a reader that sees the old flag with the new count refuses as well.
        if (pressable) _view.Write(4, ++_showings);
        _view.Write(0, Signature | (pressable ? 1 : 0));
    }

    public static State Read(int gameProcessId)
    {
        if (!OperatingSystem.IsWindows()) return default;
        try
        {
            using var file = MemoryMappedFile.OpenExisting(Name(gameProcessId), MemoryMappedFileRights.Read);
            using var view = file.CreateViewAccessor(0, Size, MemoryMappedFileAccess.Read);
            int flags = view.ReadInt32(0), showings = view.ReadInt32(4);
            // Something else under this name, or a companion that writes another form, counts as blocked.
            return new(true, (flags & ~1) != Signature || (flags & 1) != 0, showings);
        }
        catch (FileNotFoundException) { return default; }
        catch (Exception) { return new(true, true, 0); }
    }

    public void Dispose()
    {
        _view.Dispose();
        _file.Dispose();
    }
}

public static class OverlayKeys
{
    // What already uses the key the panel would get, whatever keys are held with it: the Movement Speed
    // hotkey, or a bookmark's. Nothing when the key is free. The panel's key answers whatever else is
    // held, so only the key itself counts.
    public static string? TakenBy(AssistHotkey? panel, AssistHotkey? speed, IEnumerable<(string Name, int? Key)> bookmarks)
    {
        if (panel is null) return null;
        if (speed?.Key == panel.Key) return "the Movement Speed hotkey";
        foreach (var (name, key) in bookmarks) if (key == panel.Key) return $"the bookmark “{name}”";
        return null;
    }
}

public sealed class OverlayWriter
{
    public const char FieldSeparator = '\u001F';
    public const char RecordSeparator = '\u001E';
    private readonly List<string[]> _records = [];

    public int Count => _records.Count;

    // Adds a record and returns its place, so that a field can still be set later.
    public int Add(char kind, params string[] fields)
    {
        var record = new string[fields.Length + 1];
        record[0] = kind.ToString();
        fields.CopyTo(record, 1);
        _records.Add(record);
        return _records.Count - 1;
    }

    public void Set(int record, int field, string value) => _records[record][field + 1] = value;
    public char Kind(int record) => _records[record][0][0];
    public void RemoveFrom(int record) => _records.RemoveRange(record, _records.Count - record);

    public static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    // A short check value of a text (32-bit FNV-1a over its UTF-8 bytes), the same the bridge computes.
    // The panel sends a chosen row or list item as its number and the mark of what it showed, and the
    // choice counts only if that is still what is there.
    public static uint Mark(string text)
    {
        var mark = 2166136261u;
        foreach (var value in Encoding.UTF8.GetBytes(text)) mark = unchecked((mark ^ value) * 16777619u);
        return mark;
    }

    // The mark of a row: its key and its cells, with the field separator between them.
    public static uint Mark(IEnumerable<string> cells) => Mark(string.Join(FieldSeparator, cells));

    // The mark of what the player has set in this description: every list's selected row, every drop-down
    // list's item, every tick box, every tab strip, every text box and every slider, in order. The panel
    // sends the same mark with a press, computed from the picture the player pressed on, and the press
    // counts only if the two agree. So a press on a picture that is out of date can never act on another
    // row, or with another quantity, than the one shown. Texts that change by themselves are not part of it.
    public uint Selections()
    {
        var all = new StringBuilder();
        foreach (var record in _records)
        {
            string value;
            switch (record[0])
            {
                case "G": value = record[9]; break;
                case "C": value = record[3]; break;
                case "A": value = record[2]; break;
                case "E": value = record[4]; break;
                case "S": value = record[6]; break;
                case "O":
                    value = int.TryParse(record[3], NumberStyles.None, CultureInfo.InvariantCulture, out var selected) && selected + 5 < record.Length
                        ? Number(Mark(record[selected + 5])) : "0";
                    break;
                default: continue;
            }
            all.Append(record[1]).Append('=').Append(value).Append(';');
        }
        return Mark(all.ToString());
    }
    public static string Flag(bool value) => value ? "1" : "0";

    // An id names a thing on screen and comes back with the player's action: plain characters only.
    public static string Id(string text)
    {
        var id = new StringBuilder(text.Length);
        foreach (var c in text)
            id.Append(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or '-' ? c : '_');
        return id.Length == 0 ? "_" : id.Length > 120 ? id.ToString(0, 120) : id.ToString();
    }

    // Inside a field a line break is written "\n" and a backslash "\\"; no other control character may appear.
    public static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            if (c == '\\') escaped.Append("\\\\");
            else if (c == '\n') escaped.Append("\\n");
            else if (c >= ' ') escaped.Append(c);
        }
        return escaped.ToString();
    }

    public override string ToString()
    {
        var text = new StringBuilder();
        foreach (var record in _records)
        {
            text.Append(record[0]);
            for (var field = 1; field < record.Length; field++) text.Append(FieldSeparator).Append(Escape(record[field]));
            text.Append(RecordSeparator);
        }
        return text.ToString();
    }

    // A description is sent in pieces, because one command of the bridge is short. A piece never ends
    // inside a character.
    public static IEnumerable<string> Pieces(string description, int maximumBytes = 3000)
    {
        var start = 0;
        while (start < description.Length)
        {
            int length = 0, bytes = 0;
            while (start + length < description.Length)
            {
                var pair = char.IsHighSurrogate(description[start + length]) && start + length + 1 < description.Length;
                var size = Encoding.UTF8.GetByteCount(description.AsSpan(start + length, pair ? 2 : 1));
                if (bytes + size > maximumBytes && length > 0) break;
                bytes += size;
                length += pair ? 2 : 1;
            }
            yield return description.Substring(start, length);
            start += length;
        }
    }
}

// What the player did in the panel: which thing, what kind of action, and its value.
//   c  a button was pressed          k  a box was ticked (1) or unticked (0)   t  a text was edited
//   o  an item of a list was chosen  s  a slider was moved                      g  a row was chosen
//      (o and g carry "<number>:<mark of what it showed>")
//   a  a tab was chosen              d  a question was answered                 v  rows from this one are on screen
public sealed record OverlayEvent(ulong Number, string Id, char Action, string Value);

// The answer to "what happened after action number N": "OK UI <state> <last> <lost> <opening>", then per
// action a tab and "<id><FS><action><FS><value>". <state> is 1 while the panel is open, plus 2 while it has
// the keyboard (the player types in one of its boxes, or a question is open). <last> is the number to ask
// after next time. <opening> counts how often the panel was opened: a panel that was just opened lets
// nothing be pressed until it gets a description written for that opening.
public sealed record OverlayPoll(bool Open, bool Typing, ulong Last, ulong Lost, ulong Opening, IReadOnlyList<OverlayEvent> Events)
{
    public static string Command(ulong after) => "UI\tPOLL\t" + after.ToString(CultureInfo.InvariantCulture);

    public static OverlayPoll Parse(string response)
    {
        var parts = response.Split('\t');
        var header = parts[0].Split(' ');
        if (header.Length == 6 && header[0] == "OK" && header[1] == "UI" && header[2] is "0" or "1" or "2" or "3" &&
            LootPoll.Number(header[3], out var last) && LootPoll.Number(header[4], out var lost) && LootPoll.Number(header[5], out var opening) &&
            (ulong)(parts.Length - 1) <= last)
        {
            var events = new List<OverlayEvent>(parts.Length - 1);
            for (var index = 1; index < parts.Length; index++)
            {
                var fields = parts[index].Split(OverlayWriter.FieldSeparator);
                if (fields.Length != 3 || fields[0].Length == 0 || fields[1].Length != 1) throw new InvalidOperationException("Invalid panel answer.");
                events.Add(new(last - (ulong)(parts.Length - 1 - index), fields[0], fields[1][0], fields[2]));
            }
            return new(header[2] is "1" or "3", header[2] is "2" or "3", last, lost, opening, events);
        }
        throw new InvalidOperationException(response.StartsWith("ERROR", StringComparison.Ordinal) ? response : "Invalid panel answer.");
    }
}

// "OK UI_STATUS <state> <open> <frames> <width> <height> <listening>". State 0: the game has not shown a
// frame through Direct3D 11 yet; 1: it has, and the panel is hidden; 2: the panel is being drawn; 3: drawing
// could not be set up. Listening: whether the bridge hears the keys of the game's window, the panel's key among them.
public sealed record OverlayStatus(int State, bool Open, ulong Frames, int Width, int Height, bool Listening)
{
    // The 2 came with the second form of the commands (openings, row keys): an older bridge that is still
    // loaded in the game is then simply "not available", and the window says to restart the game.
    public const string Capability = "OVERLAY2";
    public const string StatusCommand = "UI\tSTATUS";

    public static OverlayStatus Parse(string response)
    {
        var parts = response.Split(' ');
        if (parts.Length == 8 && parts[0] == "OK" && parts[1] == "UI_STATUS" && parts[2] is "0" or "1" or "2" or "3" && parts[3] is "0" or "1" &&
            LootPoll.Number(parts[4], out var frames) && LootPoll.Number(parts[5], out var width) && LootPoll.Number(parts[6], out var height) &&
            width <= 100000 && height <= 100000 && parts[7] is "0" or "1")
            return new(parts[2][0] - '0', parts[3] == "1", frames, (int)width, (int)height, parts[7] == "1");
        throw new InvalidOperationException(response.StartsWith("ERROR", StringComparison.Ordinal) ? response : "Invalid panel status.");
    }
}

public sealed partial class GameBridgeClient
{
    // Announced only by a bridge that found the code it expects in the game's Direct3D 11 and input modules.
    public bool SupportsOverlay => Capabilities.Contains(OverlayStatus.Capability);

    private async Task SendOverlayCommandAsync(string command, CancellationToken cancellationToken)
    {
        if (!IsConnected || !SupportsOverlay) throw new InvalidOperationException("The in-game panel is not available on this connection.");
        var response = await SendAsync(command, cancellationToken);
        if (response != "OK UI") throw new InvalidOperationException(response);
    }

    // Replaces what the panel shows. `handled`: the number of the last action of the player that had been
    // applied when the description was written. `opening`: the opening of the panel it was written for, as
    // the last poll gave it.
    public async Task SetOverlayAsync(string description, ulong handled, ulong opening, CancellationToken cancellationToken = default)
    {
        await SendOverlayCommandAsync("UI\tBEGIN", cancellationToken);
        foreach (var piece in OverlayWriter.Pieces(description)) await SendOverlayCommandAsync("UI\tADD\t" + piece, cancellationToken);
        await SendOverlayCommandAsync(FormattableString.Invariant($"UI\tCOMMIT\t{handled}\t{opening}"), cancellationToken);
    }

    public async Task<OverlayPoll> PollOverlayAsync(ulong after, CancellationToken cancellationToken = default)
    {
        if (!IsConnected || !SupportsOverlay) throw new InvalidOperationException("The in-game panel is not available on this connection.");
        return OverlayPoll.Parse(await SendAsync(OverlayPoll.Command(after), cancellationToken));
    }

    public async Task<OverlayStatus> GetOverlayStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConnected || !SupportsOverlay) throw new InvalidOperationException("The in-game panel is not available on this connection.");
        return OverlayStatus.Parse(await SendAsync(OverlayStatus.StatusCommand, cancellationToken));
    }

    public Task ShowOverlayAsync(bool show, CancellationToken cancellationToken = default) =>
        SendOverlayCommandAsync(show ? "UI\tSHOW\t1" : "UI\tSHOW\t0", cancellationToken);

    // The key that shows and hides the panel inside the game; none switches the key off.
    public Task SetOverlayKeyAsync(AssistHotkey? key, CancellationToken cancellationToken = default) =>
        SendOverlayCommandAsync(FormattableString.Invariant($"UI\tKEY\t{key?.Key ?? 0}\t{key?.Modifiers ?? 0}"), cancellationToken);

    public Task SetOverlayScaleAsync(int percent, CancellationToken cancellationToken = default) =>
        SendOverlayCommandAsync(FormattableString.Invariant($"UI\tSCALE\t{Math.Clamp(percent, 50, 300)}"), cancellationToken);
}
