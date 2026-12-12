namespace Forge.AI.InterCom.Protocol;

/// <summary>The requester's <c>wait</c> decision about a request.</summary>
internal enum WaitDecision
{
    /// <summary>No decision yet: the current deadline has not passed.</summary>
    Pending,

    /// <summary>The final answer was published in time.</summary>
    Reply,

    /// <summary>Neither a receipt nor an answer was published within the receipt window.</summary>
    NoReceipt,

    /// <summary>The receipt came in time, but the answer did not come by the deadline in force.</summary>
    NoReply,
}

/// <summary>Where a request stands now, as the <c>status</c> shows it.</summary>
internal enum RequestStage
{
    /// <summary>No receipt yet, and the receipt window is still open.</summary>
    AwaitingReceipt,

    /// <summary>No receipt, and the receipt window has passed.</summary>
    NoReceipt,

    /// <summary>Acknowledged, without a valid progress letter.</summary>
    Acknowledged,

    /// <summary>Acknowledged, and extended by at least one valid progress letter.</summary>
    Extended,

    /// <summary>The final answer is there; the request is closed.</summary>
    Answered,
}

/// <summary>
/// A request's protocol state, computed only from the published letters' headers: a pure function of the letters and
/// the times, so a restart or an interruption cannot change it. Two views are kept apart (plan, chapter 4): the
/// requester's historical <c>wait</c> decision (<see cref="Decide"/>), which a late receipt does not change, and the
/// live state for <c>status</c>, <c>QUIET</c> and the reviewer (<see cref="Stage"/>, <see cref="Deadline"/>), where a
/// late receipt starts the clock.
/// </summary>
internal sealed class RequestState
{
    private RequestState(
        Letter request,
        ProtocolTimes times,
        Letter? receipt,
        IReadOnlyList<Letter> progress,
        Letter? reply)
    {
        Request = request;
        Times = times;
        Receipt = receipt;
        Progress = progress;
        Reply = reply;
        Sent = request.Header!.Sent;
        ReceiptWindowEnd = Plus(Sent, times.ReceiptWindow);
        Deadline = receipt is null ? ReceiptWindowEnd : DeadlineAfter(progress.Count);
    }

    public Letter Request { get; }

    public ProtocolTimes Times { get; }

    /// <summary>When the request was published.</summary>
    public DateTimeOffset Sent { get; }

    /// <summary>The end of the receipt window; a receipt published at this very moment is in time.</summary>
    public DateTimeOffset ReceiptWindowEnd { get; }

    /// <summary>The earliest receipt, in time or late; null when there is none.</summary>
    public Letter? Receipt { get; }

    /// <summary>The valid progress letters, in order: numbered 1, 2, 3… without a gap, each published by the deadline
    /// in force before it. A copy, a gap, a late one and everything after them do not count.</summary>
    public IReadOnlyList<Letter> Progress { get; }

    /// <summary>The earliest final answer; null when there is none.</summary>
    public Letter? Reply { get; }

    /// <summary>Whether a receipt was published within the receipt window.</summary>
    public bool ReceiptInTime => Receipt is not null && Receipt.Header!.Sent <= ReceiptWindowEnd;

    /// <summary>Whether the receipt came after the receipt window.</summary>
    public bool ReceiptLate => Receipt is not null && !ReceiptInTime;

    /// <summary>
    /// The live deadline: without a receipt the end of the receipt window; with one, the receipt's time plus the reply
    /// time for itself and for every valid progress letter. A late receipt starts this clock too.
    /// </summary>
    public DateTimeOffset Deadline { get; }

    public bool IsOpen => Reply is null;

    /// <summary>
    /// When the reviewer sends the next progress letter if the answer is not ready: from the request's time when the
    /// receipt came in time (so it always reaches the requester before its deadline), from the receipt's time when it
    /// came late (so the reviewer does not spend the time the late receipt gave before using it). Null without a
    /// receipt or once answered.
    /// </summary>
    public DateTimeOffset? NextProgressDue
    {
        get
        {
            if (Receipt is null || Reply is not null)
            {
                return null;
            }

            var start = ReceiptInTime ? Sent : Receipt.Header!.Sent;
            return Plus(Plus(start, Multiply(Times.ReplyTime, Progress.Count + 1)), -Times.ProgressLead);
        }
    }

    /// <summary>The live stage at the given moment.</summary>
    public RequestStage Stage(DateTimeOffset now)
    {
        if (Reply is not null)
        {
            return RequestStage.Answered;
        }

        if (Receipt is null)
        {
            return now <= ReceiptWindowEnd ? RequestStage.AwaitingReceipt : RequestStage.NoReceipt;
        }

        return Progress.Count == 0 ? RequestStage.Acknowledged : RequestStage.Extended;
    }

    /// <summary>Whether the request is open and its live deadline has passed: the deadline itself is still in
    /// time.</summary>
    public bool IsExpired(DateTimeOffset now) => IsOpen && now > Deadline;

