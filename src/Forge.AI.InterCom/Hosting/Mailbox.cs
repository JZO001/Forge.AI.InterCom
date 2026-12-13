using System.Text;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// The guard of a publish (plan, chapter 17.4): <see cref="Accept"/> refuses an attempt by its stamp, and a foreign
/// handle may hold up an attempt's rename for <see cref="Stuck"/> at most.
/// </summary>
internal sealed record PublishGuard(Func<LetterHeader, bool> Accept, TimeSpan Stuck);

/// <summary>
/// The mailbox folder: the letters, and the tool's own state in its <c>.intercom</c> subfolder. Letters are published
/// under the shared publish lock, with a temporary name and a rename that never overwrites, so the other side never
/// sees half a letter and two writers never take the same number.
/// </summary>
internal sealed class Mailbox
{
    public const string StateFolderName = ".intercom";

    /// <summary>The prefix of the line that says the mailbox cannot be used.</summary>
    private const string MailboxError = "MAILBOX-ERROR";

    private const string ProbeStem = "probe-";
    private const string PublishStem = "publish-";
    private const string ReadmeStem = "readme-";

    /// <summary>The mailbox's own description, written by <c>init</c> (plan, chapter 18.7).</summary>
    public const string ReadmeFileName = "README.md";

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
        var probe = System.IO.Path.Combine(StateFolder, Temporaries.Name(ProbeStem));
        Try("write", () =>
        {
            Directory.CreateDirectory(StateFolder);
            File.WriteAllText(probe, "probe", Utf8NoBom);
        });
        Try("read", () =>
        {
            _ = File.ReadAllText(probe);
            _ = Directory.EnumerateFiles(Path).Take(1).ToList();
        });
        Try("write", () => File.Delete(probe));

