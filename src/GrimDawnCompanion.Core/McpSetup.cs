using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GrimDawnCompanion.Core;

public sealed record McpClientEntry(string Command, string[] Args, bool Enabled = true);
public sealed record McpSetupState(string Revision, McpClientEntry? Entry, McpLaunch Options);

// Keep the settings editor and the actual server on one argument grammar.
public sealed record McpLaunch(string? Character = null, bool Vision = false, bool Control = false, bool Notes = false)
{
    public static bool IsMode(string arg) => arg.Equals("--mcp",StringComparison.OrdinalIgnoreCase)
        || arg.Equals("--advisor-mcp",StringComparison.OrdinalIgnoreCase);

    public static McpLaunch Parse(string[] args)
    {
        if (args.Length == 0 || !IsMode(args[0])) throw new InvalidDataException();
        string? character = null;
        var flags = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i++)
        {
            if (!flags.Add(args[i])) throw new InvalidDataException();
            switch (args[i])
            {
                case "--character":
                    if (++i == args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].Any(char.IsControl)
                        || args[i].StartsWith("--",StringComparison.Ordinal)) throw new InvalidDataException();
                    character = args[i];
                    break;
                case "--vision": case "--notes": case "--control": break;
                default: throw new InvalidDataException();
            }
        }
        bool control = flags.Contains("--control");
        return new(character,control || flags.Contains("--vision"),control,flags.Contains("--notes"));
    }

    public string[] Arguments()
    {
        var args = new List<string> { "--mcp" };
        if (!string.IsNullOrWhiteSpace(Character)) { args.Add("--character"); args.Add(Character.Trim()); }
        if (Notes) args.Add("--notes");
        if (Control) args.Add("--control");
        else if (Vision) args.Add("--vision");
        Parse(args.ToArray());
        return args.ToArray();
    }

    public int ToolCount => new McpRegistry(Vision,Control,Notes).List().Length;
}

public sealed class McpSetup(string file)
{
    private static readonly UTF8Encoding Utf8 = new(false,true);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private const int Limit = 4 * 1024 * 1024;
    public string FileName => file;

    public static McpSetup Codex()
    {
        static string Folder(string key, Environment.SpecialFolder known)
        {
            string? value = Environment.GetEnvironmentVariable(key);
            return string.IsNullOrWhiteSpace(value)
                ? Environment.GetFolderPath(known,Environment.SpecialFolderOption.DoNotVerify)
                : value;
        }
        string? home = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(home))
            home = Path.Combine(Folder("USERPROFILE",Environment.SpecialFolder.UserProfile),".codex");
        return new McpSetup(Path.Combine(home,"config.toml"));
    }

    public static string CopyJson(string exe,McpLaunch options) => JsonSerializer.Serialize(new
    {
        mcpServers = new { grim_dawn = new { command = exe, args = options.Arguments() } }
    },Json);

    public static string CopyToml(string exe,McpLaunch options) =>
        McpToml.Update("",new(exe,options.Arguments()));

    private sealed record Config(string Text,bool Bom,McpSetupState State);

    // Never return the client's other entries or raw parser errors to the window.
    private Config Load()
    {
        if (!Path.IsPathFullyQualified(file) || file.StartsWith(@"\\",StringComparison.Ordinal))
            throw new InvalidDataException();
        byte[] bytes;
        try
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
            using var input = new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if (input.Length > Limit) throw new InvalidDataException();
            bytes = new byte[input.Length];
            input.ReadExactly(bytes);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new("",false,new("absent",null,new()));
        }
        bool bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        string text = Utf8.GetString(bytes.AsSpan(bom ? 3 : 0));
        if (text.Contains('\0')) throw new InvalidDataException();
        var entry = McpToml.Read(text);
        var launch = entry == null ? new McpLaunch() : Check(entry);
        return new(text,bom,new(Convert.ToHexString(SHA256.HashData(bytes)),entry,launch));
    }

    private static McpLaunch Check(McpClientEntry entry)
    {
        if (entry.Command.Any(char.IsControl) ||
            !McpToml.RecognizedExecutable(entry.Command))
            throw new InvalidDataException();
        return McpLaunch.Parse(entry.Args);
    }

    public McpSetupState Read() => Load().State;

    // Only a desktop button invokes this. Prepare and validate the complete replacement
    // before changing the client file. Keep the original beside it for rollback.
    public McpSetupState Save(McpSetupState shown, string exe, McpLaunch options, bool enable)
    {
        var original = Load();
        if (original.State.Revision != shown.Revision) throw new IOException("The client configuration changed.");
        if (!enable && shown.Entry == null) throw new InvalidDataException();
        McpClientEntry entry = enable ? new(exe,options.Arguments()) : original.State.Entry! with { Enabled = false };
        Check(entry);
        string next = McpToml.Update(original.Text,entry);
        var actual = McpToml.Read(next);
        if (actual == null ||
            actual.Enabled != enable || actual.Command != entry.Command || !actual.Args.SequenceEqual(entry.Args))
            throw new InvalidDataException();
        if (next == original.Text) return shown;
        string folder = Path.GetDirectoryName(file)!;
        if ((Directory.CreateDirectory(folder).Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
        string temp = Path.Combine(folder,".mygdassistant-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool ownsTemp = false;
        try
        {
            using (var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                ownsTemp = true;
                if (original.Bom) output.Write(Encoding.UTF8.Preamble);
                output.Write(Utf8.GetBytes(next));
                if (output.Length > Limit) throw new InvalidDataException();
                output.Flush(true);
            }
            if (Load().State.Revision != shown.Revision) throw new IOException("The client configuration changed.");
            if (shown.Revision == "absent") File.Move(temp,file);
            else File.Replace(temp,file,file + ".mygdassistant-" + Guid.NewGuid().ToString("N") + ".bak");
            ownsTemp = false;
        }
        finally { if (ownsTemp) File.Delete(temp); }
        return Read();
    }
}
