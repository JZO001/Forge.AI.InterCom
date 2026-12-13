using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Hosting;

/// <summary>A participant: the id in the file names and the name shown to people.</summary>
internal sealed record Participant(string Id, string Name);

/// <summary>
/// The settings, from <c>forge-intercom.json</c> and the <c>FORGE_INTERCOM_*</c> environment variables, which override
/// the file. Every value has a default in code, so an empty file, or none, works. Numbers are read with the invariant
/// culture: a machine's own culture must not change a deadline.
/// </summary>
internal sealed partial record Settings
{
    public const string FileName = "forge-intercom.json";

    /// <summary>The longest time any setting or option may name: far beyond every use, and far from an
    /// overflow.</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(7);

    public Participant Requester { get; init; } = new("requester", "Requester");

    public Participant Reviewer { get; init; } = new("reviewer", "Reviewer");

    /// <summary>The folder of the mailboxes; null means <c>Documents\Forge.AI.InterCom</c>.</summary>
    public string? MailboxRoot { get; init; }

    /// <summary>The mailbox's name; null means the name the locator derives (plan, chapter 5).</summary>
    public string? MailboxName { get; init; }

    public double ReceiptSeconds { get; init; } = 120;

    /// <summary>The reply time from the receipt, and the step of every progress letter: 10 minutes, not 20 (decided
    /// 2026-12-13), so a reviewer that stopped (out of its usage limit) is noticed sooner.</summary>
    public double ReplyMinutes { get; init; } = 10;

    public double ProgressLeadSeconds { get; init; } = 60;

    public int PollMilliseconds { get; init; } = 1000;

    public double SettleSeconds { get; init; } = 3;

    public double ReplaceSeconds { get; init; } = 10;

    /// <summary>How long the tool waits for a stuck mailbox (a publish lock that stays taken, a letter that cannot be
    /// read) before it reports it unusable.</summary>
    public double StuckSeconds { get; init; } = 30;

    /// <summary>The highest progress budget the settings may name: far beyond any use.</summary>
    public const int MaxProgressLimit = 1000;

    /// <summary>How many progress letters the reviewer's inbox sends on its own for a request, after the receipt or
    /// the last renewal (plan, chapter 17.8); 0 sends none. Six, twice the three of the 20-minute steps (decided
    /// 2026-12-13): a long review gets 70 minutes without a renewal, against 80 before.</summary>
    public int ProgressLimit { get; init; } = 6;

    /// <summary>The longest fallback reviewer a settings file may name.</summary>
    public const int MaxFallbackReviewerLength = 200;

    /// <summary>Whom the requester asks when the reviewer does not answer (plan, chapter 20), as the requester's guide
    /// names it; empty: no fallback. Only the generated guide reads it, so it comes from the settings file alone, never
    /// from the environment: <c>init</c> never renders from the environment (the reviewer, letter 127).</summary>
    public string FallbackReviewer { get; init; } = "";

    public ProtocolTimes Times => new(
        TimeSpan.FromSeconds(ReceiptSeconds), TimeSpan.FromMinutes(ReplyMinutes),
        TimeSpan.FromSeconds(ProgressLeadSeconds));

    public TimeSpan Poll => TimeSpan.FromMilliseconds(PollMilliseconds);

    public TimeSpan Settle => TimeSpan.FromSeconds(SettleSeconds);

    public TimeSpan Replace => TimeSpan.FromSeconds(ReplaceSeconds);

    public TimeSpan Stuck => TimeSpan.FromSeconds(StuckSeconds);

    /// <summary>Reads the settings file (if any), then the environment, and checks the result.</summary>
    public static Settings Load(string? file, Func<string, string?> environment) =>
        Load(file is null ? null : File.ReadAllText(file), file ?? FileName, environment);

