using System.Globalization;

namespace GrimDawnCompanion.Core;

public sealed record GameplayAssistStatus(ulong Revision, uint PlayerId, uint Mask, uint SpeedPercent)
{
    // Movement speed in percent of the game's own run speed. MaxSpeedPercent is what a bridge that announces
    // ASSIST_SPEED_500 accepts; a bridge without that capability accepts LegacyMaxSpeedPercent at most.
    public const uint MaxSpeedPercent = 500, LegacyMaxSpeedPercent = 200;
    public const string ExtendedSpeedCapability = "ASSIST_SPEED_500";

    public bool Active => Mask != 0;

    // After the bridge refused a command, the controls come back only when the game confirms that nothing is on.
    // A lease that is still running is never adopted or renewed; it ends by itself within four seconds.
    public bool CanResumeAfterRefusal => Mask == 0;

    // How long to wait before reading the status again after a failed assist command; null when it must not be
    // read again. Only a refusal the bridge itself sent qualifies: command and reply are then still in step.
    // After a timeout, a cancelled call or a broken pipe a late reply could be taken for the answer to a later
    // command, so those stay final until Disconnect and Connect.
    public static TimeSpan? RecheckDelay(Exception failure)
    {
        if (failure is not InvalidOperationException || !failure.Message.StartsWith("ERROR ", StringComparison.Ordinal)) return null;
        // An assist refusal means the game thread answered. Anything else (the game thread did not answer in
        // time, its queue is full) means the game is stalled, so ask rarely.
        return failure.Message.StartsWith("ERROR ASSISTS_", StringComparison.Ordinal) ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(10);
    }
    public static GameplayAssistStatus Parse(string response)
    {
        var parts = response.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 6 || parts[0] != "OK" || parts[1] != "ASSISTS" ||
            !ulong.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var revision) || revision == 0 ||
            !uint.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var player) ||
            !uint.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var mask) || mask > 15 ||
            !uint.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out var speed) || speed is < 100 or > MaxSpeedPercent ||
            ((mask & 8) == 0 && speed != 100) || (player == 0 && mask != 0))
            throw new InvalidOperationException(response.StartsWith("ERROR", StringComparison.Ordinal) ? response : "Invalid gameplay-assist status.");
        return new(revision, player, mask, speed);
    }
}

public sealed partial class GameBridgeClient
{
    public bool SupportsGameplayAssists => ProtocolVersion >= 24 && Capabilities.Contains("GAMEPLAY_ASSISTS");
    // The highest Movement Speed this bridge accepts. An older bridge that is still loaded in the game refuses
    // anything above 200, so more is never sent to it.
    public uint MaxAssistSpeedPercent => Capabilities.Contains(GameplayAssistStatus.ExtendedSpeedCapability)
        ? GameplayAssistStatus.MaxSpeedPercent : GameplayAssistStatus.LegacyMaxSpeedPercent;
    private async Task<GameplayAssistStatus> AssistCommandAsync(string command, CancellationToken cancellationToken)
    {
        if (!IsConnected || !SupportsGameplayAssists)
            throw new InvalidOperationException("Gameplay Assists require the supported game build and the new Companion bridge. Disconnect and reconnect after updating.");
        return GameplayAssistStatus.Parse(await SendAsync("ASSISTS\t" + command, cancellationToken));
    }
    public Task<GameplayAssistStatus> GetGameplayAssistsAsync(CancellationToken cancellationToken = default) =>
        AssistCommandAsync("STATUS", cancellationToken);
    public Task<GameplayAssistStatus> StopGameplayAssistsAsync(CancellationToken cancellationToken = default) =>
        AssistCommandAsync("OFF", cancellationToken);
    public Task<GameplayAssistStatus> PulseGameplayAssistsAsync(ulong revision, CancellationToken cancellationToken = default) =>
        AssistCommandAsync(FormattableString.Invariant($"PULSE\t{revision}"), cancellationToken);
    public Task<GameplayAssistStatus> SetGameplayAssistsAsync(ulong revision, uint mask, uint speedPercent, CancellationToken cancellationToken = default)
    {
        if (revision == 0 || mask > 15 || speedPercent < 100 || speedPercent > MaxAssistSpeedPercent || ((mask & 8) == 0 && speedPercent != 100))
            throw new ArgumentOutOfRangeException(nameof(mask), "Invalid assist selection or movement speed.");
        return AssistCommandAsync(FormattableString.Invariant($"SET\t{revision}\t{mask}\t{speedPercent}"), cancellationToken);
    }
}
