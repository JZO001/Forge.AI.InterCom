using System.Globalization;
using Forge.AI.InterCom.Hosting;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Cli;

/// <summary>The reviewer's commands: respond, inbox, pending (plan, chapter 17).</summary>
internal static class ReviewerCommands
{
    private const string RespondUsage =
        "respond <request> --receipt <text> --progress <text> | --progress <text> | --renew [--progress <text>] | " +
        "--reply <file | ->";

    /// <summary>How long the inbox tries the publish lock in a round, and about how long it works under it: a moment,
    /// so that another publisher cannot hold up its look at new requests, and the inbox does not hold up another
    /// publisher (plan, chapter 17.4). Under the lock it is a scheduling frame, not a hard cap: it counts from after
    /// the look at the mailbox, and a file operation once started is not cut off (the reviewer, letter 91).</summary>
    private static readonly TimeSpan LockMoment = TimeSpan.FromMilliseconds(100);

    public static Task<int> RunAsync(Arguments arguments, Session session, CancellationToken cancellationToken) =>
        arguments.Command switch
        {
            "respond" => RespondAsync(arguments, session, cancellationToken),
            "inbox" => InboxAsync(arguments, session, cancellationToken),
            "pending" => PendingAsync(arguments, session, cancellationToken),
            _ => throw InterComException.WrongCall($"Unknown command '{arguments.Command}'."),
        };

    private enum RespondForm
    {
        Receipt,
        Progress,
        Renew,
        Reply,
    }

