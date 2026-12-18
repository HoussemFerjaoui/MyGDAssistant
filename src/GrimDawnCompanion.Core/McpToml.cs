using System.IO;
using System.Text.Json;

namespace GrimDawnCompanion.Core;

/// <summary>Edits only the three launch fields of a regular Codex server table.
/// Refuse ambiguous forms rather than rewriting the client's configuration.</summary>
public static class McpToml
{
    private const string Header = "[mcp_servers.grim_dawn]";
    private static InvalidDataException Conflict() =>
        new("Cannot safely edit this MCP configuration. Review the grim_dawn entry manually.");

    public static McpClientEntry? Read(string text) => new Document(text).Parse();

    public static string Update(string text, McpClientEntry entry)
    {
        Validate(entry);
        var document = new Document(text);
        var prior = document.Parse();
        return document.Edit(entry, prior);
    }

    // A prior installation can be read and migrated by an explicit Settings action.
    internal static bool RecognizedExecutable(string command)
    {
        string name = command[(Math.Max(command.LastIndexOf('/'), command.LastIndexOf('\\')) + 1)..];
        return name.Equals("MyGDAssistant.exe", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("GDCompanion.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static void Validate(McpClientEntry entry)
    {
        string command = entry.Command;
        if (string.IsNullOrWhiteSpace(command) || command.Any(char.IsControl) ||
            !RecognizedExecutable(command) ||
            entry.Args == null || entry.Args.Any(a => a == null || a.Any(char.IsControl))) throw Conflict();
    }

    private sealed class Document(string text)
    {
        private int _at = text.StartsWith('\uFEFF') ? 1 : 0;
        private int _insert = -1;
        private readonly Dictionary<string,(int Start, int Length)> _fields = new();
        private char Current => _at < text.Length ? text[_at] : '\0';

        public McpClientEntry? Parse()
        {
            string[] table = [];
            var headers = new HashSet<string>(StringComparer.Ordinal);
            var keys = new HashSet<string>(StringComparer.Ordinal);
            string? command = null;
            string[] args = [];
            bool enabled = true;
            while (true)
            {
                Space(true);
                if (_at == text.Length) break;
                if (Take('['))
                {
                    bool repeated = Take('[');
                    table = Key(out bool quoted);
                    Expect(']');
                    if (repeated) Expect(']');
                    EndLine();
                    if (table[0] == "mcp_servers" && table.Length == 1 && (quoted || repeated)) throw Conflict();
                    if (table is ["mcp_servers", "grim_dawn", ..])
                    {
                        if (quoted || repeated || !headers.Add(string.Join(".", table))) throw Conflict();
                        if (table.Length == 2) _insert = _at;
                        else if (_insert < 0 || table[2] != "env" || keys.Contains("env")) throw Conflict();
                    }
                    continue;
                }
                string[] key = Key(out bool quotedKey);
                Expect('=');
                Space();
                if (table.Length == 0 && key is ["mcp_servers"] ||
                    table.Length == 0 && key is ["mcp_servers", "grim_dawn", ..] ||
                    table is ["mcp_servers"] && key[0] == "grim_dawn") throw Conflict();
                if (table is ["mcp_servers", "grim_dawn"])
                {
                    if (key.Length != 1 || quotedKey || !keys.Add(key[0])) throw Conflict();
                    int start = _at;
                    switch (key[0])
                    {
                        case "command": command = StringValue(); break;
                        case "args": args = Arguments(); break;
                        case "enabled":
                            enabled = Atom() switch { "true" => true, "false" => false, _ => throw Conflict() };
                            break;
                        case "url": case "http_headers": case "env_http_headers": case "bearer_token_env_var":
                            throw Conflict();
                        default: SkipValue(); break;
                    }
                    _fields.Add(key[0], (start, _at - start));
                }
                else SkipValue();
                EndLine();
            }
            if (_insert < 0) return null;
            var found = new McpClientEntry(command ?? throw Conflict(), args, enabled);
            Validate(found);
            return found;
        }

        public string Edit(McpClientEntry entry, McpClientEntry? prior)
        {
            string nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            string result = text;
            var missing = new List<string>();
            static string Quote(string s) => "\"" + s.Replace("\\","\\\\").Replace("\"","\\\"") + "\"";
            var replacements = new List<(int Start, int Length, string Value)>();
            void Field(string key, string value, bool same)
            {
                if (!_fields.TryGetValue(key, out var range)) missing.Add(key + " = " + value);
                else if (!same) replacements.Add((range.Start, range.Length, value));
            }
            Field("command", Quote(entry.Command), prior?.Command == entry.Command);
            Field("args", "[" + string.Join(", ", entry.Args.Select(Quote)) + "]",
                prior != null && prior.Args.SequenceEqual(entry.Args));
            Field("enabled", entry.Enabled ? "true" : "false", prior?.Enabled == entry.Enabled);
            foreach (var edit in replacements.OrderByDescending(e => e.Start))
                result = result.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Value);
            if (missing.Count == 0) return result;
            string lines = string.Join(nl, missing) + nl;
            if (_insert >= 0) return result.Insert(_insert, lines);
            string gap = result is "" or "\uFEFF" ? "" : result.EndsWith('\n') ? nl : nl + nl;
            return result + gap + Header + nl + lines;
        }

        private bool Take(char c)
        {
            if (Current != c) return false;
            _at++;
            return true;
        }

        private void Expect(char c) { if (!Take(c)) throw Conflict(); }

        private void Space(bool lines = false)
        {
            while (true)
            {
                while (Current is ' ' or '\t') _at++;
                if (!lines) return;
                if (Current == '#') Comment();
                if (Take('\r')) Expect('\n');
                else if (!Take('\n')) return;
            }
        }

        private void Comment() { while (_at < text.Length && Current is not ('\r' or '\n')) _at++; }

        private void EndLine()
        {
            Space();
            if (Current == '#') Comment();
            if (_at == text.Length) return;
            Take('\r');
            Expect('\n');
        }

        private string[] Key(out bool quoted)
        {
            quoted = false;
            var names = new List<string>();
            do
            {
                Space();
                if (Current is '\'' or '"')
                {
                    quoted = true;
                    names.Add(StringValue());
                }
                else
                {
                    int start = _at;
                    while (char.IsAsciiLetterOrDigit(Current) || Current is '-' or '_') _at++;
                    if (start == _at) throw Conflict();
                    names.Add(text[start.._at]);
                }
                Space();
            } while (Take('.'));
            return names.ToArray();
        }

        private string StringValue()
        {
            int start = _at;
            char quote = Current;
            if (quote is not ('\'' or '"')) throw Conflict();
            _at++;
            while (_at < text.Length && Current != quote)
            {
                if (Current is '\n' or '\r' or '\0') throw Conflict();
                if (quote == '"' && Take('\\') && _at == text.Length) throw Conflict();
                _at++;
            }
            Expect(quote);
            if (quote == '\'') return text[(start + 1)..(_at - 1)];
            try { return JsonSerializer.Deserialize<string>(text[start.._at]) ?? throw Conflict(); }
            catch (JsonException) { throw Conflict(); }
        }

        private string[] Arguments()
        {
            var values = new List<string>();
            Expect('[');
            Space(true);
            while (!Take(']'))
            {
                values.Add(StringValue());
                Space(true);
                if (Take(']')) break;
                Expect(',');
                Space(true);
            }
            return values.ToArray();
        }

        private string Atom()
        {
            int start = _at;
            while (_at < text.Length && Current is not (' ' or '\t' or '\r' or '\n' or '#' or ',' or ']' or '}')) _at++;
            return start == _at ? throw Conflict() : text[start.._at];
        }

        // Consume unrelated values without treating section-like text in a string or
        // array as a real header. Unsupported shapes go to the manual setup path.
        private void SkipValue(int depth = 0)
        {
            if (depth > 32) throw Conflict();
            if (Current is '\'' or '"') { StringValue(); return; }
            if (Current is not ('[' or '{'))
            {
                string atom = Atom();
                if (atom is not ("true" or "false" or "nan" or "inf") &&
                    !char.IsAsciiDigit(atom[0]) && atom[0] is not ('+' or '-')) throw Conflict();
                return;
            }
            bool array = Take('[');
            if (!array) Expect('{');
            char close = array ? ']' : '}';
            Space(true);
            while (!Take(close))
            {
                if (!array) { Key(out _); Expect('='); Space(); }
                SkipValue(depth + 1);
                Space(true);
                if (Take(close)) break;
                Expect(',');
                Space(true);
            }
        }
    }
}
