using Forge.AI.InterCom.Hosting;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Tests.Cli;

/// <summary>
/// The requester's commands, run in this process against a temporary mailbox with short times: a 0.6-second receipt
/// window, a 1.2-second answer window. The reviewer's letters are written by the tests, by the public schema.
/// </summary>
public sealed class RequesterCommandTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly TempFolder _temp = new();
    private readonly string _box;
    private readonly ToolRunner _tool;

    public RequesterCommandTests()
    {
        _box = _temp.Combine("box");
        _tool = new ToolRunner(_temp.CreateFolder("work"), _temp.CreateFolder("Documents"))
            .With("FORGE_INTERCOM_MAILBOX", _box)
            .With("FORGE_INTERCOM_RECEIPT_SECONDS", "0.6")
            .With("FORGE_INTERCOM_REPLY_MINUTES", "0.02")
            .With("FORGE_INTERCOM_PROGRESS_LEAD_SECONDS", "0.1")
            .With("FORGE_INTERCOM_POLL_MILLISECONDS", "20")
            .With("FORGE_INTERCOM_SETTLE_SECONDS", "0.1")
            .With("FORGE_INTERCOM_REPLACE_SECONDS", "2");
    }

    public void Dispose() => _temp.Dispose();

    private static DateTimeOffset Now => DateTimeOffset.UtcNow;

    private static LetterName Request(int number) => new(number, "requester", "reviewer");

    private string FromReviewer(int number, LetterHeader? header, string title = "A letter") =>
        MailboxFiles.Publish(_box, number, "reviewer", "requester", header, $"# {title}\n");

    private async Task<string> SendAsync()
    {
        _tool.Input = "# A plan\n";
        var (code, lines) = await _tool.RunAsync("send -");
        code.ShouldBe(ExitCodes.Done);
        return lines.Single(line => line.StartsWith("SENT ", StringComparison.Ordinal)).Split(' ')[1];
    }

    [Fact]
    public async Task Send_ShouldPublishTheDraftWithARequestHeader()
    {
        var draft = _temp.WriteFile("work/draft.md", "# Plan\n\nBody.\n");

        var (code, lines) = await _tool.RunAsync($"send {draft}");

        code.ShouldBe(ExitCodes.Done);
        lines.Single().ShouldStartWith("SENT 01_requester_to_reviewer.md sent=");
        var text = File.ReadAllText(Path.Combine(_box, "01_requester_to_reviewer.md"));
        LetterHeader.Parse(text.Split('\n')[0])!.Kind.ShouldBe(LetterKind.Request);
        text.ShouldEndWith("# Plan\n\nBody.\n");
    }

    [Theory]
    [InlineData("send")]
    [InlineData("send missing.md")]
    [InlineData("send - --bogus")]
    [InlineData("wait")]
    [InlineData("frobnicate")]
    public async Task AWrongCall_ShouldExitOneWithAnErrorLine(string arguments)
    {
        var (code, lines) = await _tool.RunAsync(arguments);

        code.ShouldBe(ExitCodes.WrongCall);
        lines[0].ShouldStartWith("ERROR ");
    }

    [Fact]
    public async Task Send_AnEmptyDraft_ShouldBeAWrongCall()
    {
        _tool.Input = "  \n";

        var (code, lines) = await _tool.RunAsync("send -");

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("empty");
        Directory.Exists(_box).ShouldBeFalse();
    }

    [Fact]
    public async Task SendAndWait_WithoutAReviewer_ShouldEndNoReceipt()
    {
        _tool.Input = "# A plan\n";

        var (code, lines) = await _tool.RunAsync("send - --wait");

        code.ShouldBe(ExitCodes.Done);
        lines[^1].ShouldStartWith("NO-RECEIPT 01_requester_to_reviewer.md");
    }

    [Fact]
    public async Task Wait_ShouldReportTheReceiptThenTheReply()
    {
        var request = await SendAsync();
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);

        await output.WaitForAsync("WAITING " + request, Patience);
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), Now));
        await output.WaitForAsync("RECEIPT 02_reviewer_to_requester.md", Patience);
        FromReviewer(3, LetterHeader.ForReply(Request(1), Now));

        (await run).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldBe("REPLY 03_reviewer_to_requester.md");
    }

    [Fact]
    public async Task Wait_WithAReceiptButNoAnswer_ShouldEndNoReply()
    {
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), Now));

        var (code, lines) = await _tool.RunAsync($"wait {request}");

        code.ShouldBe(ExitCodes.Done);
        lines[0].ShouldBe("WAITING 01_requester_to_reviewer.md");
        lines[1].ShouldStartWith("RECEIPT 02_reviewer_to_requester.md");
        lines[^1].ShouldStartWith("NO-REPLY 01_requester_to_reviewer.md");
    }

    [Fact]
    public async Task Wait_AProgressLetter_ShouldExtendTheDeadline()
    {
        var request = await SendAsync();
        var receipt = Now;
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), receipt));
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);

        // The first deadline is the receipt + 1.2 s; the progress letter comes before it, the answer after it.
        await Task.Delay(TimeSpan.FromSeconds(0.8));
        FromReviewer(3, LetterHeader.ForProgress(Request(1), 1, Now));
        await output.WaitForAsync("PROGRESS 03_reviewer_to_requester.md until", Patience);
        await Task.Delay(TimeSpan.FromSeconds(0.8));
        FromReviewer(4, LetterHeader.ForReply(Request(1), Now));

        (await run).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldBe("REPLY 04_reviewer_to_requester.md");
    }

    [Fact]
    public async Task Wait_StartedAgainAfterALateReceipt_ShouldGiveTheSameNoReceipt()
    {
        var request = await SendAsync();
        await Task.Delay(TimeSpan.FromSeconds(0.8));
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), Now));

        var (code, lines) = await _tool.RunAsync($"wait {request}");

        code.ShouldBe(ExitCodes.Done);
        lines[1].ShouldEndWith("(late)");
        lines[^1].ShouldStartWith("NO-RECEIPT");
    }

    [Fact]
    public async Task Wait_ALetterForAnotherRequest_ShouldBeReportedAsAlso()
    {
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), Now));
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);

        await output.WaitForAsync("WAITING " + request, Patience);
        FromReviewer(3, header: null, "Written by hand");
        await output.WaitForAsync("ALSO 03_reviewer_to_requester.md", Patience);
        FromReviewer(4, LetterHeader.ForReply(Request(1), Now));

        (await run).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldBe("REPLY 04_reviewer_to_requester.md");
    }

    [Fact]
    public async Task Wait_ForALetterThatIsNotMyRequest_ShouldBeAWrongCall()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), Now));

        var (code, lines) = await _tool.RunAsync("wait 02_reviewer_to_requester.md");

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("is not a request");
    }

    [Fact]
    public async Task Status_ShouldListUnreadLettersOpenRequestsAndQuiet()
    {
        await SendAsync();
        await SendAsync();
        var third = await SendAsync();
        FromReviewer(4, LetterHeader.ForReply(Request(3), Now), "Answer");
        FromReviewer(5, header: null, "By hand");
        await Task.Delay(TimeSpan.FromSeconds(0.8));

        var (code, lines) = await _tool.RunAsync("status");

        code.ShouldBe(ExitCodes.Done);
        third.ShouldBe("03_requester_to_reviewer.md");
        lines[0].ShouldBe($"MAILBOX {_box} (FORGE_INTERCOM_MAILBOX)");
        lines[1].ShouldBe("WATCH none");
        lines.ShouldContain("UNREAD 04_reviewer_to_requester.md: Answer");
        lines.ShouldContain("UNREAD 05_reviewer_to_requester.md (unmarked: it closes no request): By hand");
        lines.Count(line => line.StartsWith("OPEN 0", StringComparison.Ordinal)).ShouldBe(2);
        lines.ShouldAllBe(line => !line.StartsWith("OPEN 03", StringComparison.Ordinal));
        lines.Single(line => line.StartsWith("OPEN 01", StringComparison.Ordinal)).ShouldContain("no-receipt");
        lines[^1].ShouldStartWith("QUIET 2 ");
    }

    [Fact]
    public async Task Status_ALateReceipt_ShouldReopenTheRequestWithAFreshDeadline()
    {
        await SendAsync();
        await Task.Delay(TimeSpan.FromSeconds(0.8));
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), Now));

        var (_, lines) = await _tool.RunAsync("status");

        var open = lines.Single(line => line.StartsWith("OPEN ", StringComparison.Ordinal));
        open.ShouldContain("acknowledged late-receipt");
        open.ShouldNotContain("expired");
    }

    [Fact]
    public async Task ReadAndNext_ShouldMarkAndName()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReply(Request(1), Now));

        (await _tool.RunAsync("read 02_reviewer_to_requester.md")).Lines.Single()
            .ShouldBe("READ 02_reviewer_to_requester.md");
        (await _tool.RunAsync("status")).Lines
            .ShouldAllBe(line => !line.StartsWith("UNREAD", StringComparison.Ordinal));
        (await _tool.RunAsync("next")).Lines.Single().ShouldBe("03_requester_to_reviewer.md");
    }

    [Fact]
    public async Task Watch_ShouldReportUnreadLettersFirstThenNewOnes()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), Now));
        FromReviewer(3, LetterHeader.ForReply(Request(1), Now), "First answer");
        using var stop = new CancellationTokenSource();
        var (run, output) = _tool.Start("watch --minutes 1", stop.Token);

        await output.WaitForAsync("NEW 03_reviewer_to_requester.md: First answer", Patience);
        FromReviewer(4, header: null, "By hand");
        await output.WaitForAsync("NEW 04_reviewer_to_requester.md: By hand", Patience);
        await stop.CancelAsync();

        (await run).ShouldBe(ExitCodes.Done);
        output.Lines.ShouldAllBe(line => !line.Contains("02_reviewer", StringComparison.Ordinal));
        output.Lines[^1].ShouldBe("STOPPED");
    }

    [Fact]
    public async Task Watch_WithAfterAndOnce_ShouldSkipOldLettersAndStopAtTheFirst()
    {
        FromReviewer(1, header: null, "Old");
        FromReviewer(2, header: null, "Newer");

        var (code, lines) = await _tool.RunAsync("watch --after 1 --once");

        code.ShouldBe(ExitCodes.Done);
        lines[^1].ShouldBe("NEW 02_reviewer_to_requester.md: Newer");
    }

    [Fact]
    public async Task Watch_ShouldEndWithTimeout()
    {
        var (code, lines) = await _tool.RunAsync("watch --minutes 0.005");

        code.ShouldBe(ExitCodes.Done);
        lines[0].ShouldStartWith("MAILBOX ");
        lines[1].ShouldStartWith("WATCHING ");
        lines[^1].ShouldStartWith("TIMEOUT");
    }

    [Fact]
    public async Task Watch_ASecondOne_ShouldSayRunningAndAReplaceShouldTakeOver()
    {
        using var stop = new CancellationTokenSource();
        var (first, firstOutput) = _tool.Start("watch --minutes 1", stop.Token);
        await firstOutput.WaitForAsync("WATCHING", Patience);

        var (code, lines) = await _tool.RunAsync("watch --minutes 1");
        code.ShouldBe(ExitCodes.Done);
        lines[^1].ShouldStartWith("RUNNING pid=");

        var (second, secondOutput) = _tool.Start("watch --minutes 1 --replace", stop.Token);
        (await first).ShouldBe(ExitCodes.Done);
        firstOutput.Lines[^1].ShouldStartWith("REPLACED");
        await secondOutput.WaitForAsync("WATCHING", Patience);
        (await _tool.RunAsync("status")).Lines.ShouldContain(line =>
            line.StartsWith("WATCH running pid=", StringComparison.Ordinal));

        await stop.CancelAsync();
        (await second).ShouldBe(ExitCodes.Done);
    }

    [Fact]
    public async Task AnUnusableMailbox_ShouldExitTwo()
    {
        var blocker = _temp.WriteFile("blocker", "a file");
        _tool.With("FORGE_INTERCOM_MAILBOX", Path.Combine(blocker, "box"));

        var (code, lines) = await _tool.RunAsync("status");

        code.ShouldBe(ExitCodes.Unusable);
        lines.Single().ShouldStartWith("MAILBOX-ERROR ");
    }
}
