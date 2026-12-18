using System.IO;
using GrimDawnCompanion.Core;

namespace GrimDawnCompanion.Tests;

public static class McpTomlTests
{
    public static void Run()
    {
        static void Check(bool value, string reason)
        {
            if (!value) throw new InvalidOperationException("MCP TOML regression: " + reason);
        }

        const string section = "[mcp_servers.grim_dawn]";
        const string old = @"C:\Games\GDCompanion.exe";
        const string command = @"D:\Games\Hero's #1\MyGDAssistant.exe";
        var entry = new McpClientEntry(command, ["--mcp", "--character", "甲 \"#1\"", "--vision"]);
        void RoundTrip(string input)
        {
            string result = McpToml.Update(input,entry);
            var read = McpToml.Read(result);
            Check(read != null && read.Enabled && read.Command == command && read.Args.SequenceEqual(entry.Args),
                "path, quotes, Unicode and arguments");
            Check(McpToml.Update(result,entry) == result, "idempotent apply");
            var disabled = McpToml.Update(result,entry with { Enabled = false });
            Check(McpToml.Read(disabled) is { Enabled:false } && McpToml.Update(disabled,entry) == result,
                "reversible disable");
        }

        RoundTrip("");
        const string prefix = """
            # [mcp_servers.grim_dawn]
            model = 'example'
            [projects.'C:\Games\Example']
            trust_level = "trusted"
            [[skills.config]]
            name = "foo"
            [mcp_servers.other]
            args = ['[mcp_servers.grim_dawn]', "a # literal"]
            env = { NAME = "other" }
            """;
        Check(McpToml.Read(prefix) == null && McpToml.Update(prefix,entry).StartsWith(prefix,StringComparison.Ordinal),
            "leave unrelated sections intact");
        RoundTrip(prefix);
        string sample = "\uFEFF" + prefix.ReplaceLineEndings("\r\n") + "\r\n" + section + " # local\r\n" +
            "enabled = true # status\r\ncommand = '" + old + "' # executable\r\n" +
            "args = [\"--advisor-mcp\"]\r\nstartup_timeout_sec = 15\r\n";
        const string after = "[mcp_servers.grim_dawn.env]\r\ncommand = 'value'\r\n[features]\r\nflag = true";
        var prior = McpToml.Read(sample + after);
        Check(prior is { Command:old, Enabled:true, Args:["--advisor-mcp"] }, "read legacy entry");
        string changed = McpToml.Update(sample + after,prior! with { Enabled=false });
        Check(changed == sample.Replace("enabled = true","enabled = false") + after, "surgical disable");
        RoundTrip(sample + after);
        string updated = McpToml.Update(sample + after,entry);
        Check(!updated.Replace("\r\n","").Contains('\n') && updated.EndsWith(after,StringComparison.Ordinal) &&
            updated.Contains("# executable\r\n") && updated.Contains("startup_timeout_sec = 15\r\n"), "preserve layout");
        RoundTrip(section + "\ncommand = 'MyGDAssistant.exe'");
        RoundTrip(section + "\ncommand = 'MyGDAssistant.exe'\nargs = [\n  '--mcp', # old\n  '--notes',\n]\n");

        foreach (string conflict in new[]
        {
            sample + section, sample + "command = 'MyGDAssistant.exe'", sample + "enabled = 'true'",
            sample + "url = 'remote'", sample + "args = [123]", sample + "arg.z = true",
            section + "\ncommand = 'other.exe'", section + "\ncommand = 'unclosed",
            section + "\ncommand = 'MyGDAssistant.exe'\nargs = [false]",
            section + "\ncommand = 'MyGDAssistant.exe'\nargs = ['--mcp'",
            "[[mcp_servers.grim_dawn]]", "[mcp_servers.'grim_dawn']", "[mcp_servers.\"grim\\u005fdawn\"]",
            section + "\n\"command\" = 'MyGDAssistant.exe'", "[mcp_servers.grim_dawn.env]\nx = 'example'",
            "[mcp_servers]\ngrim_dawn = {}", "mcp_servers.grim_dawn = {}",
            "mcp_servers = { grim_dawn = {} }", "x = [1,2\n" + section, "bad syntax here"
        })
        {
            try { McpToml.Update(conflict,entry); }
            catch (InvalidDataException ex)
            {
                Check(!ex.Message.Contains(old) && !ex.Message.Contains("other.exe"), "errors redact config values");
                continue;
            }
            throw new InvalidOperationException("Unsafe TOML update accepted.");
        }
    }
}
