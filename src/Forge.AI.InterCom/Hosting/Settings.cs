using System.Globalization;
using System.Text.Json;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Hosting;

/// <summary>A participant: the id in the file names and the name shown to people.</summary>
internal sealed record Participant(string Id, string Name);

/// <summary>
/// The settings, from <c>forge-intercom.json</c> and the <c>FORGE_INTERCOM_*</c> environment variables, which override
/// the file. Every value has a default in code, so an empty file, or none, works. Numbers are read with the invariant
/// culture: a machine's own culture must not change a deadline.
/// </summary>
internal sealed record Settings
{
    public const string FileName = "forge-intercom.json";

    public Participant Requester { get; init; } = new("requester", "Requester");

    public Participant Reviewer { get; init; } = new("reviewer", "Reviewer");

    /// <summary>The folder of the mailboxes; null means <c>Documents\Forge.AI.InterCom</c>.</summary>
    public string? MailboxRoot { get; init; }

    /// <summary>The mailbox's name; null means the name the locator derives (plan, chapter 5).</summary>
    public string? MailboxName { get; init; }

    public double ReceiptSeconds { get; init; } = 120;

    public double ReplyMinutes { get; init; } = 20;

    public double ProgressLeadSeconds { get; init; } = 60;

    public int PollMilliseconds { get; init; } = 1000;

    public double SettleSeconds { get; init; } = 3;

    public double ReplaceSeconds { get; init; } = 10;

    /// <summary>How long the tool waits for a stuck mailbox (a publish lock that stays taken, a letter that cannot be
    /// read) before it reports it unusable.</summary>
    public double StuckSeconds { get; init; } = 30;

    public ProtocolTimes Times => new(
        TimeSpan.FromSeconds(ReceiptSeconds), TimeSpan.FromMinutes(ReplyMinutes),
        TimeSpan.FromSeconds(ProgressLeadSeconds));

    public TimeSpan Poll => TimeSpan.FromMilliseconds(PollMilliseconds);

    public TimeSpan Settle => TimeSpan.FromSeconds(SettleSeconds);

    public TimeSpan Replace => TimeSpan.FromSeconds(ReplaceSeconds);

    public TimeSpan Stuck => TimeSpan.FromSeconds(StuckSeconds);

    /// <summary>Reads the settings file (if any), then the environment, and checks the result.</summary>
    public static Settings Load(string? file, Func<string, string?> environment)
    {
        var settings = file is null ? new Settings() : ReadFile(file);
        settings = settings with
        {
            Requester = new Participant(
                environment("FORGE_INTERCOM_REQUESTER_ID") ?? settings.Requester.Id,
                environment("FORGE_INTERCOM_REQUESTER_NAME") ?? settings.Requester.Name),
            Reviewer = new Participant(
                environment("FORGE_INTERCOM_REVIEWER_ID") ?? settings.Reviewer.Id,
                environment("FORGE_INTERCOM_REVIEWER_NAME") ?? settings.Reviewer.Name),
            MailboxRoot = environment("FORGE_INTERCOM_MAILBOX_ROOT") ?? settings.MailboxRoot,
            MailboxName = environment("FORGE_INTERCOM_MAILBOX_NAME") ?? settings.MailboxName,
            ReceiptSeconds = Number(environment, "FORGE_INTERCOM_RECEIPT_SECONDS", settings.ReceiptSeconds),
            ReplyMinutes = Number(environment, "FORGE_INTERCOM_REPLY_MINUTES", settings.ReplyMinutes),
            ProgressLeadSeconds = Number(environment, "FORGE_INTERCOM_PROGRESS_LEAD_SECONDS",
                settings.ProgressLeadSeconds),
            PollMilliseconds = (int)Number(environment, "FORGE_INTERCOM_POLL_MILLISECONDS", settings.PollMilliseconds),
            SettleSeconds = Number(environment, "FORGE_INTERCOM_SETTLE_SECONDS", settings.SettleSeconds),
            ReplaceSeconds = Number(environment, "FORGE_INTERCOM_REPLACE_SECONDS", settings.ReplaceSeconds),
            StuckSeconds = Number(environment, "FORGE_INTERCOM_STUCK_SECONDS", settings.StuckSeconds),
        };
        settings.Validate();
        return settings;
    }