    /// <summary>
    /// The requester's historical <c>wait</c> decision. It rests on the letters' publish times only, so a
    /// <c>wait</c> started again later gives the same answer, and a late receipt does not turn a
    /// <see cref="WaitDecision.NoReceipt"/> into anything else. <paramref name="now"/> only says whether the boundary
    /// has passed; the caller re-reads the mailbox under the publish lock before it trusts a negative decision. A
    /// letter stamped at the boundary itself is in time, so a negative decision waits until the boundary has passed:
    /// whatever a writer stamps after the waiter has looked is then later than the boundary.
    /// </summary>
    public WaitDecision Decide(DateTimeOffset now)
    {
        if (!ReceiptInTime)
        {
            if (Reply is not null && Reply.Header!.Sent <= ReceiptWindowEnd)
            {
                return WaitDecision.Reply;
            }

            return now > ReceiptWindowEnd || Reply is not null ? WaitDecision.NoReceipt : WaitDecision.Pending;
        }

        if (Reply is not null)
        {
            return Reply.Header!.Sent <= Deadline ? WaitDecision.Reply : WaitDecision.NoReply;
        }

        return now > Deadline ? WaitDecision.NoReply : WaitDecision.Pending;
    }

    /// <summary>The moment the <c>wait</c> decides next: the receipt window's end, or the deadline in force.</summary>
    public DateTimeOffset NextDecision => ReceiptInTime ? Deadline : ReceiptWindowEnd;

    /// <summary>The requester's deadline after the given number of valid progress letters.</summary>
    public DateTimeOffset DeadlineAfter(int progress)
    {
        if (Receipt is null)
        {
            throw new InvalidOperationException("Without a receipt there is no reply deadline.");
        }

        return Plus(Receipt.Header!.Sent, Multiply(Times.ReplyTime, progress + 1));
    }

    /// <summary>Computes a request's state from the letters in the mailbox.</summary>
    /// <param name="request">The request; it must carry a request header.</param>
    /// <param name="letters">The letters of the mailbox; only the marked letters from the request's addressee to its
    /// sender that name it count.</param>
    /// <param name="times">The protocol's times.</param>
    public static RequestState Evaluate(Letter request, IEnumerable<Letter> letters, ProtocolTimes times)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Header?.Kind != LetterKind.Request)
        {
            throw new ArgumentException($"{request.FileName} is not a request.", nameof(request));
        }

        var related = letters.Where(letter => letter.Header is not null && letter.Header.Request == request.FileName &&
            letter.Name.From == request.Name.To && letter.Name.To == request.Name.From).ToList();

        var receipt = Earliest(related, LetterKind.Receipt);
        var reply = Earliest(related, LetterKind.Reply);
        var progress = new List<Letter>();
        if (receipt is not null)
        {
            var receiptSent = receipt.Header!.Sent;
            var deadline = Plus(receiptSent, times.ReplyTime);
            var candidates = related
                .Where(letter => letter.Header!.Kind == LetterKind.Progress)
                .OrderBy(letter => letter.Header!.Progress)
                .ThenBy(letter => letter.Header!.Sent)
                .ThenBy(letter => letter.Name.Number);
            foreach (var letter in candidates)
            {
                var header = letter.Header!;
                if (header.Progress <= progress.Count || header.Sent < receiptSent)
                {
                    continue;
                }

                if (header.Progress != progress.Count + 1 || header.Sent > deadline)
                {
                    break;
                }

                progress.Add(letter);
                deadline = Plus(receiptSent, Multiply(times.ReplyTime, progress.Count + 1));
            }
        }

        return new RequestState(request, times, receipt, progress, reply);
    }

    private static Letter? Earliest(IEnumerable<Letter> letters, LetterKind kind) =>
        letters.Where(letter => letter.Header!.Kind == kind)
            .OrderBy(letter => letter.Header!.Sent)
            .ThenBy(letter => letter.Name.Number)
            .FirstOrDefault();

    /// <summary>
    /// A moment plus a span, held at the calendar's ends instead of overflowing: a hand-written header may carry any
    /// time (e.g. <c>9999-12-31</c>), and one letter must not break the mailbox. Such a deadline simply never passes.
    /// </summary>
    private static DateTimeOffset Plus(DateTimeOffset moment, TimeSpan span)
    {
        if (span >= TimeSpan.Zero)
        {
            return DateTimeOffset.MaxValue - moment <= span ? DateTimeOffset.MaxValue : moment + span;
        }

        return moment - DateTimeOffset.MinValue <= -span ? DateTimeOffset.MinValue : moment + span;
    }

    /// <summary>A span times a count, held at the longest span instead of overflowing.</summary>
    private static TimeSpan Multiply(TimeSpan span, int times) =>
        times > 0 && span.Ticks > TimeSpan.MaxValue.Ticks / times
            ? TimeSpan.MaxValue
            : TimeSpan.FromTicks(span.Ticks * times);
}
