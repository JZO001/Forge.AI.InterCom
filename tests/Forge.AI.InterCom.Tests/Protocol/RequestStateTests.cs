using Forge.AI.InterCom.Protocol;
using static Forge.AI.InterCom.Tests.Letters;

namespace Forge.AI.InterCom.Tests.Protocol;

/// <summary>
/// The protocol's deadlines as a pure function of the letters' publish times (plan, chapters 4 and 10). The times are
/// the defaults: a two-minute receipt window, 20 minutes per answer window, progress one minute early.
/// </summary>
public class RequestStateTests
{
    private static readonly ProtocolTimes Times = ProtocolTimes.Default;

    private static RequestState Evaluate(Letter request, params Letter[] letters) =>
        RequestState.Evaluate(request, [request, .. letters], Times);

    [Fact]
    public void WithoutReceipt_ShouldWaitForTheWindowThenDecideNoReceipt()
    {
        var request = Request(1, T0);

        var state = Evaluate(request);

        state.Deadline.ShouldBe(At(2));
        state.Decide(At(1.99)).ShouldBe(WaitDecision.Pending);
        state.Stage(At(1.99)).ShouldBe(RequestStage.AwaitingReceipt);
        state.Decide(At(2).AddTicks(1)).ShouldBe(WaitDecision.NoReceipt);
        state.Stage(At(2).AddTicks(1)).ShouldBe(RequestStage.NoReceipt);
        state.IsExpired(At(2).AddTicks(1)).ShouldBeTrue();
        state.NextProgressDue.ShouldBeNull();
    }

    [Fact]
    public void AtTheWindowsEndItself_NothingShouldBeDecidedYet()
    {
        // A receipt stamped at the boundary is in time, so the waiter must not have decided at that very moment.
        var request = Request(1, T0);

        var state = Evaluate(request);

        state.Decide(At(2)).ShouldBe(WaitDecision.Pending);
        state.Stage(At(2)).ShouldBe(RequestStage.AwaitingReceipt);
        state.IsExpired(At(2)).ShouldBeFalse();
    }

    [Fact]
    public void AReplyStampedAtTheDeadlineItself_ShouldBeAReply()
    {
        var request = Request(1, T0);
        var receipt = Receipt(2, request, At(0.5));

        var before = Evaluate(request, receipt);
        var after = Evaluate(request, receipt, Reply(3, request, At(20.5)));

        before.Decide(At(20.5)).ShouldBe(WaitDecision.Pending);
        before.IsExpired(At(20.5)).ShouldBeFalse();
        after.Decide(At(20.5)).ShouldBe(WaitDecision.Reply);
        after.Decide(At(30)).ShouldBe(WaitDecision.Reply);
    }

