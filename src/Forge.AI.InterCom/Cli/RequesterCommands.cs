using System.Globalization;
using Forge.AI.InterCom.Hosting;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Cli;

/// <summary>The requester's commands: send, wait, watch, status, read, next (plan, chapter 6).</summary>
internal static class RequesterCommands
{
    /// <summary>How long <c>status</c> tries the publish lock before it says <c>QUIET</c>: a moment, as long as the
    /// watcher slot's look (chapter 6); a one-shot command can wait that long for a publisher to finish.</summary>
    private static readonly TimeSpan QuietMoment = TimeSpan.FromSeconds(1);

    public static Task<int> RunAsync(Arguments arguments, Session session, CancellationToken cancellationToken) =>
        arguments.Command switch
        {
            "send" => SendAsync(arguments, session, cancellationToken),
            "wait" => WaitCommandAsync(arguments, session, cancellationToken),
            "watch" => WatchAsync(arguments, session, cancellationToken),
            "status" => StatusAsync(arguments, session, cancellationToken),
            "read" => ReadAsync(arguments, session, cancellationToken),
            "next" => Task.FromResult(Next(arguments, session)),
            _ => throw InterComException.WrongCall($"Unknown command '{arguments.Command}'."),
        };

    private static async Task<int> SendAsync(Arguments arguments, Session session, CancellationToken cancellationToken)
    {
        var wait = arguments.Flag("wait");
        arguments.Done(1, 1, "send <draft | -> [--wait]");
        var draft = arguments.Positional[0];
        string body;
        if (draft == "-")
        {
            body = await session.Context.In.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var path = Path.GetFullPath(draft, session.CallerDirectory);
            body = File.Exists(path)
                ? await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)
                : throw InterComException.WrongCall($"No draft at {path}.");
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            throw InterComException.WrongCall("The draft is empty.");
        }

        session.Mailbox.EnsureUsable();
        Letter letter;
        using (var held = await session.Mailbox.LockAsync(cancellationToken).ConfigureAwait(false))
        {
            letter = await session.Mailbox.PublishAsync(held, session.Me.Id, session.Other.Id,
                LetterHeader.ForRequest, body, cancellationToken).ConfigureAwait(false);
        }

