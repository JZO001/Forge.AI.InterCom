using System.Globalization;
using System.Text.RegularExpressions;

namespace Forge.AI.InterCom.Protocol;

/// <summary>What a marked letter is.</summary>
internal enum LetterKind
{
    /// <summary>The requester's letter.</summary>
    Request,

    /// <summary>The reviewer's acknowledgment that it has the request.</summary>
    Receipt,

    /// <summary>The reviewer's progress letter: still working, one more reply time please.</summary>
    Progress,

    /// <summary>The reviewer's final answer; it closes the request.</summary>
    Reply,
}

/// <summary>
/// The first line of a marked letter: what it is, the request it answers, and when it was published. Every decision of
/// the protocol is made from <see cref="Sent"/>, never from the file's time or from when the other side noticed it.
/// </summary>
/// <example>
/// <code>
/// &lt;!-- forge-intercom: request sent=2026-12-12T10:00:00.0000000Z --&gt;
/// &lt;!-- forge-intercom: receipt 01_requester_to_reviewer.md sent=2026-12-12T10:00:24.4076526Z --&gt;
/// &lt;!-- forge-intercom: progress:1 01_requester_to_reviewer.md sent=2026-12-12T10:19:00.0000000Z --&gt;
/// &lt;!-- forge-intercom: reply 01_requester_to_reviewer.md sent=2026-12-12T10:22:05.0000000Z --&gt;
/// </code>
/// </example>
internal sealed partial record LetterHeader
{
    private const string SentFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    private const string RequestKind = "request";

    private LetterHeader(LetterKind kind, string? request, int progress, DateTimeOffset sent)
    {
        Kind = kind;
        Request = request;
        Progress = progress;
        Sent = sent.ToUniversalTime();
    }

    public LetterKind Kind { get; }

    /// <summary>The file name of the request this letter answers; null for a request.</summary>
    public string? Request { get; }

    /// <summary>The progress letter's number within its request, from 1; 0 for the other kinds.</summary>
    public int Progress { get; }

    /// <summary>When the letter was published, in UTC.</summary>
    public DateTimeOffset Sent { get; }

    public static LetterHeader ForRequest(DateTimeOffset sent) => new(LetterKind.Request, null, 0, sent);

    public static LetterHeader ForReceipt(LetterName request, DateTimeOffset sent) =>
        new(LetterKind.Receipt, request.FileName, 0, sent);

    public static LetterHeader ForProgress(LetterName request, int progress, DateTimeOffset sent)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(progress, 1);
        return new LetterHeader(LetterKind.Progress, request.FileName, progress, sent);
    }

    public static LetterHeader ForReply(LetterName request, DateTimeOffset sent) =>
        new(LetterKind.Reply, request.FileName, 0, sent);

    /// <summary>The header line, without a line break.</summary>
    public string Format()
    {
        var kind = Kind switch
        {
            LetterKind.Request => RequestKind,
            LetterKind.Receipt => "receipt",
            LetterKind.Progress => string.Create(CultureInfo.InvariantCulture, $"progress:{Progress}"),
            LetterKind.Reply => "reply",
            _ => throw new InvalidOperationException($"Unknown letter kind {Kind}."),
        };
        var request = Request is null ? string.Empty : " " + Request;
        var sent = Sent.UtcDateTime.ToString(SentFormat, CultureInfo.InvariantCulture);
        return $"<!-- forge-intercom: {kind}{request} sent={sent} -->";
    }

    /// <summary>
    /// Reads a letter's first line. Null when it is not a valid header: an unmarked letter, or a marked one whose
    /// header is malformed, which therefore counts for nothing. A byte order mark, surrounding white space and a
    /// trailing carriage return are tolerated.
    /// </summary>
    public static LetterHeader? Parse(string? line)
    {
        if (line is null)
        {
            return null;
        }

        var match = Pattern().Match(line.Trim().TrimStart('\uFEFF').Trim());
        if (!match.Success)
        {
            return null;
        }

        if (!DateTimeOffset.TryParseExact(
                match.Groups["sent"].Value,
                SentFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var sent))
        {
            return null;
        }

        var requestGroup = match.Groups["request"];
        var request = requestGroup.Success ? requestGroup.Value : null;
        var kind = match.Groups["kind"].Value;
        if (kind == RequestKind)
        {
            return request is null ? ForRequest(sent) : null;
        }

        var requestName = request is null ? null : LetterName.Parse(request);
        if (requestName is null)
        {
            return null;
        }

        if (kind.StartsWith("progress:", StringComparison.Ordinal))
        {
            return int.TryParse(match.Groups["progress"].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                out var progress) && progress >= 1
                ? ForProgress(requestName, progress, sent)
                : null;
        }

        return kind == "receipt" ? ForReceipt(requestName, sent) : ForReply(requestName, sent);
    }

    [GeneratedRegex(
        @"^<!--\s*forge-intercom:\s*(?<kind>request|receipt|reply|progress:(?<progress>[0-9]{1,9}))" +
        @"(?:\s+(?<request>[0-9]{2,9}_\S+?\.md))?\s+sent=(?<sent>\S+)\s*-->\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