    [Fact]
    public void ReceiptInTime_ShouldGiveTwentyMinutesFromTheReceipt()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Receipt(2, request, At(0.5)));

        state.ReceiptInTime.ShouldBeTrue();
        state.Deadline.ShouldBe(At(20.5));
        state.Stage(At(10)).ShouldBe(RequestStage.Acknowledged);
        state.Decide(At(20.5)).ShouldBe(WaitDecision.Pending);
        state.Decide(At(20.5).AddTicks(1)).ShouldBe(WaitDecision.NoReply);
        state.NextDecision.ShouldBe(At(20.5));
    }

    [Fact]
    public void ReceiptExactlyAtTheWindowsEnd_ShouldBeInTime()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Receipt(2, request, At(2)));

        state.ReceiptInTime.ShouldBeTrue();
        state.ReceiptLate.ShouldBeFalse();
        state.Decide(At(5)).ShouldBe(WaitDecision.Pending);
        state.Deadline.ShouldBe(At(22));
        state.NextProgressDue.ShouldBe(At(19));
    }

    [Fact]
    public void ReceiptPublishedInTimeButSeenLater_ShouldStillCountAsInTime()
    {
        var request = Request(1, T0);

        // The requester looks only at minute 3, but the receipt says it was published at minute 1.
        var state = Evaluate(request, Receipt(2, request, At(1)));

        state.Decide(At(3)).ShouldBe(WaitDecision.Pending);
        state.Deadline.ShouldBe(At(21));
    }

    [Fact]
    public void LateReceipt_ShouldKeepTheHistoricalNoReceiptButStartTheLiveClock()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Receipt(2, request, At(25)));

        state.ReceiptLate.ShouldBeTrue();
        state.Decide(At(25)).ShouldBe(WaitDecision.NoReceipt);
        state.Decide(At(90)).ShouldBe(WaitDecision.NoReceipt);
        state.Stage(At(30)).ShouldBe(RequestStage.Acknowledged);
        state.Deadline.ShouldBe(At(45));
        state.IsExpired(At(45)).ShouldBeFalse();
        state.IsExpired(At(45).AddTicks(1)).ShouldBeTrue();
    }

    [Fact]
    public void LateReceipt_ShouldStartTheReviewersScheduleAtTheReceipt()
    {
        // Letter 73's example: request 00:00, receipt 00:25. The first progress is due at 00:44, not at once.
        var request = Request(1, T0);

        var state = Evaluate(request, Receipt(2, request, At(25)));

        state.NextProgressDue.ShouldBe(At(44));
    }

    [Fact]
    public void ReceiptInTime_ShouldScheduleProgressFromTheRequest()
    {
        var request = Request(1, T0);
        var receipt = Receipt(2, request, At(0.5));

        Evaluate(request, receipt).NextProgressDue.ShouldBe(At(19));
        Evaluate(request, receipt, Progress(3, request, 1, At(19))).NextProgressDue.ShouldBe(At(39));
    }

    [Fact]
    public void EveryValidProgress_ShouldAddTwentyMinutes()
    {
        var request = Request(1, T0);
        var receipt = Receipt(2, request, At(0.5));
        var first = Progress(3, request, 1, At(19));
        var second = Progress(4, request, 2, At(39));

        var state = Evaluate(request, receipt, first, second);

        state.Progress.ShouldBe([first, second]);
        state.Deadline.ShouldBe(At(60.5));
        state.Stage(At(50)).ShouldBe(RequestStage.Extended);
        state.DeadlineAfter(1).ShouldBe(At(40.5));
        state.Decide(At(60)).ShouldBe(WaitDecision.Pending);
    }

    [Fact]
    public void ACopiedProgressNumber_ShouldNotExtendTwice()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Receipt(2, request, At(0.5)), Progress(3, request, 1, At(19)),
            Progress(4, request, 1, At(19.5)));

        state.Progress.Count.ShouldBe(1);
        state.Deadline.ShouldBe(At(40.5));
    }

    [Fact]
    public void AProgressWithAGap_ShouldNotCount()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Receipt(2, request, At(0.5)), Progress(3, request, 2, At(19)));

        state.Progress.ShouldBeEmpty();
        state.Deadline.ShouldBe(At(20.5));
    }

    [Fact]
    public void AProgressPublishedAfterTheDeadline_ShouldNotExtendNorAnyAfterIt()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Receipt(2, request, At(0.5)), Progress(3, request, 1, At(21)),
            Progress(4, request, 2, At(22)));

        state.Progress.ShouldBeEmpty();
        state.Decide(At(21)).ShouldBe(WaitDecision.NoReply);
    }

    [Fact]
    public void AProgressAtTheDeadlineItself_ShouldExtend()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Receipt(2, request, At(0.5)), Progress(3, request, 1, At(20.5)));

        state.Progress.Count.ShouldBe(1);
        state.Deadline.ShouldBe(At(40.5));
    }

    [Fact]
    public void AReplyPublishedBeforeTheDeadlineButSeenLater_ShouldBeAReply()
    {
        var request = Request(1, T0);
        var reply = Reply(3, request, At(20));

        var state = Evaluate(request, Receipt(2, request, At(0.5)), reply);

        state.Decide(At(35)).ShouldBe(WaitDecision.Reply);
        state.Reply.ShouldBe(reply);
        state.IsOpen.ShouldBeFalse();
        state.Stage(At(35)).ShouldBe(RequestStage.Answered);
        state.NextProgressDue.ShouldBeNull();
    }

    [Fact]
    public void AReplyPublishedAfterTheDeadline_ShouldBeNoReply()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Receipt(2, request, At(0.5)), Reply(3, request, At(21)));

        state.Decide(At(21)).ShouldBe(WaitDecision.NoReply);
        state.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void AReplyBeforeAnyReceipt_ShouldBeAReply()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Reply(2, request, At(1.5)));

        state.Decide(At(1.5)).ShouldBe(WaitDecision.Reply);
    }

    [Fact]
    public void AReplyAfterTheWindowWithoutReceipt_ShouldBeNoReceipt()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Reply(2, request, At(3)));

        state.Decide(At(3)).ShouldBe(WaitDecision.NoReceipt);
        state.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void AnUnmarkedLetter_ShouldNotCloseTheRequest()
    {
        var request = Request(1, T0);

        var state = Evaluate(request, Receipt(2, request, At(0.5)), Unmarked(3));

        state.IsOpen.ShouldBeTrue();
        state.Reply.ShouldBeNull();
    }

    [Fact]
    public void LettersOfAnotherRequestOrDirection_ShouldNotCount()
    {
        var request = Request(1, T0);
        var other = Request(2, T0);
        var wrongDirection = new Letter(new LetterName(4, "requester", "reviewer"),
            LetterHeader.ForReceipt(request.Name, At(0.5)), "04_requester_to_reviewer.md");

        var state = Evaluate(request, Receipt(3, other, At(0.5)), wrongDirection, Reply(5, other, At(1)));

        state.Receipt.ShouldBeNull();
        state.Reply.ShouldBeNull();
    }

    [Fact]
    public void TwoReceipts_ShouldUseTheEarliest()
    {
        var request = Request(1, T0);
        var first = Receipt(3, request, At(0.5));

        var state = Evaluate(request, Receipt(2, request, At(1)), first);

        state.Receipt.ShouldBe(first);
        state.Deadline.ShouldBe(At(20.5));
    }

    [Fact]
    public void ATimeAtTheCalendarsEnd_ShouldGiveADeadlineThatNeverPasses()
    {
        // A hand-written header may carry any time; one letter must not break the mailbox.
        var end = DateTimeOffset.MaxValue;
        var request = Request(1, T0);
        var lateRequest = Request(5, end);

        var state = Evaluate(request, Receipt(2, request, end), Progress(3, request, 1, end));
        var late = Evaluate(lateRequest);

        state.Deadline.ShouldBe(end);
        state.Decide(At(60)).ShouldBe(WaitDecision.NoReceipt);
        state.IsExpired(At(60)).ShouldBeFalse();
        state.NextProgressDue.ShouldNotBeNull();
        late.ReceiptWindowEnd.ShouldBe(end);
        late.Decide(At(60)).ShouldBe(WaitDecision.Pending);
    }

    [Fact]
    public void ARequestHeaderIsRequired()
    {
        var notARequest = Unmarked(1);

        Should.Throw<ArgumentException>(() => RequestState.Evaluate(notARequest, [], Times));
    }
}
