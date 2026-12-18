using System.Text.Json;

namespace GrimDawnCompanion.Core;

/// <summary>One local STDIO connection, pinned to one save. No UI or game bridge.</summary>
public sealed class McpReader
{
    private readonly string? _character;
    private readonly string _notesFile;
    private readonly Func<IEnumerable<string>> _discover;
    private readonly Func<McpItem,string> _label;
    private readonly object _gate = new();
    private string? _path, _id;
    private DateTime _lastRead;
    private McpSnapshot? _baseline;
    private DateTimeOffset _firstAt;
    private readonly McpDecisions? _decisions;
    private readonly McpControl? _live;

    public McpReader(string? character, McpControl? live = null, bool notes = false) : this(character, McpSave.Discover,
        Path.Combine(CompanionDataPaths.DirectoryPath, "advisor.sqlite3"), new McpLabels().Describe, live,
        notes ? new McpDecisions(Path.Combine(CompanionDataPaths.DirectoryPath, "McpNotes")) : null) { }

    public McpReader(string? character, Func<IEnumerable<string>> discover, string notesFile,
        Func<McpItem,string> label, McpControl? live = null, McpDecisions? decisions = null)
    {
        _character = character;
        _discover = discover;
        _notesFile = notesFile;
        _label = label;
        _decisions = decisions;
        _live = live;
    }

    // Keep STDIO responsive to cancellation even while loading a large catalog.
    public Task<McpReply> CallAsync(string name, string args, CancellationToken token) =>
        Task.Run(() => Read(name, args, token), token);

    private McpReply Read(string name, string args, CancellationToken token)
    {
        if (!McpServer.ValidArguments(name, args)) return new("Unsupported request.", true);
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            using var parsed = JsonDocument.Parse(args);
            var arg = parsed.RootElement;
            int offset = arg.TryGetProperty("offset", out var page) ? page.GetInt32() : 0;
            if (name == "find_quest") return McpNavigation.Search(arg.GetProperty("query").GetString()!,offset);
            if (name == "capture_game") return _live?.Capture(token) ?? new("Game capture is disabled.",true);
            const string changed = "The selected save changed. Restart the MCP server to switch characters.";
            // The command-line selector is a name, never a client-supplied path.
            var choices = _discover().Where(path => _character == null ||
                    string.Equals(new FileInfo(path).Directory?.Name.TrimStart('_'), _character,
                        StringComparison.OrdinalIgnoreCase))
                .Select(path => new FileInfo(path)).Where(f => f.Exists && !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .OrderByDescending(f => f.LastWriteTimeUtc).Take(2).ToArray();
            if (choices.Length == 0) return new("No matching local or Steam character save found.", true);
            var file = choices[0];
            var stamp = file.LastWriteTimeUtc;
            if (choices.Length > 1 && (_character != null || choices[1].LastWriteTimeUtc == stamp))
                return new("Multiple matching saves. Use --character followed by a unique character name.", true);
            if (_path != null && (!string.Equals(file.FullName, _path, StringComparison.OrdinalIgnoreCase)
                                  || stamp < _lastRead)) return new(changed, true);
            McpSnapshot save;
            try { save = McpSave.Read(file.FullName); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return new("Cannot read a complete supported character save. Retry after the next save.", true);
            }
            if ((_id != null && _id != save.Id) || (_character != null &&
                !string.Equals(_character, save.Name, StringComparison.OrdinalIgnoreCase))) return new(changed, true);

            token.ThrowIfCancellationRequested();
            file.Refresh();
            if (!file.Exists || file.LastWriteTimeUtc != stamp) return new("Save changed during this request. Retry.", true);
            _path = file.FullName;
            _id = save.Id;
            _lastRead = stamp;
            if (_baseline == null) { _baseline = save; _firstAt = stamp; }
            switch (name)
            {
                case "get_changes": return McpProgress.Compare(_baseline, _firstAt, save, stamp, _label);
                case "inspect_items": return McpGear.Inspect(save,
                    arg.GetProperty("ids").EnumerateArray().Select(e => e.GetString()!.ToUpperInvariant()).ToArray(), _label, stamp);
                case "audit_gear": return McpGear.Audit(save, arg.GetProperty("scope").GetString()!, offset, _label, stamp);
                case "plan_points": return McpProgress.Plan(save, stamp, arg);
                case "record_decision":
                    token.ThrowIfCancellationRequested();
                    return _decisions?.Append(save, arg) ?? new("Local notes are disabled.",true);
                case "preview_action":
                case "commit_action":
                    // A name filter may deliberately select an older save for reads. Never let
                    // that filter hide another character's newer or ambiguous save during input.
                    bool StillNewest()
                    {
                        var fresh = _discover().Select(path => new FileInfo(path)).Where(f => f.Exists)
                            .OrderByDescending(f => f.LastWriteTimeUtc).Take(2).ToArray();
                        return fresh.Length > 0 && fresh[0].FullName.Equals(file.FullName,StringComparison.OrdinalIgnoreCase)
                            && !fresh[0].Attributes.HasFlag(FileAttributes.ReparsePoint)
                            && fresh[0].LastWriteTimeUtc == stamp && (fresh.Length == 1 || fresh[1].LastWriteTimeUtc < stamp);
                    }
                    return _live?.Act(name,arg,save,stamp,_label,token,StillNewest) ?? new("Game control is disabled.",true);
            }
            var notes = name is "read_character" or "get_decisions"
                ? McpNotes.Read(_notesFile, save.Id) : null;
            token.ThrowIfCancellationRequested();
            return McpTools.Read(name, args, save, stamp, _label,
                file.Directory?.Parent?.Name == "user" ? "Custom game" : "Campaign", notes,
                name is "read_character" or "get_decisions" ? _decisions?.Read(save) : null);
        }
    }
}
