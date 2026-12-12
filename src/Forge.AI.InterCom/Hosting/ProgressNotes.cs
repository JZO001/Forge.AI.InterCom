using System.Globalization;
using System.Text;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// The reviewer's registered progress text for one request, with its budget's base (plan, chapters 17.7 and 17.8): the
/// number of valid progress letters when the receipt was published or the budget renewed. Every valid progress letter
/// after the base uses one up.
/// </summary>
internal sealed record ProgressNote(int Base, string Text)
{
    private const string BasePrefix = "base=";

    /// <summary>How many progress letters the inbox may still send on its own.</summary>
    public int Left(int validProgress, int limit) => Math.Max(0, limit - Math.Max(0, validProgress - Base));

    public string Format() => string.Create(CultureInfo.InvariantCulture, $"{BasePrefix}{Base}\n{Text}");

    /// <summary>Reads a note; null when it is not one (then the inbox has no text, and says so).</summary>
    public static ProgressNote? Parse(string content)
    {
        var newline = content.IndexOf('\n', StringComparison.Ordinal);
        var first = newline < 0 ? content : content[..newline];
        return first.StartsWith(BasePrefix, StringComparison.Ordinal) &&
            int.TryParse(first.AsSpan(BasePrefix.Length).TrimEnd('\r'), NumberStyles.None,
                CultureInfo.InvariantCulture, out var number) && newline >= 0 &&
            content[(newline + 1)..] is { Length: > 0 } text
            ? new ProgressNote(number, text)
            : null;
    }
}

/// <summary>
/// The reviewer's progress notes, one file per request in <c>.intercom/&lt;reviewer&gt;/progress/</c>. A note is
/// written whole, by a temporary file and a rename, under the publish lock, so its text and its base change together.
/// It is not protocol state: without a published receipt it is never used.
/// </summary>
internal sealed class ProgressNotes
{
    /// <summary>The notes' folder in the reviewer's state folder.</summary>
    public const string FolderName = "progress";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _folder;
    private readonly TimeSpan _stuck;

    public ProgressNotes(Mailbox mailbox, string reviewerId, TimeSpan stuck)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        _folder = Path.Combine(mailbox.ParticipantFolder(reviewerId), FolderName);
        _stuck = stuck;
    }

    private string PathOf(string request) => Path.Combine(_folder, request);

    /// <summary>Whether a temporary file's stem (<see cref="Temporaries"/>) is a note's: the request's letter name
    /// and a dot. Such a file is written under the publish lock, so only a holder of the lock removes it.</summary>
    public static bool IsTemporaryStem(string stem) =>
        stem.EndsWith('.') && LetterName.Parse(stem[..^1]) is not null;

    public bool Exists(string request) => File.Exists(PathOf(request));

    /// <summary>The request's note, null when there is none. A foreign handle is waited for, at most
    /// <c>stuckSeconds</c>.</summary>
    public Task<ProgressNote?> ReadAsync(string request, CancellationToken cancellationToken) =>
        ReadAsync(request, _stuck, cancellationToken);

    /// <summary>The request's note, a foreign handle waited for at most <paramref name="stuck"/>: zero for the
    /// inbox, which tries again in its next round instead of holding the publish lock (plan, chapter 17.4).</summary>
    public async Task<ProgressNote?> ReadAsync(string request, TimeSpan stuck, CancellationToken cancellationToken)
    {
        string? content = null;
        var path = PathOf(request);
        await FileRetry.RunAsync(() =>
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: true);
                content = reader.ReadToEnd();
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                content = null;
            }
        }, stuck, $"{path} could not be read", cancellationToken).ConfigureAwait(false);
        return content is null ? null : ProgressNote.Parse(content);
    }

    /// <summary>Writes the request's note whole. The caller holds the publish lock.</summary>
    public async Task WriteAsync(FileLock heldLock, string request, ProgressNote note,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(heldLock);
        ArgumentNullException.ThrowIfNull(note);
        Directory.CreateDirectory(_folder);
        var path = PathOf(request);
        var temporary = Path.Combine(_folder, Temporaries.Name(request + "."));
        var moved = false;
        try
        {
            await File.WriteAllTextAsync(temporary, note.Format(), Utf8NoBom, cancellationToken).ConfigureAwait(false);
            await FileRetry.RunAsync(() => File.Move(temporary, path, overwrite: true), _stuck,
                $"{path} could not be written", cancellationToken).ConfigureAwait(false);
            moved = true;
        }
        finally
        {
            if (!moved)
            {
                TryDeleteFile(temporary);
            }
        }
    }

    /// <summary>Removes the request's note; false when a handle holds it now (the inbox removes it later).</summary>
    public bool TryDelete(string request) => TryDeleteFile(PathOf(request));

    private static bool TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
