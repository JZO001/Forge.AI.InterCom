namespace Forge.AI.InterCom.Protocol;

/// <summary>The protocol's times.</summary>
/// <param name="ReceiptWindow">How long the requester waits for the receipt, from the request's publication.</param>
/// <param name="ReplyTime">How long the requester waits for the answer, from the receipt; every valid progress
/// letter adds as much again.</param>
/// <param name="ProgressLead">How much before its own deadline the reviewer sends the next progress letter.</param>
internal sealed record ProtocolTimes(TimeSpan ReceiptWindow, TimeSpan ReplyTime, TimeSpan ProgressLead)
{
    /// <summary>The times the protocol's unit tests are written for (a 20-minute reply time); the tool's defaults
    /// are the settings' (<see cref="Hosting.Settings"/>).</summary>
    public static ProtocolTimes Default { get; } =
        new(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(1));
}
