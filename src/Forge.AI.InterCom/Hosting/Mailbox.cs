using System.Text;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// The mailbox folder: the letters, and the tool's own state in its <c>.intercom</c> subfolder. Letters are published
/// under the shared publish lock, with a temporary name and a rename that never overwrites, so the other side never
/// sees half a letter and two writers never take the same number.
/// </summary>
internal sealed class Mailbox
{
    public const string StateFolderName = ".intercom";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly TimeProvider _time;
    private readonly TimeSpan _stuck;

    /// <param name="path">The mailbox folder.</param>
    /// <param name="time">The clock that stamps the publish times.</param>
    /// <param name="stuck">How long the publish lock may stay taken before the mailbox counts as unusable.</param>
    public Mailbox(string path, TimeProvider time, TimeSpan? stuck = null)
    {
        Path = path;
        _time = time;
        _stuck = stuck ?? TimeSpan.FromSeconds(30);
    }

    public string Path { get; }

    public string StateFolder => System.IO.Path.Combine(Path, StateFolderName);

    /// <summary>The folder of one participant's own state: its read marks and its watcher's files.</summary>
    public string ParticipantFolder(string id) => System.IO.Path.Combine(StateFolder, id);

    /// <summary>
    /// Creates the mailbox if it is not there yet, and tries reading and writing in it with a temporary file. A
    /// sandbox, a missing permission or a wrong path shows here, at the first command, not at the first letter.
    /// </summary>
    public void EnsureUsable()
    {
        var step = "write";
        try
        {
            Directory.CreateDirectory(StateFolder);
            var probe = System.IO.Path.Combine(StateFolder, $"probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "probe", Utf8NoBom);
            step = "read";
            _ = File.ReadAllText(probe);
            _ = Directory.EnumerateFiles(Path).Take(1).ToList();
            step = "write";
            File.Delete(probe);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw InterComException.Unusable("MAILBOX-ERROR", $"{Path} {step}: {exception.Message}", exception);
        }

        RemoveLeftovers(holdingPublishLock: false);
    }

    /// <summary>The letters in the folder, by number. A file that is not a letter (the README) is left out.</summary>
    public IReadOnlyList<Letter> ReadLetters()
    {
        var letters = new List<Letter>();
        foreach (var file in Directory.EnumerateFiles(Path, "*.md"))
        {
            var name = LetterName.Parse(System.IO.Path.GetFileName(file));
            if (name is null)
            {
                continue;
            }

            var (line, readable) = FirstLine(file);
            letters.Add(new Letter(name, LetterHeader.Parse(line), file, Unreadable: !readable));
        }

        return letters.OrderBy(letter => letter.Name.Number).ThenBy(letter => letter.FileName, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Takes the shared publish lock, under which letters are published and read marks written; a lock that
    /// stays taken for <c>stuckSeconds</c> makes the mailbox unusable.</summary>
    public async Task<FileLock> LockAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(StateFolder);
        var path = System.IO.Path.Combine(StateFolder, "publish.lock");
        return await FileLock.AcquireAsync(path, _stuck, TimeProvider.System, cancellationToken)
                .ConfigureAwait(false) ??
            throw InterComException.Unusable("MAILBOX-ERROR",
                $"{path}: the publish lock stayed taken for {Output.Seconds(_stuck.TotalSeconds)} s.");
    }

    /// <summary>
    /// Publishes a letter. The caller holds the publish lock and has checked, under it, that the letter may be
    /// published. The next number is chosen, the publish time stamped, the file written under a temporary name and
    /// renamed into place; a number taken meanwhile by a file outside the lock moves the letter to the next one.
    /// </summary>
    public Letter Publish(FileLock heldLock, string from, string to, Func<DateTimeOffset, LetterHeader> header,
        string body)
    {
        ArgumentNullException.ThrowIfNull(heldLock);
        RemoveLeftovers(holdingPublishLock: true);
        var number = ReadLetters().Select(letter => letter.Name.Number).DefaultIfEmpty(0).Max() + 1;
        for (var attempt = 0; attempt < 100; attempt++, number++)
        {
            if (number > LetterName.MaxNumber)
            {
                break;
            }

            var name = new LetterName(number, from, to);
            var target = System.IO.Path.Combine(Path, name.FileName);
            if (NumberTaken(number))
            {
                continue;
            }

            var stamped = header(_time.GetUtcNow());
            var temporary = System.IO.Path.Combine(StateFolder, $"publish-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temporary, stamped.Format() + "\n\n" + body.TrimStart('\uFEFF'), Utf8NoBom);
            try
            {
                // A hand-written file may have taken the number meanwhile, in either direction: look again.
                if (!NumberTaken(number))
                {
                    File.Move(temporary, target, overwrite: false);
                    return new Letter(name, stamped, target);
                }
            }
            catch (IOException) when (File.Exists(target))
            {
                // Taken by a file outside the lock between the look and the rename: the next number.
            }

            File.Delete(temporary);
        }

        throw InterComException.Unusable("MAILBOX-ERROR", $"{Path}: no free letter number to publish under.");
    }

    /// <summary>Whether a letter with this number is in the folder, in either direction.</summary>
    private bool NumberTaken(int number) => Directory.EnumerateFiles(Path, "*.md")
        .Any(file => LetterName.Parse(System.IO.Path.GetFileName(file))?.Number == number);

    /// <summary>The letters a participant has marked read, read without blocking a writer of the marks.</summary>
    public HashSet<string> ReadMarks(string participant)
    {
        var marks = new HashSet<string>(StringComparer.Ordinal);
        var file = System.IO.Path.Combine(ParticipantFolder(participant), "read");
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: true);
            while (reader.ReadLine() is { } line)
            {
                if (line.Trim() is { Length: > 0 } name)
                {
                    marks.Add(name);
                }
            }
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            // Nothing marked yet.
        }

        return marks;
    }

    /// <summary>
    /// Marks letters read for a participant. The caller holds the publish lock, so two markers never write at once;
    /// a reader or another handle that has the file open for a moment is waited for.
    /// </summary>
    public async Task MarkReadAsync(FileLock heldLock, string participant, IEnumerable<string> fileNames,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(heldLock);
        var folder = ParticipantFolder(participant);
        Directory.CreateDirectory(folder);
        var known = ReadMarks(participant);
        var added = fileNames.Where(known.Add).ToList();
        if (added.Count == 0)
        {
            return;
        }

        var file = System.IO.Path.Combine(folder, "read");
        var bytes = Utf8NoBom.GetBytes(string.Concat(added.Select(name => name + "\n")));
        await FileRetry.RunAsync(() =>
        {
            using var stream = new FileStream(file, FileMode.Append, FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete);
            stream.Write(bytes);
        }, _stuck, $"{file} could not be written", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes the temporary files a killed process left behind. A publish's own is removed under the publish lock,
    /// where no other publish can be writing one; the others (a probe, a watcher's instance or stop request) only once
    /// they are older than <c>stuckSeconds</c>, which no live writer's ever is. A file time decides here, not a
    /// protocol question.
    /// </summary>
    private void RemoveLeftovers(bool holdingPublishLock)
    {
        var tooOld = DateTime.UtcNow - _stuck;
        var candidates = Directory.EnumerateFiles(StateFolder, "*.tmp")
            .Concat(Directory.EnumerateDirectories(StateFolder)
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*.tmp")));
        foreach (var file in candidates)
        {
            var publishTemporary = System.IO.Path.GetFileName(file).StartsWith("publish-", StringComparison.Ordinal) &&
                System.IO.Path.GetDirectoryName(file) == StateFolder;
            try
            {
                if (publishTemporary ? holdingPublishLock : File.GetLastWriteTimeUtc(file) < tooOld)
                {
                    File.Delete(file);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // In use or gone: the next look tries again.
            }
        }
    }

    /// <summary>A file's first line, read while others may write or rename it; not readable if it fails now.</summary>
    private static (string? Line, bool Readable) FirstLine(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: true);
            return (reader.ReadLine(), true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, false);
        }
    }
}