        // A probe is written without a lock: only one older than stuckSeconds, which no live writer's ever is, is a
        // killed process's.
        Temporaries.RemoveLeftovers(StateFolder, stem => stem == ProbeStem, _stuck);
    }

    /// <summary>One step of the probe: a failure makes the mailbox unusable, and the line names the step.</summary>
    private void Try(string step, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw InterComException.Unusable(MailboxError, $"{Path} {step}: {exception.Message}", exception);
        }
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

    /// <summary>Tries the shared publish lock for a moment only; null when another publisher holds it now. The
    /// reviewer's inbox uses it, so that a publisher holding the lock cannot hold up its look at new requests (plan,
    /// chapter 17.4).</summary>
    public async Task<FileLock?> TryLockAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(StateFolder);
        return await FileLock.AcquireAsync(System.IO.Path.Combine(StateFolder, "publish.lock"), wait,
            TimeProvider.System, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Takes the shared publish lock, under which letters are published and read marks written; a lock that
    /// stays taken for <c>stuckSeconds</c> makes the mailbox unusable.</summary>
    public async Task<FileLock> LockAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(StateFolder);
        var path = System.IO.Path.Combine(StateFolder, "publish.lock");
        return await FileLock.AcquireAsync(path, _stuck, TimeProvider.System, cancellationToken)
                .ConfigureAwait(false) ??
            throw InterComException.Unusable(MailboxError,
                $"{path}: the publish lock stayed taken for {Output.Seconds(_stuck.TotalSeconds)} s.");
    }

    /// <summary>A test's look at the moment an attempt's body is on disk, before its stamp is taken.</summary>
    internal Action? AfterBodyWritten { get; init; }

    /// <summary>
    /// Publishes a letter. The caller holds the publish lock and has checked, under it, that the letter may be
    /// published. The next number is chosen, the file written under a temporary name, stamped and renamed into place;
    /// a number taken meanwhile by a file outside the lock moves the letter to the next one.
    /// </summary>
    public async Task<Letter> PublishAsync(FileLock heldLock, string from, string to,
        Func<DateTimeOffset, LetterHeader> header, string body, CancellationToken cancellationToken) =>
        await PublishAsync(heldLock, from, to, header, body, guard: null, cancellationToken)
            .ConfigureAwait(false) ??
        throw new InvalidOperationException("A letter without a guard cannot be refused.");

    /// <summary>
    /// Publishes a letter, as above, with a guard on every attempt's stamp: an attempt whose stamp the guard's
    /// <see cref="PublishGuard.Accept"/> refuses is not published, and the result is null (plan, chapter 17.4: a
    /// progress letter stamped after the deadline in force would extend nothing, so it must not appear). A foreign
    /// handle may hold up an attempt's rename for the guard's <see cref="PublishGuard.Stuck"/>, without a guard for
    /// <c>stuckSeconds</c>; then the mailbox counts as unusable.
    /// </summary>
    public async Task<Letter?> PublishAsync(FileLock heldLock, string from, string to,
        Func<DateTimeOffset, LetterHeader> header, string body, PublishGuard? guard,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(heldLock);
        ArgumentNullException.ThrowIfNull(body);
        var accept = guard?.Accept;
        var stuck = guard?.Stuck ?? _stuck;
        RemoveLockedLeftovers();
        var content = Utf8NoBom.GetBytes("\n\n" + body.TrimStart('\uFEFF'));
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

            // A hand-written file may have taken the number meanwhile, in either direction: look again. A refused
            // stamp ends the attempt as a taken number does: nothing is renamed, and its temporary file goes.
            var refused = false;
            var stamped = await PlaceAsync(
                () => System.IO.Path.Combine(StateFolder, Temporaries.Name(PublishStem)),
                temporary =>
                {
                    var stamp = WriteStamped(temporary, header, content);
                    refused = accept is not null && !accept(stamp);
                    return stamp;
                },
                target, () => refused || NumberTaken(number), stuck, cancellationToken).ConfigureAwait(false);
            if (refused)
            {
                return null;
            }

            if (stamped is not null)
            {
                return new Letter(name, stamped, target);
            }
        }

        throw InterComException.Unusable(MailboxError, $"{Path}: no free letter number to publish under.");
    }

    /// <summary>
    /// Writes an attempt's temporary file: the header with a placeholder time and the body first, then the stamp, taken
    /// right before the rename and written into the header in place (plan, chapter 17.6; the reviewer, letters 79 and
    /// 82). So the stamp is the moment before the letter appears, however long the body took to write. The header has
    /// a fixed width for a given kind and request: the time always has seven decimals and a four-digit year.
    /// </summary>
    private LetterHeader WriteStamped(string temporary, Func<DateTimeOffset, LetterHeader> header, byte[] content)
    {
        var placeholder = Utf8NoBom.GetBytes(header(_time.GetUtcNow()).Format());
        using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(placeholder);
        stream.Write(content);
        stream.Flush();
        AfterBodyWritten?.Invoke();
        var stamp = header(_time.GetUtcNow());
        var line = Utf8NoBom.GetBytes(stamp.Format());
        if (line.Length != placeholder.Length)
        {
            throw new InvalidOperationException("A header changed its width between two stamps.");
        }

        stream.Position = 0;
        stream.Write(line);
        return stamp;
    }

    /// <summary>
    /// Puts a file into place by a rename that never overwrites. Every attempt stamps and writes a fresh temporary
    /// file right before its rename (plan, chapter 5), so the publish time is the successful attempt's, never an
    /// earlier one's: a rename held up past a deadline by another handle (a scanner, a sync client holding the
    /// temporary file) publishes a late letter, not one dated before the deadline (the reviewer, letter 76). Such a
    /// handle is waited for, at most <paramref name="stuck"/> on the system's monotonic clock; then the mailbox counts
    /// as unusable.
    /// </summary>
    /// <returns>The successful attempt's stamp; null when the number turned out to be taken, by a file outside the
    /// lock, before or during an attempt. No temporary file of a failed attempt is left, unless a handle holds it (the
    /// next publish removes it).</returns>
    internal static async Task<TStamp?> PlaceAsync<TStamp>(Func<string> newTemporary, Func<string, TStamp> write,
        string target, Func<bool> taken, TimeSpan stuck, CancellationToken cancellationToken)
        where TStamp : class
    {
        var started = TimeProvider.System.GetTimestamp();
        while (!taken())
        {
            var temporary = newTemporary();
            var moved = false;
            try
            {
                var stamp = write(temporary);

                // The number is looked at again right before the rename (invariant 4): a hand-written file may have
                // taken it while this attempt was written.
                if (taken())
                {
                    return null;
                }

                File.Move(temporary, target, overwrite: false);
                moved = true;
                return stamp;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Taken meanwhile: the loop's look says so. Otherwise a handle holds the temporary file.
                if (!taken() && TimeProvider.System.GetElapsedTime(started) >= stuck)
                {
                    throw InterComException.Unusable(MailboxError,
                        $"{target} could not be published for {Output.Seconds(stuck.TotalSeconds)} s: " +
                        exception.Message, exception);
                }
            }
            finally
            {
                if (!moved)
                {
                    TryDelete(temporary);
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(15), cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>Whether a letter with this number is in the folder, in either direction.</summary>
    private bool NumberTaken(int number) => Directory.EnumerateFiles(Path, "*.md")
        .Any(file => LetterName.Parse(System.IO.Path.GetFileName(file))?.Number == number);

    /// <summary>
    /// The letters a participant has marked read, read without blocking a writer of the marks. A foreign handle that
    /// holds the file for a moment is waited for, at most <c>stuckSeconds</c>.
    /// </summary>
    public async Task<HashSet<string>> ReadMarksAsync(string participant, CancellationToken cancellationToken)
    {
        var marks = new HashSet<string>(StringComparer.Ordinal);
        var file = System.IO.Path.Combine(ParticipantFolder(participant), "read");
        await FileRetry.RunAsync(() =>
        {
            marks.Clear();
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
        }, _stuck, $"{file} could not be read", cancellationToken).ConfigureAwait(false);
        return marks;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Held this moment: a leftover, which the next publish removes under the lock.
        }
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
        var known = await ReadMarksAsync(participant, cancellationToken).ConfigureAwait(false);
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
    /// Removes what a killed process left of the files written under the publish lock: a publish's temporary file, and
    /// a progress note's in each participant's progress folder. The caller holds the lock, so no live writer can have
    /// one, however old it is (the reviewer, letter 88). Only the tool's own names, in the folders it writes them to.
    /// </summary>
    private void RemoveLockedLeftovers()
    {
        Temporaries.RemoveLeftovers(StateFolder, stem => stem is PublishStem or ReadmeStem);
        foreach (var participant in Directory.EnumerateDirectories(StateFolder))
        {
            Temporaries.RemoveLeftovers(System.IO.Path.Combine(participant, ProgressNotes.FolderName),
                ProgressNotes.IsTemporaryStem);
        }
    }

    /// <summary>
    /// Writes the mailbox's <c>README.md</c> (plan, chapter 18.7). The caller holds the publish lock, which also keeps
    /// two <c>init</c> runs of two worktrees apart. Only a file whose first line is the tool's marker is replaced, and
    /// only when its text differs; a person's file, or a folder in its place, is left alone.
    /// </summary>
    /// <returns>The output word (<c>WROTE</c>, <c>UPDATED</c>, <c>UNCHANGED</c>, <c>KEPT</c>) and, for <c>KEPT</c>,
    /// why.</returns>
    public async Task<(string Word, string? Reason)> WriteReadmeAsync(FileLock heldLock, string text,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(heldLock);
        ArgumentNullException.ThrowIfNull(text);
        var path = System.IO.Path.Combine(Path, ReadmeFileName);
        var existing = await GeneratedFiles.LookAsync(path, _stuck, cancellationToken).ConfigureAwait(false);
        switch (existing.Kind)
        {
            case DiskKind.Folder:
                return ("KEPT", "a folder is in its place");
            case DiskKind.NotUtf8:
                return ("KEPT", "not written by forge-intercom");
            // A file is always looked at with its text; one without it would not be the tool's either.
            case DiskKind.File when existing.Text is not { } current || !IsTheTools(current):
                return ("KEPT", "not written by forge-intercom");
            case DiskKind.File when existing.Text == GeneratedFiles.Normalise(text):
                return ("UNCHANGED", null);
        }

        Directory.CreateDirectory(StateFolder);
        var temporary = System.IO.Path.Combine(StateFolder, Temporaries.Name(ReadmeStem));
        var moved = false;
        try
        {
            await File.WriteAllTextAsync(temporary, text, Utf8NoBom, cancellationToken).ConfigureAwait(false);
            var replace = existing.Kind == DiskKind.File;
            var changed = false;
            await FileRetry.RunAsync(() =>
            {
                // Again before every attempt (the reviewer, letter 105): a person may take the README over (remove
                // the marker) or write one while a foreign handle holds the rename back.
                var now = GeneratedFiles.LookOnce(path);
                if (now.Kind != existing.Kind || now.Hash != existing.Hash)
                {
                    changed = true;
                    return;
                }

                File.Move(temporary, path, replace);
                moved = true;
            }, _stuck, $"{path} could not be written", cancellationToken).ConfigureAwait(false);
            if (changed)
            {
                return ("KEPT", "changed while init ran");
            }

            return (replace ? "UPDATED" : "WROTE", null);
        }
        finally
        {
            if (!moved)
            {
                TryDelete(temporary);
            }
        }
    }

    /// <summary>Whether a normalised README text is the tool's: its whole first line is the marker (the reviewer,
    /// letter 111), so a first line that only starts with it is a person's.</summary>
    private static bool IsTheTools(string text)
    {
        var end = text.IndexOf('\n', StringComparison.Ordinal);
        return (end < 0 ? text : text[..end]) == Templates.ReadmeMarker;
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