    /// <summary>The settings from a settings file's text (if any), then the environment, checked; <c>init</c> reads a
    /// text it has not written yet (plan, chapter 18.5).</summary>
    public static Settings Load(string? text, string source, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var settings = text is null ? new Settings() : ReadText(text, source);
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
            PollMilliseconds = Integer(environment, "FORGE_INTERCOM_POLL_MILLISECONDS", settings.PollMilliseconds),
            SettleSeconds = Number(environment, "FORGE_INTERCOM_SETTLE_SECONDS", settings.SettleSeconds),
            ReplaceSeconds = Number(environment, "FORGE_INTERCOM_REPLACE_SECONDS", settings.ReplaceSeconds),
            StuckSeconds = Number(environment, "FORGE_INTERCOM_STUCK_SECONDS", settings.StuckSeconds),
            ProgressLimit = Integer(environment, "FORGE_INTERCOM_PROGRESS_LIMIT", settings.ProgressLimit),
        };
        settings.Validate();
        return settings;
    }

    private void Validate()
    {
        ValidateParticipants();
        ValidateTimes();

        if (ProgressLimit is < 0 or > MaxProgressLimit)
        {
            throw InterComException.WrongCall(string.Create(CultureInfo.InvariantCulture,
                $"progressLimit is out of range: a whole number from 0 to {MaxProgressLimit}."));
        }

        // The value goes into a Markdown guide on one line, put in as it is (plan, chapter 20.3).
        if (FallbackReviewer.Length > MaxFallbackReviewerLength ||
            FallbackReviewer.Any(character => char.IsControl(character) || IsLineBreak(character)) ||
            FallbackReviewer.Contains("{{", StringComparison.Ordinal) ||
            FallbackReviewer.Contains("}}", StringComparison.Ordinal))
        {
            throw FallbackReviewerNotValid();
        }

        if (ReplaceSeconds * 1000 < 2.0 * PollMilliseconds)
        {
            throw InterComException.WrongCall("replaceSeconds must be at least two polls (pollMilliseconds) long: " +
                "the running watcher looks for a replace request once per poll.");
        }
    }

    private void ValidateParticipants()
    {
        var participants = new[] { Requester, Reviewer };
        if (participants.FirstOrDefault(participant => !ParticipantId.IsValid(participant.Id)) is { } wrongId)
        {
            throw InterComException.WrongCall(
                $"The participant id '{wrongId.Id.ReplaceLineEndings(" ")}' is not valid: lower-case ASCII " +
                "letters, digits and hyphens, starting with a letter, at most 32 characters.");
        }

        if (participants.FirstOrDefault(participant => !ValidName().IsMatch(participant.Name)) is { } wrongName)
        {
            throw InterComException.WrongCall(
                $"The name '{wrongName.Name.ReplaceLineEndings(" ")}' is not valid: one line, a letter or a " +
                "digit first, then letters, digits, spaces, dots, apostrophes and hyphens, at most 64 characters.");
        }

        if (Requester.Id == Reviewer.Id)
        {
            throw InterComException.WrongCall($"The requester and the reviewer have the same id: '{Requester.Id}'.");
        }
    }

    private void ValidateTimes()
    {
        // Checked as numbers, before any becomes a TimeSpan: NaN passes every comparison, and a huge value overflows.
        var times = new (string Name, double Seconds, bool ZeroAllowed)[]
        {
            ("receiptSeconds", ReceiptSeconds, false),
            ("replyMinutes", ReplyMinutes * 60, false),
            ("progressLeadSeconds", ProgressLeadSeconds, true),
            ("pollMilliseconds", PollMilliseconds / 1000.0, false),
            ("settleSeconds", SettleSeconds, true),
            ("replaceSeconds", ReplaceSeconds, false),
            ("stuckSeconds", StuckSeconds, false),
        };
        foreach (var (name, seconds, zeroAllowed) in times)
        {
            if (!double.IsFinite(seconds) || (zeroAllowed ? seconds < 0 : seconds <= 0) ||
                seconds > MaxDuration.TotalSeconds)
            {
                throw InterComException.WrongCall(
                    $"{name} is out of range: a {(zeroAllowed ? "non-negative" : "positive")} number, at most " +
                    $"{MaxDuration.TotalDays.ToString(CultureInfo.InvariantCulture)} days.");
            }
        }

        if (ProgressLeadSeconds >= ReplyMinutes * 60)
        {
            throw InterComException.WrongCall("progressLeadSeconds must be shorter than replyMinutes.");
        }
    }

    private static Settings ReadText(string text, string source)
    {
        SettingsFile? content;
        try
        {
            content = JsonSerializer.Deserialize<SettingsFile>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw InterComException.WrongCall(
                $"{source} is not valid JSON, or names a key the tool does not know: {exception.Message}");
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
            ProgressLimit = content.ProgressLimit ?? defaults.ProgressLimit,
            FallbackReviewer = FallbackReviewerOf(content.FallbackReviewer) ?? defaults.FallbackReviewer,
        };
    }

    /// <summary>The fallback reviewer as written, line breaks refused before the padding of spaces and tabs is
    /// trimmed: a trim would hide a leading or trailing one (the reviewer, letter 130).</summary>
    internal static string? FallbackReviewerOf(string? value)
    {
        if (value is not null && value.Any(IsLineBreak))
        {
            throw FallbackReviewerNotValid();
        }

        return value?.Trim(' ', '\t');
    }

    private static bool IsLineBreak(char character) =>
        character is '\r' or '\n' or '\u0085' ||
        char.GetUnicodeCategory(character) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    private static InterComException FallbackReviewerNotValid() =>
        InterComException.WrongCall("fallbackReviewer is not valid: one line, at most " +
            MaxFallbackReviewerLength.ToString(CultureInfo.InvariantCulture) +
            " characters, no control character, no '{{' or '}}'.");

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

    private static int Integer(Func<string, string?> environment, string name, int fallback)
    {
        var value = environment(name);
        if (value is null)
        {
            return fallback;
        }

        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw InterComException.WrongCall($"{name}='{value}' is not a whole number.");
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        // A misspelt key would otherwise leave its setting at the default without a word.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>A name a template and an output line can carry (the reviewer, letter 97): no line break, no Markdown
    /// sign.</summary>
    [GeneratedRegex(@"^[\p{L}\p{N}][\p{L}\p{N} .'\-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ValidName();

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
        double? StuckSeconds,
        int? ProgressLimit,
        string? FallbackReviewer);
}
