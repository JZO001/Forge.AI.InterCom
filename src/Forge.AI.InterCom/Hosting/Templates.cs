using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// The templates <c>init</c> renders (plan, chapter 18.4): English, without a name, embedded in the tool. A placeholder
/// is <c>{{key}}</c>; the values come from the settings file and the code's defaults, never from the environment, so a
/// local trial cannot commit its own deadlines or roles into the repository's guides (the reviewer, letter 97).
/// </summary>
internal static partial class Templates
{
    public const string Protocol = "protocol.md";
    public const string Requester = "requester.md";
    public const string Reviewer = "reviewer.md";
    public const string ClaudeCodeWatch = "claude-code.watch.md";
    public const string Codex = "codex.md";
    public const string MailboxReadme = "mailbox-readme.md";

    /// <summary>The first line of the mailbox's <c>README.md</c> while it is the tool's (plan, chapter 18.7).</summary>
    public const string ReadmeMarker = "<!-- forge-intercom: mailbox readme -->";

    private const string ResourcePrefix = "Forge.AI.InterCom.Templates.";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Every template's name.</summary>
    public static IReadOnlyList<string> All { get; } =
        [Protocol, Requester, Reviewer, ClaudeCodeWatch, Codex, MailboxReadme];

    /// <summary>A template's text, as embedded, with LF line ends.</summary>
    public static string Load(string name)
    {
        using var stream = typeof(Templates).Assembly.GetManifestResourceStream(ResourcePrefix + name) ??
            throw new InvalidOperationException($"The template {name} is not embedded in the tool.");
        using var reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>Fills a template's placeholders; a placeholder without a value is the tool's own fault.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        return Placeholder().Replace(template, match => values.TryGetValue(match.Groups[1].Value, out var value)
            ? value
            : throw new InvalidOperationException($"The template has a placeholder without a value: {match.Value}"));
    }

    /// <summary>The values of the placeholders: the names, and the times written for a reader.</summary>
    public static IReadOnlyDictionary<string, string> Values(Settings settings, string mailboxName)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["requester.id"] = settings.Requester.Id,
            ["requester.name"] = settings.Requester.Name,
            ["reviewer.id"] = settings.Reviewer.Id,
            ["reviewer.name"] = settings.Reviewer.Name,
            ["mailboxName"] = mailboxName,
            ["receiptWindow"] = Duration(settings.ReceiptSeconds),
            ["replyTime"] = Duration(settings.ReplyMinutes * 60),
            ["progressLead"] = Duration(settings.ProgressLeadSeconds),
            ["progressLimit"] = settings.ProgressLimit.ToString(CultureInfo.InvariantCulture),
            ["stuckTime"] = Duration(settings.StuckSeconds),
        };
    }

    /// <summary>A number of seconds as a reader says it: "2 minutes", "1 minute", "30 seconds".</summary>
    public static string Duration(double seconds)
    {
        if (seconds >= 60 && seconds % 60 == 0)
        {
            var minutes = seconds / 60;
            return minutes == 1
                ? "1 minute"
                : minutes.ToString("0", CultureInfo.InvariantCulture) + " minutes";
        }

        return seconds == 1 ? "1 second" : Output.Seconds(seconds) + " seconds";
    }

    [GeneratedRegex(@"\{\{([A-Za-z.]+)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
