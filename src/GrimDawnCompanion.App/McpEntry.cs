using GrimDawnCompanion.Core;
using System.IO;

namespace GrimDawnCompanion.App;

// Keep the desktop startup path separate. A client only needs the executable and --mcp.
internal static class McpStartup
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!args.Any(McpLaunch.IsMode))
        {
            var app = new App();
            app.InitializeComponent();
            McpSettings.Register();
            return app.Run();
        }
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        IDisposable? status = null;
        try
        {
            var (character,vision,control,notes) = McpLaunch.Parse(args);
            var registry = new McpRegistry(vision,control,notes);
            var reader = new McpReader(character, vision ? new McpControl(new McpInput(),control,null,OverlayGate.Read) : null, notes);
            McpServer.ServeAsync(Console.OpenStandardInput(),Console.OpenStandardOutput(),
                reader.CallAsync,CancellationToken.None,registry,
                () => status = McpSessions.Announce(vision,control,notes)).GetAwaiter().GetResult();
            return 0;
        }
        catch (InvalidDataException) { return 2; }
        catch (IOException) { return 1; }
        catch (OperationCanceledException) { return 0; }
        finally { status?.Dispose(); }
    }
}
