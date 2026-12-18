using System.Text.Json;

namespace GrimDawnCompanion.Core;

public sealed record McpDecision(DateTimeOffset At, int Level, string Kind, string Text);

// A small, per-character log. The only write path is an explicit record_decision call.
public sealed class McpDecisions(string folder)
{
    private const int Limit = 1024 * 1024;
    private string FileFor(string id)
    {
        if (id.Length != 64 || !id.All(Uri.IsHexDigit) || folder.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException();
        return Path.Combine(folder,id + ".jsonl");
    }

    public McpDecision[] Read(McpSnapshot s)
    {
        try
        {
            string path = FileFor(s.Id);
            if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return [];
            using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if (stream.Length > Limit) return [];
            var history = new List<McpDecision>();
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                if (line.Length > 6000) continue;
                try
                {
                    if (JsonSerializer.Deserialize<McpDecision>(line) is { Text.Length: > 0 and <= 600 } entry
                        && entry.Kind is "goal" or "reminder" or "decision") history.Add(entry);
                }
                catch (JsonException) { }
            }
            return history.TakeLast(50).Reverse().ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return []; }
    }

    public McpReply Append(McpSnapshot s, JsonElement args)
    {
        if (!McpRegistry.Valid("record_decision",args.GetRawText())) return new("Invalid note.",true);
        try
        {
            string path = FileFor(s.Id);
            if (Directory.CreateDirectory(folder).Attributes.HasFlag(FileAttributes.ReparsePoint)
                || (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)))
                return new("Cannot write to a redirected notes file.",true);
            var entry = new McpDecision(DateTimeOffset.UtcNow,s.Level,args.GetProperty("kind").GetString()!,
                args.GetProperty("text").GetString()!.Trim());
            var bytes = JsonSerializer.SerializeToUtf8Bytes(entry);
            using var output = new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.None);
            if (output.Length + bytes.Length + 1 > Limit) return new("Notes full. Archive the character log first.",true);
            output.Write(bytes);
            output.WriteByte(10);
            output.Flush(true);
            return new(JsonSerializer.Serialize(new { character = s.Name, recorded = entry }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new("Local notes are unavailable. Check get_decisions before retrying.",true);
        }
    }
}
