using System.IO;
using System.Text.Json;
using GrimDawnCompanion.Core;

namespace GrimDawnCompanion.Tests;

public static class McpLabelTests
{
    public static void Run()
    {
        string directory = Directory.CreateTempSubdirectory("gd-labels-").FullName;
        var catalog = new CatalogService(directory);
        var item = new McpItem("Hands", @"/Records\gear\gloves.dbr", "prefix.dbr", "suffix.dbr",
            "gem.dbr", @"custom\unknown.dbr", 1);
        const string fallback = "prefix gloves suffix + gem + unknown";
        try
        {
            if (new McpLabels(catalog).Describe(item) != fallback || File.Exists(catalog.CachePath))
                throw new InvalidOperationException("A missing catalog should keep record stems without creating a cache.");

            var labels = new McpLabels(catalog);
            var document = new CatalogDocument
            {
                Items =
                [
                    new("Gauntlets", "records/gear/gloves.dbr", "", "", "", 0, "", ""),
                    new("Emerald", "gem.dbr", "", "", "", 0, "", "")
                ],
                AffixRecords =
                [
                    new("prefix.dbr", "", "Quick", 0, "", []),
                    new("suffix.dbr", "", "of Speed", 0, "", []),
                    new("gem.dbr", "", "Ignore colliding affix", 0, "", [])
                ]
            };
            File.WriteAllText(catalog.CachePath, JsonSerializer.Serialize(document));
            if (labels.Describe(item) != "Quick Gauntlets of Speed + Emerald + unknown")
                throw new InvalidOperationException("MCP item labels lost a catalog name, affix or fallback.");

            File.WriteAllText(catalog.CachePath, "{");
            if (labels.Describe(item with { Prefix = "", Suffix = "", Component = "", Augment = "" }) != "Gauntlets"
                || new McpLabels(catalog).Describe(item) != fallback)
                throw new InvalidOperationException("MCP should reuse loaded names and tolerate a malformed catalog.");
        }
        finally
        {
            File.Delete(catalog.CachePath);
            Directory.Delete(directory);
        }
    }
}