        session.Line($"SENT {letter.FileName} sent={Output.Time(letter.Header!.Sent)}");
        return wait
            ? await WaitAsync(session, letter.FileName, cancellationToken).ConfigureAwait(false)
            : ExitCodes.Done;
    }

    private static Task<int> WaitCommandAsync(Arguments arguments, Session session, CancellationToken cancellationToken)
    {
        arguments.Done(1, 1, "wait <request>");
        return WaitAsync(session, arguments.Positional[0], cancellationToken);
    }

    /// <summary>
    /// Waits for a request's answer: a WAITING line at once, and one line at the end: REPLY, NO-RECEIPT or NO-REPLY.
    /// RECEIPT and PROGRESS lines come as the letters appear, ALSO for other letters of the reviewer meanwhile. The
    /// decision rests on the publish times only (<see cref="RequestState.Decide"/>); before a negative one the mailbox
    /// is read again under the publish lock, so every letter published before the deadline is seen.
    /// </summary>
    private static async Task<int> WaitAsync(Session session, string requestName, CancellationToken cancellationToken)
    {
        var mailbox = session.Mailbox;
        var request = await FindRequestAsync(session, requestName, cancellationToken).ConfigureAwait(false);
        if (!session.IsMyRequest(request))
        {
            throw InterComException.WrongCall(
                $"{requestName} is not a request of '{session.Me.Id}' to '{session.Other.Id}'.");
        }

        var letters = mailbox.ReadLetters();
        var atStart = letters.Select(letter => letter.FileName).ToHashSet(StringComparer.Ordinal);
        var reported = new HashSet<string>(StringComparer.Ordinal);
        var time = session.Context.Time;
        (string Name, long Since)? unreadable = null;
        session.Line($"WAITING {requestName}");
        while (true)
        {
            var state = RequestState.Evaluate(request, letters, session.Times);
            Report(session, state, letters, atStart, reported);
            var decision = state.Decide(time.GetUtcNow());
            if (decision == WaitDecision.Pending && state.NextDecision - time.GetUtcNow() > Settings.MaxDuration)
            {
                // No wait without an end (invariant 8): a hand-written header with a far-off time would hold it for
                // years, since the deadline arithmetic stops at the calendar's end instead of failing.
                throw InterComException.WrongCall(string.Create(CultureInfo.InvariantCulture,
                    $"{requestName}: its next decision, {Output.Time(state.NextDecision)}, is more than " +
                    $"{Settings.MaxDuration.TotalDays} days away; a header with a far-off time?"));
            }

            if (decision is WaitDecision.NoReceipt or WaitDecision.NoReply)
            {
                using (await mailbox.LockAsync(cancellationToken).ConfigureAwait(false))
                {
                    letters = mailbox.ReadLetters();
                }

                state = RequestState.Evaluate(request, letters, session.Times);
                Report(session, state, letters, atStart, reported);
                decision = state.Decide(time.GetUtcNow());
                if (decision != WaitDecision.Reply && HeldByUnreadable(session, letters, request, ref unreadable))
                {
                    decision = WaitDecision.Pending;
                }
            }
            else if (decision != WaitDecision.Reply)
            {
                decision = WaitDecision.Pending;
            }

            switch (decision)
            {
                case WaitDecision.Reply:
                    session.Line($"REPLY {state.Reply!.FileName}");
                    return ExitCodes.Done;
                case WaitDecision.NoReceipt:
                    session.Line($"NO-RECEIPT {requestName}: neither a receipt nor an answer by " +
                        $"{Output.Time(state.ReceiptWindowEnd)}, so the reviewer is not on the line");
                    return ExitCodes.Done;
                case WaitDecision.NoReply:
                    session.Line($"NO-REPLY {requestName}: no answer by {Output.Time(state.Deadline)}");
                    return ExitCodes.Done;
            }

            await Task.Delay(session.Settings.Poll, time, cancellationToken).ConfigureAwait(false);
            letters = mailbox.ReadLetters();
        }
    }

    /// <summary>
    /// A later letter of the reviewer that cannot be read may be the answer: no negative decision while one is there,
    /// but not forever. Only such a letter counts (the reviewer, letter 76): an outgoing letter or one of another pair
    /// cannot answer this request. Its clock is tied to its name, and starts anew for another letter; it is the
    /// monotonic one, so a correction of the system's clock neither ends the hold nor stretches it.
    /// </summary>
    private static bool HeldByUnreadable(Session session, IReadOnlyList<Letter> letters, Letter request,
        ref (string Name, long Since)? held)
    {
        var stuck = UnreadableAfter(session, letters, request);
        if (stuck is null)
        {
            held = null;
            return false;
        }

        var time = session.Context.Time;
        if (held?.Name != stuck.FileName)
        {
            held = (stuck.FileName, time.GetTimestamp());
        }

        if (time.GetElapsedTime(held.Value.Since) >= session.Settings.Stuck)
        {
            throw InterComException.Unusable("MAILBOX-ERROR",
                $"{stuck.Path} could not be read for {Output.Seconds(session.Settings.StuckSeconds)} s, " +
                "so no decision is safe.");
        }

        return true;
    }

    /// <summary>
    /// The request to wait for. A request that cannot be read this moment (a sync client or a scanner has it open) is
    /// read again until <c>stuckSeconds</c>: only a readable one can say whether it is a request.
    /// </summary>
    internal static async Task<Letter> FindRequestAsync(Session session, string requestName,
        CancellationToken cancellationToken)
    {
        var time = session.Context.Time;
        var since = time.GetTimestamp();
        while (true)
        {
            var letter = session.Mailbox.ReadLetters().FirstOrDefault(letter => letter.FileName == requestName) ??
                throw InterComException.WrongCall($"No letter {requestName} in {session.Mailbox.Path}.");
            if (!letter.Unreadable)
            {
                return letter;
            }

            if (time.GetElapsedTime(since) >= session.Settings.Stuck)
            {
                throw InterComException.Unusable("MAILBOX-ERROR",
                    $"{letter.Path} could not be read for {Output.Seconds(session.Settings.StuckSeconds)} s.");
            }

            await Task.Delay(session.Settings.Poll, time, cancellationToken).ConfigureAwait(false);
        }
    }

    private static void Report(Session session, RequestState state, IReadOnlyList<Letter> letters,
        HashSet<string> atStart, HashSet<string> reported)
    {
        if (state.Receipt is { } receipt && reported.Add(receipt.FileName))
        {
            var late = state.ReceiptLate ? " (late)" : string.Empty;
            session.Line($"RECEIPT {receipt.FileName} sent={Output.Time(receipt.Header!.Sent)}{late}");
        }

        for (var index = 0; index < state.Progress.Count; index++)
        {
            var progress = state.Progress[index];
            if (reported.Add(progress.FileName))
            {
                session.Line($"PROGRESS {progress.FileName} until {Output.Time(state.DeadlineAfter(index + 1))}");
            }
        }

        foreach (var name in letters.Where(letter => !atStart.Contains(letter.FileName) &&
                         session.IsReadable(letter) && letter.Header?.Request != state.Request.FileName &&
                         !reported.Contains(letter.FileName))
                     .Select(letter => letter.FileName))
        {
            reported.Add(name);
            session.Line($"ALSO {name}");
        }
    }

    /// <summary>
    /// Reports the reviewer's new final answers and unmarked letters (NEW), and the late receipts of open requests
    /// (LATE-RECEIPT), once each, until the time is up (TIMEOUT), the first one with <c>--once</c>, or a
    /// <c>--replace</c> that names this watcher (REPLACED). Letters that were unread when it started are reported in
    /// its first round. An unmarked letter is reported once it has stopped changing for <c>settleSeconds</c>; a marked
    /// one appears whole, by a rename.
    /// </summary>
    private static async Task<int> WatchAsync(Arguments arguments, Session session, CancellationToken cancellationToken)
    {
        var minutes = arguments.Number("minutes") ?? 30;
        CheckMinutes(minutes);
        var once = arguments.Flag("once");
        var replace = arguments.Flag("replace");
        var afterText = arguments.Value("after");
        var after = 0;
        if (afterText is not null &&
            !int.TryParse(afterText, NumberStyles.None, CultureInfo.InvariantCulture, out after))
        {
            throw InterComException.WrongCall($"--after {afterText}: a letter number is expected.");
        }

        arguments.Done(0, 0, "watch [--minutes N] [--once] [--after N] [--replace]");
        session.CheckMailbox();
        var time = session.Context.Time;
        var (slot, exitCode) = await ClaimSlotAsync(session, replace, cancellationToken).ConfigureAwait(false);
        if (slot is null)
        {
            return exitCode;
        }

        using (slot)
        {
            var until = time.GetUtcNow() + TimeSpan.FromMinutes(minutes);
            session.Line($"WATCHING {session.Mailbox.Path} until {Output.Time(until)} as {session.Me.Id}, " +
                $"instance {slot.Instance.Id}");
            var reported = new HashSet<string>(StringComparer.Ordinal);
            var settling = new Dictionary<string, (long Size, DateTime Written, long Since)>(StringComparer.Ordinal);
            var unreadable = new Dictionary<string, long>(StringComparer.Ordinal);
            while (true)
            {
                if (slot.StopRequested())
                {
                    session.Line("REPLACED by a newer watcher");
                    return ExitCodes.Done;
                }

                var now = time.GetUtcNow();
                var letters = session.Mailbox.ReadLetters();

                // Read every round (the reviewer, letter 76): a read in another process quiets a letter not reported
                // yet (one still settling, a late receipt held back) in this run too, not only in the next.
                var read = await session.Mailbox.ReadMarksAsync(session.Me.Id, cancellationToken).ConfigureAwait(false);
                ReportUnreadable(session, letters, after, unreadable);
                if (ReportLateReceipts(session, letters, after, read, reported, once) ||
                    ReportNew(session, letters, after, read, reported, settling, once))
                {
                    return ExitCodes.Done;
                }

                if (now >= until)
                {
                    session.Line($"TIMEOUT after {minutes.ToString(CultureInfo.InvariantCulture)} min");
                    return ExitCodes.Done;
                }

                await Task.Delay(session.Settings.Poll, time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The LATE-RECEIPT lines of a watch round, each once; true when <paramref name="once"/> ends the watch
    /// with one.</summary>
    private static bool ReportLateReceipts(Session session, IReadOnlyList<Letter> letters, int after,
        HashSet<string> read, HashSet<string> reported, bool once)
    {
        foreach (var (receipt, request, deadline) in LateReceipts(session, letters, after, read))
        {
            if (!reported.Add(receipt.FileName))
            {
                continue;
            }

            session.Line($"LATE-RECEIPT {receipt.FileName} for {request.FileName} deadline={Output.Time(deadline)}");
            if (once)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The NEW lines of a watch round, each once, an unmarked letter once it has settled; true when
    /// <paramref name="once"/> ends the watch with one.</summary>
    private static bool ReportNew(Session session, IReadOnlyList<Letter> letters, int after, HashSet<string> read,
        HashSet<string> reported, Dictionary<string, (long Size, DateTime Written, long Since)> settling, bool once)
    {
        foreach (var letter in letters.Where(letter => session.IsReadable(letter) &&
                     letter.Name.Number > after && !read.Contains(letter.FileName) &&
                     !reported.Contains(letter.FileName)))
        {
            if (letter.IsUnmarked && !Settled(letter, session.Context.Time, session.Settings.Settle, settling))
            {
                continue;
            }

            reported.Add(letter.FileName);
            session.Line($"NEW {letter.FileName}{Title(letter)}");
            if (once)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A watcher's <c>--minutes</c>: at most <see cref="Settings.MaxDuration"/>.</summary>
    internal static void CheckMinutes(double? minutes)
    {
        if (minutes > Settings.MaxDuration.TotalMinutes)
        {
            throw InterComException.WrongCall(string.Create(CultureInfo.InvariantCulture,
                $"--minutes {minutes}: at most {Settings.MaxDuration.TotalMinutes} (7 days)."));
        }
    }

    /// <summary>
    /// Claims the role's watcher slot for <c>watch</c> or <c>inbox</c> (plan, chapter 6). Without it, the RUNNING or
    /// BUSY line is written, and the slot is null beside the exit code. The take-over waits on the system's clock, not
    /// the session's: it is an operational timeout, not a protocol time.
    /// </summary>
    internal static async Task<(WatcherSlot? Slot, int ExitCode)> ClaimSlotAsync(Session session, bool replace,
        CancellationToken cancellationToken)
    {
        var (outcome, slot, other) = await WatcherSlot.ClaimAsync(session.Mailbox.ParticipantFolder(session.Me.Id),
            replace, session.Settings.Replace, session.Settings.Stuck, TimeProvider.System, cancellationToken)
            .ConfigureAwait(false);
        switch (outcome)
        {
            case ClaimOutcome.Running:
                session.Line($"RUNNING {other!.Describe()}");
                return (null, ExitCodes.Done);
            case ClaimOutcome.Busy:
                session.Line(other is null
                    ? "BUSY the watch lock is held, and its holder does not say who it is"
                    : $"BUSY {other.Describe()}: it did not let go in " +
                        $"{Output.Seconds(session.Settings.ReplaceSeconds)} s");
                return (null, ExitCodes.Unusable);
            default:
                return (slot, ExitCodes.Done);
        }
    }

    private static async Task<int> StatusAsync(Arguments arguments, Session session,
        CancellationToken cancellationToken)
    {
        arguments.Done(0, 0, "status");
        session.CheckMailbox();
        session.Line($"WATCH {WatcherSlot.Probe(session.Mailbox.ParticipantFolder(session.Me.Id)).Describe()}");

        // The reviewer's inbox, as one local look sees it right before a letter (plan, 22.3): "none" stops a letter,
        // "running" opens nothing, since an inbox can outlive its CLI's turn; the guide's gate decides.
        session.Line($"INBOX {WatcherSlot.Probe(session.Mailbox.ParticipantFolder(session.Other.Id)).Describe()}");

        // A tool manifest that hides this tool's entry in a checkout of the repository (plan, chapter 24).
        foreach (var hidden in ToolManifests.HiddenLines(session.Context.StartDirectory))
        {
            session.Line(hidden);
        }

        var letters = session.Mailbox.ReadLetters();
        var read = await session.Mailbox.ReadMarksAsync(session.Me.Id, cancellationToken).ConfigureAwait(false);
        foreach (var letter in letters.Where(letter => session.IsReadable(letter) && !read.Contains(letter.FileName)))
        {
            var note = letter.IsUnmarked ? " (unmarked: it closes no request)" : string.Empty;
            session.Line($"UNREAD {letter.FileName}{note}{Title(letter)}");
        }

        var expired = ReportOpen(session, letters);

        // The lines above are a snapshot of this look. QUIET tells the requester to stop writing, so it is said only
        // from a look under the publish lock (the reviewer, letter 91): a reply stamped in time stays out of sight
        // until its rename, which happens under the lock. A lock taken for the whole moment leaves it out.
        if (expired >= 2 && await ConfirmedExpiredAsync(session, cancellationToken).ConfigureAwait(false) is
                var confirmed and >= 2)
        {
            var count = confirmed.ToString(CultureInfo.InvariantCulture);
            session.Line($"QUIET {count} open requests passed their deadlines: write no more until the reviewer " +
                "answers or a person says it is back");
        }

        return ExitCodes.Done;
    }

    /// <summary>The OPEN line of each of the requester's open requests; the number of them past their deadlines,
    /// leaving out one whose answer may be a letter that cannot be read now.</summary>
    private static int ReportOpen(Session session, IReadOnlyList<Letter> letters)
    {
        var now = session.Context.Time.GetUtcNow();
        var expired = 0;
        foreach (var request in letters.Where(session.IsMyRequest))
        {
            var state = RequestState.Evaluate(request, letters, session.Times);
            if (!state.IsOpen)
            {
                continue;
            }

            var stage = StageText(state, now);
            var late = state.ReceiptLate ? " late-receipt" : string.Empty;
            var isExpired = state.IsExpired(now);
            var unreadable = UnreadableAfter(session, letters, request);
            expired += isExpired && unreadable is null ? 1 : 0;
            session.Line($"OPEN {request.FileName} {stage}{late} deadline={Output.Time(state.Deadline)}" +
                (isExpired ? " expired" : string.Empty) +
                (unreadable is null ? string.Empty : $" unreadable={unreadable.FileName}"));
        }

        return expired;
    }

    /// <summary>The requester's open requests past their deadlines, counted from a look under the publish lock,
    /// leaving out one whose answer may be a letter that cannot be read now; 0 when the lock stays taken. The look and
    /// the time it is judged at are taken together, under the lock (the reviewer, letter 94): a time read after the
    /// lock is let go could find a deadline passed that a letter published meanwhile, in time, has met.</summary>
    private static async Task<int> ConfirmedExpiredAsync(Session session, CancellationToken cancellationToken)
    {
        IReadOnlyList<Letter> letters;
        DateTimeOffset now;
        using (var held = await session.Mailbox.TryLockAsync(QuietMoment, cancellationToken).ConfigureAwait(false))
        {
            if (held is null)
            {
                return 0;
            }

            letters = session.Mailbox.ReadLetters();
            now = session.Context.Time.GetUtcNow();
        }

        return letters.Where(session.IsMyRequest).Count(request =>
            RequestState.Evaluate(request, letters, session.Times).IsExpired(now) &&
            UnreadableAfter(session, letters, request) is null);
    }

    /// <summary>A request's live stage as the output writes it (status, pending, inbox).</summary>
    internal static string StageText(RequestState state, DateTimeOffset now) => state.Stage(now) switch
    {
        RequestStage.AwaitingReceipt => "awaiting-receipt",
        RequestStage.NoReceipt => "no-receipt",
        RequestStage.Acknowledged => "acknowledged",
        RequestStage.Extended => string.Create(CultureInfo.InvariantCulture,
            $"extended progress={state.Progress.Count}"),
        _ => "answered",
    };

    private static async Task<int> ReadAsync(Arguments arguments, Session session,
        CancellationToken cancellationToken)
    {
        arguments.Done(1, int.MaxValue, "read <letter>...");
        var unknown = arguments.Positional.FirstOrDefault(name => LetterName.Parse(name) is null);
        if (unknown is not null)
        {
            throw InterComException.WrongCall($"'{unknown}' is not a letter name.");
        }

        session.Mailbox.EnsureUsable();
        var present = session.Mailbox.ReadLetters().Select(letter => letter.FileName).ToHashSet(StringComparer.Ordinal);
        var missing = arguments.Positional.FirstOrDefault(name => !present.Contains(name));
        if (missing is not null)
        {
            // A mark for a letter that is not there yet would hide it from status and watch when it comes.
            throw InterComException.WrongCall($"No letter {missing} in {session.Mailbox.Path}.");
        }

        using (var held = await session.Mailbox.LockAsync(cancellationToken).ConfigureAwait(false))
        {
            await session.Mailbox.MarkReadAsync(held, session.Me.Id, arguments.Positional, cancellationToken)
                .ConfigureAwait(false);
        }

        session.Line($"READ {string.Join(' ', arguments.Positional)}");
        return ExitCodes.Done;
    }

    private static int Next(Arguments arguments, Session session)
    {
        arguments.Done(0, 0, "next");
        var letters = Directory.Exists(session.Mailbox.Path) ? session.Mailbox.ReadLetters() : [];
        var number = letters.Select(letter => letter.Name.Number).DefaultIfEmpty(0).Max() + 1;
        session.Line($"NEXT {new LetterName(number, session.Me.Id, session.Other.Id).FileName}");
        return ExitCodes.Done;
    }

    /// <summary>
    /// The late receipts of this participant's open requests (plan, chapter 4): a receipt published after the receipt
    /// window, when the requester's <c>wait</c> has already ended with NO-RECEIPT, so nobody else tells that the
    /// reviewer works on the request after all, and by when its answer is due. Decided from the publish times; left
    /// out once marked read, once the request is answered, and at or below <c>--after</c>; held back while a later
    /// letter of the other side cannot be read, since that may be the answer.
    /// </summary>
    private static IEnumerable<(Letter Receipt, Letter Request, DateTimeOffset Deadline)> LateReceipts(
        Session session, IReadOnlyList<Letter> letters, int after, HashSet<string> read)
    {
        foreach (var request in letters.Where(session.IsMyRequest))
        {
            var state = RequestState.Evaluate(request, letters, session.Times);
            if (state.ReceiptLate && state.IsOpen && state.Receipt!.Name.Number > after &&
                !read.Contains(state.Receipt.FileName) && UnreadableAfter(session, letters, request) is null)
            {
                yield return (state.Receipt, request, state.Deadline);
            }
        }
    }

    /// <summary>
    /// The first letter of the other side to this participant, after the request, that cannot be read now. It may be
    /// the request's answer, so whether the request is open is not sure while it is there: <c>wait</c> makes no
    /// negative decision, <c>status</c> names it and leaves the request out of QUIET, <c>watch</c> holds a late receipt
    /// back.
    /// </summary>
    private static Letter? UnreadableAfter(Session session, IReadOnlyList<Letter> letters, Letter request) =>
        letters.FirstOrDefault(letter => letter.Unreadable && letter.Name.Number > request.Name.Number &&
            letter.Name.From == session.Other.Id && letter.Name.To == session.Me.Id);

    /// <summary>
    /// A letter from the other side that cannot be read is reported once, as UNREADABLE, after <c>stuckSeconds</c>; it
    /// comes as NEW once it can be read. A letter that can be read again is forgotten here, so the watch keeps nothing
    /// for it; should it become unreadable again, its clock starts anew. The clock is the session's monotonic one.
    /// </summary>
    internal static void ReportUnreadable(Session session, IReadOnlyList<Letter> letters, int after,
        Dictionary<string, long> unreadable)
    {
        var time = session.Context.Time;
        var stillUnreadable = letters.Where(letter => letter.Unreadable).Select(letter => letter.FileName)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var name in unreadable.Keys.Where(name => !stillUnreadable.Contains(name)).ToList())
        {
            unreadable.Remove(name);
        }

        foreach (var name in letters.Where(letter => letter.Unreadable && letter.Name.Number > after &&
                     letter.Name.From == session.Other.Id && letter.Name.To == session.Me.Id)
                     .Select(letter => letter.FileName))
        {
            if (!unreadable.TryGetValue(name, out var since))
            {
                unreadable[name] = time.GetTimestamp();
            }
            else if (since != long.MaxValue && time.GetElapsedTime(since) >= session.Settings.Stuck)
            {
                unreadable[name] = long.MaxValue;
                session.Line($"UNREADABLE {name}: it could not be read for " +
                    $"{Output.Seconds(session.Settings.StuckSeconds)} s");
            }
        }
    }

    /// <summary>Whether an unmarked letter has stayed unchanged for <paramref name="settle"/>, on the monotonic clock
    /// of <paramref name="time"/>.</summary>
    internal static bool Settled(Letter letter, TimeProvider time, TimeSpan settle,
        Dictionary<string, (long Size, DateTime Written, long Since)> settling)
    {
        var info = new FileInfo(letter.Path);
        if (!info.Exists)
        {
            return false;
        }

        if (!settling.TryGetValue(letter.FileName, out var seen) || seen.Size != info.Length ||
            seen.Written != info.LastWriteTimeUtc)
        {
            settling[letter.FileName] = (info.Length, info.LastWriteTimeUtc, time.GetTimestamp());
            return settle <= TimeSpan.Zero;
        }

        return time.GetElapsedTime(seen.Since) >= settle;
    }

    /// <summary>The letter's first Markdown heading, for the output line; empty when it has none.</summary>
    internal static string Title(Letter letter)
    {
        try
        {
            var heading = File.ReadLines(letter.Path).Take(40)
                .FirstOrDefault(line => line.StartsWith('#'));
            return heading is null ? string.Empty : ": " + heading.TrimStart('#').Trim();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }
}