    /// <summary>
    /// The receipt (with the progress text), a new progress text, a renewed progress budget, or the final reply
    /// (plan, chapter 17.3). Everything is decided and written under the publish lock, after reading the mailbox again
    /// under it; a repeated call changes nothing (ALREADY, CLOSED).
    /// </summary>
    private static async Task<int> RespondAsync(Arguments arguments, Session session,
        CancellationToken cancellationToken)
    {
        var receipt = arguments.Value("receipt");
        var progress = arguments.Value("progress");
        var reply = arguments.Value("reply");
        var renew = arguments.Flag("renew");
        arguments.Done(1, 1, RespondUsage);
        var form = (receipt, progress, reply, renew) switch
        {
            ({ }, { }, null, false) => RespondForm.Receipt,
            (null, { }, null, false) => RespondForm.Progress,
            (null, _, null, true) => RespondForm.Renew,
            (null, null, { }, false) => RespondForm.Reply,
            _ => throw InterComException.WrongCall($"Usage: {RespondUsage}"),
        };
        if (receipt is not null && string.IsNullOrWhiteSpace(receipt))
        {
            throw InterComException.WrongCall("The receipt text is empty.");
        }

        if (progress is not null && string.IsNullOrWhiteSpace(progress))
        {
            throw InterComException.WrongCall("The progress text is empty.");
        }

        var requestName = arguments.Positional[0];
        if (LetterName.Parse(requestName) is null)
        {
            throw InterComException.WrongCall($"'{requestName}' is not a letter name.");
        }

        var body = form == RespondForm.Reply
            ? await ReadReplyAsync(session, reply!, cancellationToken).ConfigureAwait(false)
            : null;
        session.Mailbox.EnsureUsable();
        var request = await RequesterCommands.FindRequestAsync(session, requestName, cancellationToken)
            .ConfigureAwait(false);
        if (!session.IsRequestToMe(request))
        {
            throw InterComException.WrongCall(
                $"{requestName} is not a request of '{session.Other.Id}' to '{session.Me.Id}'.");
        }

        var notes = new ProgressNotes(session.Mailbox, session.Me.Id, session.Settings.Stuck);
        var time = session.Context.Time;
        (string Name, long Since)? held = null;
        while (true)
        {
            using (var heldLock = await session.Mailbox.LockAsync(cancellationToken).ConfigureAwait(false))
            {
                var letters = session.Mailbox.ReadLetters();
                var unreadable = session.OwnUnreadableAfter(letters, request);
                if (unreadable is null)
                {
                    var state = RequestState.Evaluate(request, letters, session.Times);
                    return await ActAsync(session, notes, heldLock, form, state, letters, receipt, progress, body,
                        cancellationToken).ConfigureAwait(false);
                }

                // An own letter after the request that cannot be read may be this request's receipt or reply: decide
                // nothing while it is there, and let go of the lock while waiting for it (plan, chapter 17.3). The hold
                // is measured on the monotonic clock: a correction of the system's clock neither ends nor stretches it
                // (the reviewer, letter 88).
                if (held?.Name != unreadable.FileName)
                {
                    held = (unreadable.FileName, time.GetTimestamp());
                }

                if (time.GetElapsedTime(held.Value.Since) >= session.Settings.Stuck)
                {
                    throw InterComException.Unusable("MAILBOX-ERROR",
                        $"{unreadable.Path} could not be read for {Output.Seconds(session.Settings.StuckSeconds)} " +
                        "s, so it is not sure whether the request is answered.");
                }
            }

            await Task.Delay(session.Settings.Poll, time, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<string> ReadReplyAsync(Session session, string reply,
        CancellationToken cancellationToken)
    {
        string body;
        if (reply == "-")
        {
            body = await session.Context.In.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var path = Path.GetFullPath(reply, session.CallerDirectory);
            body = File.Exists(path)
                ? await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)
                : throw InterComException.WrongCall($"No reply at {path}.");
        }

        return string.IsNullOrWhiteSpace(body) ? throw InterComException.WrongCall("The reply is empty.") : body;
    }

    private static async Task<int> ActAsync(Session session, ProgressNotes notes, FileLock heldLock, RespondForm form,
        RequestState state, IReadOnlyList<Letter> letters, string? receipt, string? progress, string? body,
        CancellationToken cancellationToken)
    {
        var request = state.Request;
        if (state.Reply is { } answer)
        {
            session.Line($"CLOSED {answer.FileName}");
            return ExitCodes.Done;
        }

        if (form is RespondForm.Progress or RespondForm.Renew && state.Receipt is null)
        {
            throw InterComException.WrongCall(
                $"{request.FileName} has no receipt yet: acknowledge it with --receipt <text> --progress <text>.");
        }

        var now = session.Context.Time.GetUtcNow();
        switch (form)
        {
            case RespondForm.Receipt:
            {
                if (state.Receipt is { } existing)
                {
                    session.Line($"ALREADY {existing.FileName}");
                    return ExitCodes.Done;
                }

                // The text first: an interruption before the receipt leaves a text that nothing uses without one.
                await notes.WriteAsync(heldLock, request.FileName, new ProgressNote(state.Progress.Count, progress!),
                    cancellationToken).ConfigureAwait(false);
                var letter = await session.Mailbox.PublishAsync(heldLock, session.Me.Id, session.Other.Id,
                    sent => LetterHeader.ForReceipt(request.Name, sent), receipt!, cancellationToken)
                    .ConfigureAwait(false);
                var late = letter.Header!.Sent > state.ReceiptWindowEnd ? " (late)" : string.Empty;
                session.Line($"SENT {letter.FileName} sent={Output.Time(letter.Header.Sent)}{late}");
                var after = RequestState.Evaluate(request, [.. letters, letter], session.Times);
                var note = await notes.ReadAsync(request.FileName, cancellationToken).ConfigureAwait(false);
                session.Line(OpenLine(session, after, [.. letters, letter], note, now));
                return ExitCodes.Done;
            }

            case RespondForm.Progress:
            {
                // A new text only: the budget's base stays, so a repeated call cannot extend (plan, chapter 17.8).
                // Without a note (a receipt written by hand), the budget counts from the receipt.
                var existing = await notes.ReadAsync(request.FileName, cancellationToken).ConfigureAwait(false);
                await notes.WriteAsync(heldLock, request.FileName, new ProgressNote(existing?.Base ?? 0, progress!),
                    cancellationToken).ConfigureAwait(false);
                session.Line($"PROGRESS-TEXT {request.FileName}");
                return ExitCodes.Done;
            }

            case RespondForm.Renew:
            {
                if (state.IsExpired(now))
                {
                    // A renewal cannot reopen a deadline that has passed.
                    session.Line($"OVERDUE {request.FileName} deadline={Output.Time(state.Deadline)}");
                    return ExitCodes.Done;
                }

                var existing = await notes.ReadAsync(request.FileName, cancellationToken).ConfigureAwait(false);
                var text = progress ?? existing?.Text ?? throw InterComException.WrongCall(
                    $"{request.FileName} has no progress text: renew it with --renew --progress <text>.");
                var renewed = new ProgressNote(state.Progress.Count, text);
                await notes.WriteAsync(heldLock, request.FileName, renewed, cancellationToken).ConfigureAwait(false);
                var left = renewed.Left(state.Progress.Count, session.Settings.ProgressLimit);
                session.Line(string.Create(CultureInfo.InvariantCulture,
                    $"RENEWED {request.FileName} progress-left={left}"));
                return ExitCodes.Done;
            }

            default:
            {
                var letter = await session.Mailbox.PublishAsync(heldLock, session.Me.Id, session.Other.Id,
                    sent => LetterHeader.ForReply(request.Name, sent), body!, cancellationToken).ConfigureAwait(false);
                var late = letter.Header!.Sent > state.Deadline ? " (late)" : string.Empty;
                session.Line($"SENT {letter.FileName} sent={Output.Time(letter.Header.Sent)}{late}");

                // The reply stands even if its note cannot go now: the inbox removes it later.
                notes.TryDelete(request.FileName);
                return ExitCodes.Done;
            }
        }
    }

    /// <summary>
    /// A request's line for the reviewer (plan, chapter 17.5): the stage and the live deadline as <c>status</c> shows
    /// them, and when a progress letter can really be sent next, with the budget left.
    /// </summary>
    private static string OpenLine(Session session, RequestState state, IReadOnlyList<Letter> letters,
        ProgressNote? note, DateTimeOffset now)
    {
        var line = $"OPEN {state.Request.FileName} {RequesterCommands.StageText(state, now)}" +
            (state.ReceiptLate ? " late-receipt" : string.Empty) + $" deadline={Output.Time(state.Deadline)}";
        var expired = state.IsExpired(now);
        if (expired)
        {
            line += " expired";
        }

        if (state.Receipt is not null)
        {
            if (note is null)
            {
                line += " no-progress-text";
            }
            else
            {
                var left = note.Left(state.Progress.Count, session.Settings.ProgressLimit);
                if (!expired && left > 0 && state.NextProgressDue is { } due)
                {
                    line += $" next-progress={Output.Time(due)}";
                }

                line += string.Create(CultureInfo.InvariantCulture, $" progress-left={left}");
            }
        }

        return session.OwnUnreadableAfter(letters, state.Request) is { } unreadable
            ? line + $" unreadable={unreadable.FileName}"
            : line;
    }

    private static async Task<int> PendingAsync(Arguments arguments, Session session,
        CancellationToken cancellationToken)
    {
        arguments.Done(0, 0, "pending");
        session.CheckMailbox();
        var running = WatcherSlot.Running(session.Mailbox.ParticipantFolder(session.Me.Id));
        session.Line(running is null ? "INBOX none" : $"INBOX running {running.Describe()}");

        var notes = new ProgressNotes(session.Mailbox, session.Me.Id, session.Settings.Stuck);
        var letters = session.Mailbox.ReadLetters();
        var now = session.Context.Time.GetUtcNow();
        var count = 0;
        foreach (var request in letters.Where(session.IsRequestToMe))
        {
            var state = RequestState.Evaluate(request, letters, session.Times);
            if (!state.IsOpen)
            {
                continue;
            }

            var note = await notes.ReadAsync(request.FileName, cancellationToken).ConfigureAwait(false);
            session.Line(OpenLine(session, state, letters, note, now));
            count++;
        }

        session.Line(string.Create(CultureInfo.InvariantCulture, $"PENDING {count}"));
        return ExitCodes.Done;
    }

    /// <summary>What an inbox run remembers, so that each line comes once.</summary>
    private sealed class InboxMemory
    {
        public HashSet<string> Requests { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Unmarked { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Overdue { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Skipped { get; } = new(StringComparer.Ordinal);

        /// <summary>Since when (the system's monotonic timestamp) a due point's publishing has been blocked.</summary>
        public Dictionary<string, long> Blocked { get; } = new(StringComparer.Ordinal);

        /// <summary>The number of the request whose progress letter the inbox worked on last: the next round goes on
        /// from the one after it.</summary>
        public int LastWorked { get; set; }

        /// <summary>The other side's unreadable letters, as <c>watch</c> keeps them.</summary>
        public Dictionary<string, long> Unreadable { get; } = new(StringComparer.Ordinal);

        /// <summary>Own letters after a request that cannot be read: since when (the session's monotonic timestamp),
        /// MaxValue once reported.</summary>
        public Dictionary<string, long> OwnUnreadable { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, (long Size, DateTime Written, long Since)> Settling { get; } =
            new(StringComparer.Ordinal);
    }

    /// <summary>
    /// The reviewer's watcher (plan, chapter 17.4). It runs until it is cancelled or replaced, or for
    /// <c>--minutes</c>. A round first reports what is new (REQUEST, NEW, UNREADABLE), then does the progress work,
    /// bounded, so a progress letter held up by a foreign handle cannot hold back a new request. It never writes a
    /// receipt or a reply: those are the model's (plan, chapter 2, item 8).
    /// </summary>
    private static async Task<int> InboxAsync(Arguments arguments, Session session, CancellationToken cancellationToken)
    {
        var minutes = arguments.Number("minutes");
        if (minutes > Settings.MaxDuration.TotalMinutes)
        {
            throw InterComException.WrongCall(string.Create(CultureInfo.InvariantCulture,
                $"--minutes {minutes}: at most {Settings.MaxDuration.TotalMinutes} (7 days)."));
        }

        var replace = arguments.Flag("replace");
        arguments.Done(0, 0, "inbox [--minutes N] [--replace]");
        session.CheckMailbox();
        var time = session.Context.Time;
        var (outcome, slot, other) = await WatcherSlot.ClaimAsync(session.Mailbox.ParticipantFolder(session.Me.Id),
            replace, session.Settings.Replace, session.Settings.Stuck, TimeProvider.System, cancellationToken)
            .ConfigureAwait(false);
        if (outcome == ClaimOutcome.Running)
        {
            session.Line($"RUNNING {other!.Describe()}");
            return ExitCodes.Done;
        }

        if (outcome == ClaimOutcome.Busy)
        {
            session.Line(other is null
                ? "BUSY the watch lock is held, and its holder does not say who it is"
                : $"BUSY {other.Describe()}: it did not let go in {Output.Seconds(session.Settings.ReplaceSeconds)} s");
            return ExitCodes.Unusable;
        }

        using (slot)
        {
            DateTimeOffset? until = minutes is null ? null : time.GetUtcNow() + TimeSpan.FromMinutes(minutes.Value);
            var end = until is null ? "stopped" : Output.Time(until.Value);
            session.Line($"WATCHING {session.Mailbox.Path} until {end} as {session.Me.Id}, " +
                $"instance {slot!.Instance.Id}");
            var notes = new ProgressNotes(session.Mailbox, session.Me.Id, session.Settings.Stuck);
            var memory = new InboxMemory();
            while (true)
            {
                if (slot.StopRequested())
                {
                    session.Line("REPLACED by a newer watcher");
                    return ExitCodes.Done;
                }

                var now = time.GetUtcNow();
                var letters = session.Mailbox.ReadLetters();
                await ReportNewAsync(session, letters, now, memory, cancellationToken).ConfigureAwait(false);
                await ProgressWorkAsync(session, notes, letters, now, memory, cancellationToken).ConfigureAwait(false);

                if (until is not null && now >= until)
                {
                    session.Line(string.Create(CultureInfo.InvariantCulture, $"TIMEOUT after {minutes} min"));
                    return ExitCodes.Done;
                }

                await Task.Delay(session.Settings.Poll, time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The first half of a round: the open requests (once per run), the requester's unmarked letters, and
    /// the letters that cannot be read.</summary>
    private static async Task ReportNewAsync(Session session, IReadOnlyList<Letter> letters, DateTimeOffset now,
        InboxMemory memory, CancellationToken cancellationToken)
    {
        RequesterCommands.ReportUnreadable(session, letters, after: 0, memory.Unreadable);
        foreach (var request in letters.Where(session.IsRequestToMe))
        {
            var state = RequestState.Evaluate(request, letters, session.Times);
            if (state.IsOpen && memory.Requests.Add(request.FileName))
            {
                var deadline = state.Stage(now) switch
                {
                    RequestStage.AwaitingReceipt => $" deadline={Output.Time(state.ReceiptWindowEnd)}",
                    RequestStage.NoReceipt => string.Empty,
                    _ => $" deadline={Output.Time(state.Deadline)}",
                };
                session.Line($"REQUEST {request.FileName} {RequesterCommands.StageText(state, now)}{deadline} " +
                    $"path={request.Path}");
            }
        }

        var read = await session.Mailbox.ReadMarksAsync(session.Me.Id, cancellationToken).ConfigureAwait(false);
        foreach (var letter in letters.Where(letter => letter.IsUnmarked && letter.Name.From == session.Other.Id &&
                     letter.Name.To == session.Me.Id && !read.Contains(letter.FileName) &&
                     !memory.Unmarked.Contains(letter.FileName)))
        {
            if (RequesterCommands.Settled(letter, session.Context.Time, session.Settings.Settle, memory.Settling))
            {
                memory.Unmarked.Add(letter.FileName);
                session.Line($"NEW {letter.FileName} path={letter.Path}");
            }
        }
    }

    /// <summary>
    /// The second half of a round (plan, chapters 4 and 17.4): the cleanup of an answered request's note, then what
    /// needs the publish lock, under one short try of it: the OVERDUE decisions and the due progress letters. Without
    /// the lock the round only picks the requests to look at: a reply published under the lock is out of sight until
    /// its rename, so a request is called overdue only from a look under the lock (the reviewer, letter 88). A taken
    /// lock leaves them all to the next round, after its look at new requests.
    /// </summary>
    private static async Task ProgressWorkAsync(Session session, ProgressNotes notes, IReadOnlyList<Letter> letters,
        DateTimeOffset now, InboxMemory memory, CancellationToken cancellationToken)
    {
        var candidates = new List<(Letter Request, DateTimeOffset? Due)>();
        foreach (var request in letters.Where(session.IsRequestToMe))
        {
            var state = RequestState.Evaluate(request, letters, session.Times);
            if (!state.IsOpen)
            {
                if (notes.Exists(request.FileName))
                {
                    notes.TryDelete(request.FileName);
                }
            }
            else if (state.Receipt is null)
            {
                // Nothing is due before the receipt.
            }
            else if (state.IsExpired(now))
            {
                if (!memory.Overdue.Contains(request.FileName))
                {
                    candidates.Add((request, null));
                }
            }
            else if (state.NextProgressDue is { } due && now >= due)
            {
                candidates.Add((request, due));
            }
        }

        if (candidates.Count == 0)
        {
            return;
        }

        using var heldLock = await session.Mailbox.TryLockAsync(LockMoment, cancellationToken).ConfigureAwait(false);
        if (heldLock is null)
        {
            foreach (var (request, due) in candidates.Where(candidate => candidate.Due is not null))
            {
                Blocked(session, request, due!.Value, "another publisher holds the publish lock", memory);
            }

            return;
        }

        await UnderLockAsync(session, notes, heldLock, candidates.Select(candidate => candidate.Request).ToList(),
            memory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The round's work under the publish lock, from one look at the mailbox under it. Every OVERDUE is decided first;
    /// then the due progress letters go in turn, from the request after the last one worked on, for about
    /// <see cref="LockMoment"/>: so a round does not hold up another publisher, and a request whose letter takes that
    /// long and fails does not keep the others waiting (the reviewer, letter 88). At least one is tried every round; a
    /// new one starts only within the frame, which counts from after the look.
    /// </summary>
    private static async Task UnderLockAsync(Session session, ProgressNotes notes, FileLock heldLock,
        IReadOnlyList<Letter> requests, InboxMemory memory, CancellationToken cancellationToken)
    {
        var letters = session.Mailbox.ReadLetters().ToList();
        var now = session.Context.Time.GetUtcNow();
        var due = new List<Letter>();
        foreach (var request in requests)
        {
            var state = RequestState.Evaluate(request, letters, session.Times);
            if (!state.IsOpen || state.Receipt is null)
            {
                continue;
            }

            // Not while an own letter after the request cannot be read: it may be the reply, and OVERDUE would say
            // that there is none, a progress letter would follow it.
            if (OwnLetterUnreadable(session, letters, request, memory))
            {
                continue;
            }

            if (state.IsExpired(now))
            {
                ReportOverdue(session, state, memory);
            }
            else if (state.NextProgressDue is { } dueNow && now >= dueNow)
            {
                due.Add(request);
            }
        }

        var started = TimeProvider.System.GetTimestamp();
        var tried = 0;
        foreach (var request in InTurn(due, memory.LastWorked))
        {
            if (tried > 0 && TimeProvider.System.GetElapsedTime(started) >= LockMoment)
            {
                break;
            }

            tried++;
            memory.LastWorked = request.Name.Number;
            if (await SendProgressAsync(session, notes, heldLock, request, letters, memory, cancellationToken)
                    .ConfigureAwait(false) is { } letter)
            {
                letters.Add(letter);
            }
        }
    }

    /// <summary>The due requests in turn: those after the last one worked on first, then the others.</summary>
    private static IEnumerable<Letter> InTurn(List<Letter> due, int lastWorked) =>
        due.Where(request => request.Name.Number > lastWorked)
            .Concat(due.Where(request => request.Name.Number <= lastWorked));

    private static void ReportOverdue(Session session, RequestState state, InboxMemory memory)
    {
        if (memory.Overdue.Add(state.Request.FileName))
        {
            session.Line($"OVERDUE {state.Request.FileName} deadline={Output.Time(state.Deadline)}");
        }
    }

    private static void Skip(Session session, Letter request, DateTimeOffset due, string reason, InboxMemory memory)
    {
        if (memory.Skipped.Add($"{request.FileName}|{due:O}"))
        {
            session.Line($"PROGRESS-SKIPPED {request.FileName} due={Output.Time(due)}: {reason}");
        }
    }

    /// <summary>
    /// One bounded attempt at a due progress letter, under the publish lock the round holds: one look at the note, one
    /// publishing attempt, and the time checked again. A blocked attempt is tried again in a later round, after the
    /// next look at new requests; one blocked for <c>stuckSeconds</c> is reported once (plan, chapter 17.4).
    /// </summary>
    /// <returns>The progress letter; null when none went out.</returns>
    private static async Task<Letter?> SendProgressAsync(Session session, ProgressNotes notes, FileLock heldLock,
        Letter request, IReadOnlyList<Letter> letters, InboxMemory memory, CancellationToken cancellationToken)
    {
        var state = RequestState.Evaluate(request, letters, session.Times);
        var now = session.Context.Time.GetUtcNow();
        if (state.NextProgressDue is not { } due || now < due)
        {
            return null;
        }

        if (state.IsExpired(now))
        {
            ReportOverdue(session, state, memory);
            return null;
        }

        // The guard on every attempt: a progress letter stamped after the deadline in force before it would extend
        // nothing, so it must not appear (plan, chapter 17.4). A stamp at the deadline is in time.
        var deadline = state.Deadline;
        var number = state.Progress.Count + 1;
        try
        {
            // One look at the note: a foreign handle on it must not hold the publish lock and the round.
            var note = await notes.ReadAsync(request.FileName, TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            if (note is null)
            {
                Skip(session, request, due, "no progress text", memory);
                return null;
            }

            if (note.Left(state.Progress.Count, session.Settings.ProgressLimit) <= 0)
            {
                Skip(session, request, due, "limit reached", memory);
                return null;
            }

            var letter = await session.Mailbox.PublishAsync(heldLock, session.Me.Id, session.Other.Id,
                sent => LetterHeader.ForProgress(request.Name, number, sent), note.Text,
                stamp => stamp.Sent <= deadline, TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            memory.Blocked.Remove(BlockedKey(request, due));
            if (letter is null)
            {
                ReportOverdue(session, state, memory);
                return null;
            }

            var after = RequestState.Evaluate(request, [.. letters, letter], session.Times);
            session.Line($"PROGRESS {letter.FileName} for {request.FileName} until {Output.Time(after.Deadline)}");
            return letter;
        }
        catch (InterComException exception) when (exception.ExitCode == ExitCodes.Unusable)
        {
            Blocked(session, request, due, exception.Message, memory);
            return null;
        }
    }

    private static string BlockedKey(Letter request, DateTimeOffset due) => $"{request.FileName}|{due:O}";

    /// <summary>A due point whose letter could not go: remembered from the first time, on the system's monotonic clock,
    /// and reported once when it has been blocked for <c>stuckSeconds</c>.</summary>
    private static void Blocked(Session session, Letter request, DateTimeOffset due, string reason,
        InboxMemory memory)
    {
        var key = BlockedKey(request, due);
        if (!memory.Blocked.TryGetValue(key, out var since))
        {
            memory.Blocked[key] = TimeProvider.System.GetTimestamp();
        }
        else if (TimeProvider.System.GetElapsedTime(since) >= session.Settings.Stuck)
        {
            Skip(session, request, due, $"blocked: {reason}", memory);
        }
    }

    /// <summary>Whether an own letter after the request cannot be read now; reported once after
    /// <c>stuckSeconds</c> on the session's monotonic clock, and forgotten once it can be read.</summary>
    private static bool OwnLetterUnreadable(Session session, IReadOnlyList<Letter> letters, Letter request,
        InboxMemory memory)
    {
        var stillUnreadable = letters.Where(letter => letter.Unreadable).Select(letter => letter.FileName)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var name in memory.OwnUnreadable.Keys.Where(name => !stillUnreadable.Contains(name)).ToList())
        {
            memory.OwnUnreadable.Remove(name);
        }

        var unreadable = session.OwnUnreadableAfter(letters, request);

        if (unreadable is null)
        {
            return false;
        }

        var time = session.Context.Time;
        if (!memory.OwnUnreadable.TryGetValue(unreadable.FileName, out var since))
        {
            memory.OwnUnreadable[unreadable.FileName] = time.GetTimestamp();
        }
        else if (since != long.MaxValue && time.GetElapsedTime(since) >= session.Settings.Stuck)
        {
            memory.OwnUnreadable[unreadable.FileName] = long.MaxValue;
            session.Line($"UNREADABLE {unreadable.FileName}: it could not be read for " +
                $"{Output.Seconds(session.Settings.StuckSeconds)} s, so no progress letter goes out for " +
                request.FileName);
        }

        return true;
    }
}
