using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// The templates <c>init</c> renders (plan, chapter 18.4): English, without a name, embedded in the tool. A placeholder
/// is <c>{{key}}</c>; the values come from the settings file and the code's defaults, never from the environment, so a
/// local trial cannot commit its own deadlines or roles into the repository's guides (the reviewer, letter 97).
/// <para>A section (plan, chapter 20.4) keeps its lines when its key's value is set (<c>{{#key}}</c>) or empty
/// (<c>{{^key}}</c>), up to <c>{{/key}}</c>. The grammar is flat and strict: a section tag stands alone on its line,
/// and the line goes with it; sections do not nest; and every tag, placeholder and section is checked in both
/// branches, the one left out too.</para>
/// </summary>
internal static partial class Templates
{
    public const string Protocol = "protocol.md";
    public const string Requester = "requester.md";
    public const string Reviewer = "reviewer.md";
    public const string ClaudeCodeWatch = "claude-code.watch.md";
    public const string Codex = "codex.md";
    public const string MailboxReadme = "mailbox-readme.md";
    public const string CodexStart = "start_codex_intercom.bat";
    public const string CodexUnattended = "codex-unattended.ps1";
    public const string CodexUnattendedStart = "start_codex_intercom_unattended.bat";

    /// <summary>The first line of the mailbox's <c>README.md</c> while it is the tool's (plan, chapter 18.7).</summary>
    public const string ReadmeMarker = "<!-- forge-intercom: mailbox readme -->";

    private const string ResourcePrefix = "Forge.AI.InterCom.Templates.";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Every template's name.</summary>
    public static IReadOnlyList<string> All { get; } =
        [Protocol, Requester, Reviewer, ClaudeCodeWatch, Codex, CodexStart, CodexUnattended, CodexUnattendedStart,
            MailboxReadme];

    /// <summary>A template's text, as embedded, with LF line ends.</summary>
    public static string Load(string name)
    {
        using var stream = typeof(Templates).Assembly.GetManifestResourceStream(ResourcePrefix + name) ??
            throw new InvalidOperationException($"The template {name} is not embedded in the tool.");
        using var reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>Keeps the sections whose condition holds, then fills the placeholders, each value put in once, as it
    /// is; a placeholder without a value, or a section out of the grammar, is the tool's own fault.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        var missing = Placeholder().Matches(template)
            .FirstOrDefault(match => !values.ContainsKey(match.Groups[1].Value));
        if (missing is not null)
        {
            throw new InvalidOperationException($"The template has a placeholder without a value: {missing.Value}");
        }

        return Placeholder().Replace(Sections(template, values), match => values[match.Groups[1].Value]);
    }

    private static string Sections(string template, IReadOnlyDictionary<string, string> values)
    {
        var kept = new List<string>();
        Section? open = null;
        foreach (var line in template.Split('\n'))
        {
            var tag = SectionTag().Match(line);
            if (tag.Success)
            {
                open = AfterTag(open, new Section(tag.Groups[1].Value[0], tag.Groups[2].Value), line, values);
            }
            else if (Keeps(open, line, values))
            {
                kept.Add(line);
            }
        }

        return open is { } unclosed
            ? throw new InvalidOperationException($"A section is not closed: {{{{{unclosed.Kind}{unclosed.Key}}}}}")
            : string.Join('\n', kept);
    }

    /// <summary>Whether a line that is not a section tag stays: outside a section, or in one whose condition
    /// holds.</summary>
    private static bool Keeps(Section? open, string line, IReadOnlyDictionary<string, string> values)
    {
        if (line.Contains("{{#", StringComparison.Ordinal) || line.Contains("{{^", StringComparison.Ordinal) ||
            line.Contains("{{/", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"A section tag must stand alone on its line: {line.Trim()}");
        }

        return open is not { } section || (section.Kind == '#') == (values[section.Key].Length > 0);
    }

    /// <summary>The section open after a section tag: the one the tag opens, or none after the tag that closes the
    /// open one.</summary>
    private static Section? AfterTag(Section? open, Section tag, string line,
        IReadOnlyDictionary<string, string> values)
    {
        if (!values.ContainsKey(tag.Key))
        {
            throw new InvalidOperationException($"The template has a section of an unknown key: {line.Trim()}");
        }

        if (tag.Kind != '/')
        {
            return open is null ? tag : throw new InvalidOperationException($"Sections do not nest: {line.Trim()}");
        }

        if (open is not { } section)
        {
            throw new InvalidOperationException($"A section closes without an open: {line.Trim()}");
        }

        return section.Key == tag.Key
            ? null
            : throw new InvalidOperationException(
                $"A section closes another one: {line.Trim()} after the one of {section.Key}");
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
            ["fallbackReviewer"] = settings.FallbackReviewer,
        };
    }

    /// <summary>A number of seconds as a reader says it: "2 minutes", "1 minute", "30 seconds". The singular follows
    /// the number as written, so 1.04 seconds, written "1", reads "1 second".</summary>
    public static string Duration(double seconds)
    {
        if (seconds >= 60 && seconds % 60 == 0)
        {
            return Counted((seconds / 60).ToString("0", CultureInfo.InvariantCulture), "minute");
        }

        return Counted(Output.Seconds(seconds), "second");
    }

    private static string Counted(string number, string unit) =>
        number == "1" ? $"1 {unit}" : $"{number} {unit}s";

    [GeneratedRegex(@"\{\{([A-Za-z.]+)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^[ \t]*\{\{([#^/])([A-Za-z.]+)\}\}[ \t]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex SectionTag();

    /// <summary>A section tag: its kind (<c>#</c>, <c>^</c> or <c>/</c>) and its key.</summary>
    private readonly record struct Section(char Kind, string Key);
}