    private void Validate()
    {
        foreach (var participant in new[] { Requester, Reviewer })
        {
            if (!ParticipantId.IsValid(participant.Id))
            {
                throw InterComException.WrongCall(
                    $"The participant id '{participant.Id}' is not valid: lower-case ASCII letters, digits and " +
                    "hyphens, starting with a letter, at most 32 characters.");
            }
        }

        if (Requester.Id == Reviewer.Id)
        {
            throw InterComException.WrongCall($"The requester and the reviewer have the same id: '{Requester.Id}'.");
        }

        if (ReceiptSeconds <= 0 || ReplyMinutes <= 0 || ProgressLeadSeconds < 0 || PollMilliseconds < 1 ||
            SettleSeconds < 0 || ReplaceSeconds <= 0 || StuckSeconds <= 0)
        {
            throw InterComException.WrongCall(
                "A time setting is out of range: receiptSeconds, replyMinutes, pollMilliseconds, replaceSeconds and " +
                "stuckSeconds must be positive, progressLeadSeconds and settleSeconds must not be negative.");
        }

        if (TimeSpan.FromSeconds(ProgressLeadSeconds) >= TimeSpan.FromMinutes(ReplyMinutes))
        {
            throw InterComException.WrongCall("progressLeadSeconds must be shorter than replyMinutes.");
        }
    }

    private static Settings ReadFile(string file)
    {
        SettingsFile? content;
        try
        {
            content = JsonSerializer.Deserialize<SettingsFile>(File.ReadAllText(file), JsonOptions);
        }
        catch (JsonException exception)
        {
            throw InterComException.WrongCall($"{file} is not valid JSON: {exception.Message}");
        }

        var defaults = new Settings();
        if (content is null)
        {
            return defaults;
        }

        return new Settings
        {
            Requester = new Participant(
                content.Requester?.Id ?? defaults.Requester.Id, content.Requester?.Name ?? defaults.Requester.Name),
            Reviewer = new Participant(
                content.Reviewer?.Id ?? defaults.Reviewer.Id, content.Reviewer?.Name ?? defaults.Reviewer.Name),
            MailboxRoot = content.MailboxRoot,
            MailboxName = content.MailboxName,
            ReceiptSeconds = content.ReceiptSeconds ?? defaults.ReceiptSeconds,
            ReplyMinutes = content.ReplyMinutes ?? defaults.ReplyMinutes,
            ProgressLeadSeconds = content.ProgressLeadSeconds ?? defaults.ProgressLeadSeconds,
            PollMilliseconds = content.PollMilliseconds ?? defaults.PollMilliseconds,
            SettleSeconds = content.SettleSeconds ?? defaults.SettleSeconds,
            ReplaceSeconds = content.ReplaceSeconds ?? defaults.ReplaceSeconds,
            StuckSeconds = content.StuckSeconds ?? defaults.StuckSeconds,
        };
    }

    private static double Number(Func<string, string?> environment, string name, double fallback)
    {
        var value = environment(name);
        if (value is null)
        {
            return fallback;
        }

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw InterComException.WrongCall($"{name}='{value}' is not a number (use a dot for decimals).");
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private sealed record ParticipantFile(string? Id, string? Name);

    private sealed record SettingsFile(
        ParticipantFile? Requester,
        ParticipantFile? Reviewer,
        string? MailboxRoot,
        string? MailboxName,
        double? ReceiptSeconds,
        double? ReplyMinutes,
        double? ProgressLeadSeconds,
        int? PollMilliseconds,
        double? SettleSeconds,
        double? ReplaceSeconds,
        double? StuckSeconds);
}
