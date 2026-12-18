namespace GrimDawnCompanion.Core;

// The map reveal shows the whole area on Grim Dawn's map and minimap without changing what the game saves.
// The bridge answers every reveal command with its state: "OK MAP_REVEAL 1" while on, "OK MAP_REVEAL 0" while off.
public static class MapRevealStatus
{
    public const string Capability = "MAP_REVEAL";

    public static string Command(bool on) => on ? "MAP\tREVEAL\tON" : "MAP\tREVEAL\tOFF";

    public static bool Parse(string response) => response switch
    {
        "OK MAP_REVEAL 1" => true,
        "OK MAP_REVEAL 0" => false,
        _ => throw new InvalidOperationException(response.StartsWith("ERROR", StringComparison.Ordinal) ? response : "Invalid map reveal status.")
    };
}

public sealed partial class GameBridgeClient
{
    // Announced only by a bridge that found the code it expects in the installed Engine.dll.
    public bool SupportsMapReveal => Capabilities.Contains(MapRevealStatus.Capability);

    // Returns the state the bridge confirmed. The bridge switches the reveal off by itself when the companion disconnects.
    public async Task<bool> SetMapRevealAsync(bool on, CancellationToken cancellationToken = default)
    {
        if (!IsConnected || !SupportsMapReveal)
            throw new InvalidOperationException("Map reveal needs Grim Dawn 1.3.1.2 and the bridge from this package. Disconnect, restart the game and connect again.");
        return MapRevealStatus.Parse(await SendAsync(MapRevealStatus.Command(on), cancellationToken));
    }
}
