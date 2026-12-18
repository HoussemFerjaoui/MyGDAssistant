using System.IO;
using System.Text;
using System.Text.Json;
using GrimDawnCompanion.Core;

namespace GrimDawnCompanion.Tests;

public static class McpSetupTests
{
    private static void Check(bool success, string name)
    {
        if (!success) throw new InvalidOperationException("MCP setup regression: " + name);
    }

    private static void Reject<T>(Action act, string name) where T : Exception
    {
        try { act(); }
        catch (T) { return; }
        throw new InvalidOperationException("MCP setup accepted " + name);
    }

    public static void Run()
    {
        Check(McpLaunch.Parse(["--advisor-mcp"]) == new McpLaunch() && new McpLaunch().ToolCount == 12,
            "legacy read-only launch");
        Check(McpLaunch.Parse(["--mcp","--character","First Hero","--notes","--control"]) ==
            new McpLaunch("First Hero",true,true,true), "control includes capture");
        Check(new McpLaunch(Control:true).Arguments().SequenceEqual(new[] { "--mcp", "--control" }),
            "no redundant capture flag");
        foreach (string[] args in new string[][]
        {
            [], ["--notes"], ["--mcp","--vision","--vision"], ["--mcp","--extra"],
            ["--mcp","--character"], ["--mcp","--character","--control"], ["--mcp","--character"," "],
            ["--mcp","--character","a\nb"], ["--mcp","--character","A","--character","B"]
        })
            Reject<InvalidDataException>(() => McpLaunch.Parse(args),"invalid launch arguments");

        var root = Directory.CreateTempSubdirectory("gd-mcp-settings-");
        try
        {
            Exercise(root.FullName);
        }
        finally { root.Delete(true); }
    }

    private static void Exercise(string root)
    {
        string folder = Path.Combine(root,"settings");
        string file = Path.Combine(folder,"config.toml");
        string exe = Path.Combine(root,"Install #1","MyGDAssistant.exe");
        string updated = Path.Combine(root,"Other's folder","MyGDAssistant.exe");
        string other = Path.Combine(root,"Other.exe");
        var setup = new McpSetup(file);
        var launch = new McpLaunch("First Hero",true,false,true);
        var full = launch with { Control = true };
        string[] Backups() => Directory.GetFiles(folder,Path.GetFileName(file) + ".mygdassistant-*.bak");
        string Copy(string command) => McpSetup.CopyToml(command,launch);
        var missing = setup.Read();
        Check(missing.Entry == null && !Directory.Exists(folder),"read cannot create settings");
        Reject<InvalidDataException>(() => setup.Save(missing,exe,launch,false),"disable absent server");
        Reject<InvalidDataException>(() => setup.Save(missing,other,launch,true),"unexpected executable");
        Check(!Directory.Exists(folder),"rejected writes have no side effects");
        var legacy = new McpSetup(Path.Combine(root, "legacy.toml"));
        string previous = Path.Combine(root, "Legacy", "GDCompanion.exe");
        File.WriteAllText(legacy.FileName, Copy(previous));
        var prior = legacy.Read();
        Check(prior.Entry?.Command == previous && legacy.Save(prior, updated, launch, true).Entry?.Command == updated,
            "explicit setup migrates the previous executable name");
        var created = setup.Save(missing,exe,launch,true);
        Check(created.Entry is { Enabled:true } && created.Entry.Command == exe &&
            created.Options == launch && created.Options.ToolCount == 14 && Backups().Length == 0,
            "initial setup creates missing directories");
        Check(File.ReadAllText(file).TrimEnd() == Copy(exe).TrimEnd(),"copy snippet matches new client configuration");
        Reject<IOException>(() => setup.Save(missing,exe,launch,true),"file appeared after preview");
        setup.Save(created,exe,launch,true);
        Check(Backups().Length == 0,"identical setup has no backup churn");

        const string toml = "model = 'local'\r\n[mcp_servers.other]\r\ncommand = 'keep'\r\n";
        File.WriteAllText(file,toml,new UTF8Encoding(true));
        byte[] original = File.ReadAllBytes(file);
        var enabled = setup.Save(setup.Read(),exe,launch,true);
        Check(File.ReadAllBytes(Backups().Single()).SequenceEqual(original),"byte-exact rollback copy");
        var changed = setup.Save(enabled,updated,full,true);
        Check(changed.Entry?.Command == updated && changed.Options == full && changed.Options.ToolCount == 16,
            "update executable and permissions");
        var off = setup.Save(changed,exe,new McpLaunch(),false);
        Check(off.Entry is { Enabled:false } && off.Entry.Command == updated && off.Options == full,"Codex disable");
        var on = setup.Save(off,updated,launch,true);
        Check(on.Entry is { Enabled:true } && setup.Read().Options == launch && Backups().Length == 4,
            "re-enable with fewer permissions");
        Check(File.ReadAllBytes(file).AsSpan().StartsWith(Encoding.UTF8.Preamble),"BOM survives replacement");
        string current = File.ReadAllText(file);
        Check(current.StartsWith(toml,StringComparison.Ordinal),"preserve other TOML sections");
        using var snippet = JsonDocument.Parse(McpSetup.CopyJson(updated,launch));
        var exported = snippet.RootElement.GetProperty("mcpServers").GetProperty("grim_dawn");
        Check(exported.GetProperty("command").GetString() == updated &&
            exported.GetProperty("args").GetArrayLength() == launch.Arguments().Length,"portable JSON snippet");
        File.AppendAllText(file,"\r\n");
        byte[] external = File.ReadAllBytes(file);
        Reject<IOException>(() => setup.Save(on,exe,full,true),"configuration changed on disk");
        Check(File.ReadAllBytes(file).SequenceEqual(external) && Backups().Length == 4,"external edits remain intact");
        File.WriteAllText(file,Copy(exe).Replace("MyGDAssistant.exe","Other.exe",StringComparison.Ordinal));
        Reject<InvalidDataException>(() => setup.Read(),"foreign command on the same key");
        File.WriteAllText(file,Copy(exe).Replace("--vision","--unknown",StringComparison.Ordinal));
        Reject<InvalidDataException>(() => setup.Read(),"unsupported existing arguments");
        Check(!Directory.EnumerateFiles(folder,"*.tmp").Any(),"no leftover staging files");
    }
}
