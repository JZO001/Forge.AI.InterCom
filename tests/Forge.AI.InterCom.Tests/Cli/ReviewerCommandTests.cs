using Forge.AI.InterCom.Hosting;
using Forge.AI.InterCom.Protocol;
using static Forge.AI.InterCom.Tests.Letters;

namespace Forge.AI.InterCom.Tests.Cli;

/// <summary>
/// The reviewer's commands (plan, chapter 17), run in this process against a temporary mailbox with the default
/// protocol times and a manual clock. The requester's letters come from its own <c>send</c>, so both sides meet in one
/// mailbox as they would in two processes.
/// </summary>
public sealed class ReviewerCommandTests : IDisposable
{
    private const string First = "01_requester_to_reviewer.md";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly TempFolder _temp = new();
    private readonly ManualClock _clock = new(T0);
    private readonly CancellationTokenSource _stop = new();
    private readonly string _box;
    private readonly ToolRunner _tool;

    public ReviewerCommandTests()
    {
        _box = _temp.Combine("box");
        _tool = new ToolRunner(_temp.CreateFolder("work"), _temp.CreateFolder("Documents"), _clock)
            .With("FORGE_INTERCOM_MAILBOX", _box)
            .With("FORGE_INTERCOM_POLL_MILLISECONDS", "10")
            .With("FORGE_INTERCOM_SETTLE_SECONDS", "0")
            .With("FORGE_INTERCOM_REPLACE_SECONDS", "5")
            // The timelines below are written for these times; SettingsTests checks the defaults.
            .With("FORGE_INTERCOM_REPLY_MINUTES", "20")
            .With("FORGE_INTERCOM_PROGRESS_LIMIT", "3");
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        _temp.Dispose();
    }

    private Task<(int ExitCode, IReadOnlyList<string> Lines)> Run(params string[] arguments) =>
        _tool.RunArgsAsync(arguments).WaitAsync(Patience);

    private async Task<string> SendAsync()
    {
        _tool.Input = "# A plan\n";
        var (code, lines) = await _tool.RunAsync("send -").WaitAsync(Patience);
        code.ShouldBe(ExitCodes.Done);
        return lines.Single(line => line.StartsWith("SENT ", StringComparison.Ordinal)).Split(' ')[1];
    }

    private Task<(int ExitCode, IReadOnlyList<string> Lines)> ReceiptAsync(string request,
        string progress = "Még dolgozom rajta.") =>
        Run("respond", request, "--receipt", "Megkaptam.", "--progress", progress);

    private Task<(int ExitCode, IReadOnlyList<string> Lines)> ReplyAsync(string request, string body = "# Kész\n")
    {
        _tool.Input = body;
        return Run("respond", request, "--reply", "-");
    }

    private string NotePath(string request) => Path.Combine(_box, ".intercom", "reviewer", "progress", request);

    private string FromReviewer(int number, LetterHeader? header) =>
        MailboxFiles.Publish(_box, number, "reviewer", "requester", header);

    private (Task<int> Run, SynchronizedLines Output) StartInbox(params string[] options) =>
        _tool.StartArgs(["inbox", .. options], _stop.Token);

    private Mailbox Box => new(_box, _clock);

    private static async Task StillRunning(Task run)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(150));
        run.IsCompleted.ShouldBeFalse();
    }

    /// <summary>Gives a running inbox a few polls, then checks that it wrote no line with the prefix.</summary>
    private static async Task NoLine(SynchronizedLines output, string prefix)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        output.Lines.ShouldNotContain(line => line.StartsWith(prefix, StringComparison.Ordinal));
    }

    private static async Task WaitForCount(SynchronizedLines output, string prefix, int count)
    {
        var until = DateTime.UtcNow + Patience;
        while (output.Lines.Count(line => line.StartsWith(prefix, StringComparison.Ordinal)) < count)
        {
            if (DateTime.UtcNow > until)
            {
                throw new TimeoutException($"Fewer than {count} '{prefix}' lines:\n{string.Join('\n', output.Lines)}");
            }

            await Task.Delay(20);
        }
    }

    private async Task Stop(Task<int> run)
    {
        await _stop.CancelAsync();
        (await run.WaitAsync(Patience)).ShouldBe(ExitCodes.Done);
    }

    private FileLock TakePublishLock()
    {
        Directory.CreateDirectory(Path.Combine(_box, ".intercom"));
        return FileLock.TryAcquire(Path.Combine(_box, ".intercom", "publish.lock"))!;
    }

    /// <summary>Acknowledged requests written straight into the mailbox at <c>T0</c>, each with its receipt and its
    /// progress text, as <c>respond --receipt</c> would leave them: the requests have the odd numbers from 01, the
    /// receipts the even ones.</summary>
    private List<string> AcknowledgedRequests(int count)
    {
        var requests = new List<string>();
        for (var index = 0; index < count; index++)
        {
            var number = (2 * index) + 1;
            var request = MailboxFiles.Publish(_box, number, "requester", "reviewer", LetterHeader.ForRequest(T0));
            FromReviewer(number + 1, LetterHeader.ForReceipt(new LetterName(number, "requester", "reviewer"), At(0.5)));
            Directory.CreateDirectory(Path.GetDirectoryName(NotePath(request))!);
            File.WriteAllText(NotePath(request), "base=0\nMég dolgozom rajta.");
            requests.Add(request);
        }

        return requests;
    }

    [Fact]
    public async Task Receipt_InTime_ShouldPublishItAndRegisterTheProgressText()
    {
        var request = await SendAsync();
        _clock.Now = At(0.5);

        var (code, lines) = await ReceiptAsync(request);

        code.ShouldBe(ExitCodes.Done);
        lines.ShouldBe([
            "SENT 02_reviewer_to_requester.md sent=2026-12-12T10:00:30Z",
            "OPEN 01_requester_to_reviewer.md acknowledged deadline=2026-12-12T10:20:30Z " +
            "next-progress=2026-12-12T10:19:00Z progress-left=3",
        ]);
        File.ReadAllText(Path.Combine(_box, "02_reviewer_to_requester.md")).ShouldBe(
            "<!-- forge-intercom: receipt 01_requester_to_reviewer.md sent=2026-12-12T10:00:30.0000000Z -->\n\n" +
            "Megkaptam.");
        File.ReadAllText(NotePath(request)).ShouldBe("base=0\nMég dolgozom rajta.");
    }

    [Fact]
    public async Task Receipt_AfterTheWindow_ShouldSayLateAndStartTheClock()
    {
        var request = await SendAsync();
        _clock.Now = At(3);

        var (_, lines) = await ReceiptAsync(request);

        lines.ShouldBe([
            "SENT 02_reviewer_to_requester.md sent=2026-12-12T10:03:00Z (late)",
            "OPEN 01_requester_to_reviewer.md acknowledged late-receipt deadline=2026-12-12T10:23:00Z " +
            "next-progress=2026-12-12T10:22:00Z progress-left=3",
        ]);
    }

    [Fact]
    public async Task Receipt_Twice_ShouldSayAlreadyAndChangeNothing()
    {
        var request = await SendAsync();
        await ReceiptAsync(request);

        var (code, lines) = await ReceiptAsync(request, "Another text.");

        code.ShouldBe(ExitCodes.Done);
        lines.Single().ShouldBe("ALREADY 02_reviewer_to_requester.md");
        Box.ReadLetters().Count.ShouldBe(2);
        File.ReadAllText(NotePath(request)).ShouldBe("base=0\nMég dolgozom rajta.");
    }

    [Fact]
    public async Task TwoReceiptsAtOnce_ShouldPublishOne()
    {
        var request = await SendAsync();

        var results = await Task.WhenAll(ReceiptAsync(request), ReceiptAsync(request));

        results.Count(result => result.Lines[0].StartsWith("SENT ", StringComparison.Ordinal)).ShouldBe(1);
        results.Count(result => result.Lines[0].StartsWith("ALREADY ", StringComparison.Ordinal)).ShouldBe(1);
        Box.ReadLetters().Count(letter => letter.Header?.Kind == LetterKind.Receipt).ShouldBe(1);
    }

    [Fact]
    public async Task AnAnsweredRequest_ShouldSayClosedToEveryForm()
    {
        var request = await SendAsync();
        await ReceiptAsync(request);
        (await ReplyAsync(request)).Lines.Single()
            .ShouldBe("SENT 03_reviewer_to_requester.md sent=2026-12-12T10:00:00Z");
        File.Exists(NotePath(request)).ShouldBeFalse();

        (await ReceiptAsync(request)).Lines.Single().ShouldBe("CLOSED 03_reviewer_to_requester.md");
        (await Run("respond", request, "--progress", "x")).Lines.Single()
            .ShouldBe("CLOSED 03_reviewer_to_requester.md");
        (await Run("respond", request, "--renew")).Lines.Single().ShouldBe("CLOSED 03_reviewer_to_requester.md");
        (await ReplyAsync(request)).Lines.Single().ShouldBe("CLOSED 03_reviewer_to_requester.md");
        Box.ReadLetters().Count.ShouldBe(3);
    }

    [Theory]
    [InlineData("respond")]
    [InlineData("respond|R")]
    [InlineData("respond|R|--receipt|x")]
    [InlineData("respond|R|--receipt|x|--progress|y|--reply|-")]
    [InlineData("respond|R|--receipt| |--progress|y")]
    [InlineData("respond|R|--receipt|x|--progress| ")]
    [InlineData("respond|R|--renew|--reply|-")]
    [InlineData("respond|R|--progress|x|--bogus")]
    [InlineData("respond|nonsense|--progress|x")]
    [InlineData("respond|07_requester_to_reviewer.md|--progress|x")]
    [InlineData("respond|R|--progress|x|--as|requester")]
    [InlineData("inbox|--minutes|x")]
    [InlineData("inbox|--minutes|10081")]
    [InlineData("pending|extra")]
    [InlineData("read|R|--as|someone")]
    public async Task AWrongCall_ShouldExitOneWithOneErrorLine(string arguments)
    {
        var request = await SendAsync();

        var (code, lines) = await Run(arguments.Split('|').Select(part => part == "R" ? request : part).ToArray());

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldStartWith("ERROR ");
    }

    [Fact]
    public async Task Respond_ToALetterThatIsNotTheRequestersRequest_ShouldBeAWrongCall()
    {
        MailboxFiles.Publish(_box, 1, "reviewer", "requester", LetterHeader.ForRequest(T0));
        var request = await SendAsync();
        FromReviewer(3, LetterHeader.ForReceipt(new LetterName(2, "requester", "reviewer"), T0));

        (await ReceiptAsync("01_reviewer_to_requester.md")).Lines.Single().ShouldStartWith("ERROR ");
        (await ReceiptAsync("03_reviewer_to_requester.md")).Lines.Single().ShouldStartWith("ERROR ");
        (await ReceiptAsync(request)).ExitCode.ShouldBe(ExitCodes.Done);
    }

    [Fact]
    public async Task Progress_ShouldChangeOnlyTheText_AndOnlyAfterTheReceipt()
    {
        var request = await SendAsync();

        var (code, lines) = await Run("respond", request, "--progress", "Új szöveg.");
        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("no receipt yet");

        await ReceiptAsync(request);
        (await Run("respond", request, "--progress", "Új szöveg.")).Lines.Single()
            .ShouldBe($"PROGRESS-TEXT {request}");
        File.ReadAllText(NotePath(request)).ShouldBe("base=0\nÚj szöveg.");
    }

    [Fact]
    public async Task Reply_BeforeTheReceipt_InsideTheWindow_ShouldBeInTimeForTheRequester()
    {
        var request = await SendAsync();
        _clock.Now = At(1);

        (await ReplyAsync(request)).Lines.Single()
            .ShouldBe("SENT 02_reviewer_to_requester.md sent=2026-12-12T10:01:00Z");

        var (_, lines) = await _tool.RunAsync($"wait {request}").WaitAsync(Patience);
        lines[^1].ShouldBe("REPLY 02_reviewer_to_requester.md");
    }

    [Fact]
    public async Task Reply_AfterTheLiveDeadline_ShouldSayLate()
    {
        var request = await SendAsync();
        await ReceiptAsync(request);
        _clock.Now = At(20.5);

        (await ReplyAsync(request)).Lines.Single().ShouldBe(
            "SENT 03_reviewer_to_requester.md sent=2026-12-12T10:20:30Z (late)");
    }

    [Fact]
    public async Task Reply_FromAFile_ShouldReadItFromTheCallersFolder()
    {
        var request = await SendAsync();
        _temp.WriteFile("work/reply.md", "# Válasz\n\nRendben.\n");

        (await Run("respond", request, "--reply", "reply.md")).ExitCode.ShouldBe(ExitCodes.Done);

        File.ReadAllText(Path.Combine(_box, "02_reviewer_to_requester.md")).ShouldEndWith("\n\n# Válasz\n\nRendben.\n");
    }

    [Fact]
    public async Task Reply_Empty_ShouldBeAWrongCall()
    {
        var request = await SendAsync();

        var (code, lines) = await ReplyAsync(request, "  \n");

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("empty");
    }

    [Fact]
    public async Task AnUnreadableOwnLetter_ShouldHoldByTheTimePassed_NotByAClockCorrection()
    {
        // The reviewer, letter 88: how long the hold has lasted is measured on the monotonic clock, so a correction of
        // the operating system's clock neither ends it early nor makes it last longer.
        var request = await SendAsync();
        var reply = Path.Combine(_box, FromReviewer(2, LetterHeader.ForReply(Request(1, T0).Name, At(0.2))));
        Task<(int ExitCode, IReadOnlyList<string> Lines)> run;
        using (new FileStream(reply, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            run = ReceiptAsync(request);
            await StillRunning(run);
            _clock.Correct(TimeSpan.FromHours(1));
            await StillRunning(run);
        }

        (await run).Lines.Single().ShouldBe("CLOSED 02_reviewer_to_requester.md");
    }

    [Fact]
    public async Task AnUnreadableOwnLetter_ShouldHoldTheReceipt_ThenGiveUp()
    {
        // Plan, chapter 17.3: an own letter after the request that cannot be read may be the receipt or the reply.
        var request = await SendAsync();
        using (new FileStream(Path.Combine(_box, "02_reviewer_to_requester.md"), FileMode.CreateNew,
                   FileAccess.ReadWrite, FileShare.None))
        {
            var run = ReceiptAsync(request);
            await StillRunning(run);
            _clock.Now = At(0.6);

            var (code, lines) = await run;

            code.ShouldBe(ExitCodes.Unusable);
            lines.Single().ShouldStartWith("MAILBOX-ERROR ");
        }

        Box.ReadLetters().Count.ShouldBe(2);
    }

    [Fact]
    public async Task AnUnreadableOwnReply_OnceReadable_ShouldLeaveNothingToPublish()
    {
        // The reviewer, letter 85: an unreadable own final reply, before respond --receipt.
        var request = await SendAsync();
        var reply = Path.Combine(_box, FromReviewer(2, LetterHeader.ForReply(Request(1, T0).Name, T0)));
        Task<(int ExitCode, IReadOnlyList<string> Lines)> run;
        using (new FileStream(reply, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            run = ReceiptAsync(request);
            await StillRunning(run);
        }

        (await run).Lines.Single().ShouldBe("CLOSED 02_reviewer_to_requester.md");
        Box.ReadLetters().Count.ShouldBe(2);
    }

    [Fact]
    public async Task AnUnreadableLetterOfAnotherPair_ShouldNotHoldTheReceipt()
    {
        var request = await SendAsync();
        using (new FileStream(Path.Combine(_box, "02_reviewer_to_someone.md"), FileMode.CreateNew,
                   FileAccess.ReadWrite, FileShare.None))
        {
            var (code, lines) = await ReceiptAsync(request);

            code.ShouldBe(ExitCodes.Done);
            lines[0].ShouldStartWith("SENT 03_reviewer_to_requester.md ");
        }
    }

    [Fact]
    public async Task AReplyWhoseNoteCannotGo_ShouldStand_AndNoProgressLetterFollows()
    {
        // The reviewer, letter 85: the cleanup's failure must not turn a published reply into a failure.
        var request = await SendAsync();
        await ReceiptAsync(request);
        using (new FileStream(NotePath(request), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var (code, lines) = await ReplyAsync(request);

            code.ShouldBe(ExitCodes.Done);
            lines.Single().ShouldStartWith("SENT 03_reviewer_to_requester.md ");
        }

        File.Exists(NotePath(request)).ShouldBeTrue();
        (await ReceiptAsync(request)).Lines.Single().ShouldBe("CLOSED 03_reviewer_to_requester.md");

        _clock.Now = At(19.5);
        var (inbox, output) = StartInbox();
        await output.WaitForAsync("WATCHING ", Patience);
        for (var attempt = 0; attempt < 200 && File.Exists(NotePath(request)); attempt++)
        {
            await Task.Delay(10);
        }

        File.Exists(NotePath(request)).ShouldBeFalse();
        await NoLine(output, "PROGRESS");
        await Stop(inbox);
    }

    [Fact]
    public async Task Renew_ShouldGiveAFullBudget_ButNotAfterTheDeadline()
    {
        var request = await SendAsync();
        (await Run("respond", request, "--renew")).Lines.Single().ShouldContain("no receipt yet");
        await ReceiptAsync(request);

        (await Run("respond", request, "--renew", "--progress", "Tovább.")).Lines.Single()
            .ShouldBe($"RENEWED {request} progress-left=3");
        File.ReadAllText(NotePath(request)).ShouldBe("base=0\nTovább.");

        _clock.Now = At(20.5);
        (await Run("respond", request, "--renew")).Lines.Single()
            .ShouldBe($"OVERDUE {request} deadline=2026-12-12T10:20:00Z");
    }

    [Fact]
    public async Task Renew_WithoutAnyText_ShouldBeAWrongCall()
    {
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1, T0).Name, T0));

        var (code, lines) = await Run("respond", request, "--renew");

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("no progress text");
    }

    [Fact]
    public async Task Pending_ShouldListTheOpenRequests()
    {
        var first = await SendAsync();
        await ReceiptAsync(first);
        var second = await SendAsync();
        FromReviewer(4, LetterHeader.ForReceipt(new LetterName(3, "requester", "reviewer"), T0));
        var third = await SendAsync();
        var answered = await SendAsync();
        await ReplyAsync(answered);

        var (code, lines) = await Run("pending");

        code.ShouldBe(ExitCodes.Done);
        lines.Skip(1).ShouldBe([
            "INBOX none",
            $"OPEN {first} acknowledged deadline=2026-12-12T10:20:00Z next-progress=2026-12-12T10:19:00Z " +
            "progress-left=3",
            $"OPEN {second} acknowledged deadline=2026-12-12T10:20:00Z no-progress-text",
            $"OPEN {third} awaiting-receipt deadline=2026-12-12T10:02:00Z",
            "PENDING 3",
        ]);

        _clock.Now = At(20.5);
        (await Run("pending")).Lines[2].ShouldBe(
            $"OPEN {first} acknowledged deadline=2026-12-12T10:20:00Z expired progress-left=3");
    }

    [Fact]
    public async Task Pending_WhileTheInboxLockIsHeldWithoutAnInstanceFile_ShouldSayRunningWithAnUnknownInstance()
    {
        var folder = Path.Combine(_box, ".intercom", "reviewer");
        Directory.CreateDirectory(folder);
        using var held = new FileStream(Path.Combine(folder, "watch.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);

        (await Run("pending")).Lines[1].ShouldBe("INBOX running instance=unknown");
    }

    [Fact]
    public async Task Inbox_ShouldReportEveryOpenRequestOnce_AndRunUntilStopped()
    {
        var request = await SendAsync();
        var (run, output) = StartInbox();

        (await output.WaitForAsync("WATCHING ", Patience)).ShouldContain(" until stopped as reviewer, instance ");
        (await output.WaitForAsync("REQUEST ", Patience)).ShouldBe(
            $"REQUEST {request} awaiting-receipt deadline=2026-12-12T10:02:00Z path={Path.Combine(_box, request)}");
        var second = await SendAsync();
        await output.WaitForAsync($"REQUEST {second} ", Patience);
        await NoLine(output, "PROGRESS");
        output.Lines.Count(line => line.StartsWith($"REQUEST {request} ", StringComparison.Ordinal)).ShouldBe(1);

        await Stop(run);
        output.Lines[^1].ShouldBe("STOPPED");
    }

    [Fact]
    public async Task Inbox_AfterARestart_ShouldSayTheRequestIsAcknowledged()
    {
        var request = await SendAsync();
        await ReceiptAsync(request);

        var (run, output) = StartInbox();

        (await output.WaitForAsync("REQUEST ", Patience)).ShouldStartWith(
            $"REQUEST {request} acknowledged deadline=2026-12-12T10:20:00Z path=");
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_ShouldSendTheProgressLettersWhenDue_WithinTheBudget_AndARenewalGivesMore()
    {
        var request = await SendAsync();
        await ReceiptAsync(request);
        var (run, output) = StartInbox();
        await output.WaitForAsync("REQUEST ", Patience);

        _clock.Now = At(19);
        (await output.WaitForAsync("PROGRESS ", Patience)).ShouldBe(
            $"PROGRESS 03_reviewer_to_requester.md for {request} until 2026-12-12T10:40:00Z");
        File.ReadAllText(Path.Combine(_box, "03_reviewer_to_requester.md")).ShouldBe(
            "<!-- forge-intercom: progress:1 01_requester_to_reviewer.md sent=2026-12-12T10:19:00.0000000Z -->" +
            "\n\nMég dolgozom rajta.");
        _clock.Now = At(39);
        await WaitForCount(output, "PROGRESS ", 2);
        _clock.Now = At(59);
        await WaitForCount(output, "PROGRESS ", 3);
        output.Lines.ShouldContain($"PROGRESS 05_reviewer_to_requester.md for {request} until 2026-12-12T11:20:00Z");

        _clock.Now = At(79);
        (await output.WaitForAsync("PROGRESS-SKIPPED ", Patience)).ShouldBe(
            $"PROGRESS-SKIPPED {request} due=2026-12-12T11:19:00Z: limit reached");
        (await Run("respond", request, "--progress", "Még mindig.")).ExitCode.ShouldBe(ExitCodes.Done);
        await NoLine(output, "PROGRESS 06");

        (await Run("respond", request, "--renew")).Lines.Single().ShouldBe($"RENEWED {request} progress-left=3");
        (await output.WaitForAsync("PROGRESS 06", Patience)).ShouldBe(
            $"PROGRESS 06_reviewer_to_requester.md for {request} until 2026-12-12T11:40:00Z");
        File.ReadAllText(Path.Combine(_box, "06_reviewer_to_requester.md")).ShouldEndWith("\n\nMég mindig.");

        (await ReplyAsync(request)).ExitCode.ShouldBe(ExitCodes.Done);
        var (_, lines) = await _tool.RunAsync($"wait {request}").WaitAsync(Patience);
        lines.Count(line => line.StartsWith("PROGRESS ", StringComparison.Ordinal)).ShouldBe(4);
        lines[^1].ShouldBe("REPLY 07_reviewer_to_requester.md");
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_ARestart_ShouldNotRenewTheBudget()
    {
        _tool.With("FORGE_INTERCOM_PROGRESS_LIMIT", "1");
        var request = await SendAsync();
        await ReceiptAsync(request);
        _clock.Now = At(19);
        var (first, output) = StartInbox();
        await output.WaitForAsync("PROGRESS ", Patience);
        await Stop(first);

        _clock.Now = At(39);
        using var again = new CancellationTokenSource();
        var (second, restarted) = _tool.StartArgs(["inbox"], again.Token);
        (await restarted.WaitForAsync("PROGRESS-SKIPPED ", Patience)).ShouldEndWith(": limit reached");
        await again.CancelAsync();
        (await second.WaitAsync(Patience)).ShouldBe(ExitCodes.Done);
    }

    [Fact]
    public async Task Inbox_WithoutAProgressText_ShouldSkipAndSaySo()
    {
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1, T0).Name, T0));
        _clock.Now = At(19);

        var (run, output) = StartInbox();

        (await output.WaitForAsync("PROGRESS-SKIPPED ", Patience)).ShouldBe(
            $"PROGRESS-SKIPPED {request} due=2026-12-12T10:19:00Z: no progress text");
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_AMissedDuePoint_ShouldBeCaughtUpAtTheStart()
    {
        var request = await SendAsync();
        await ReceiptAsync(request);
        _clock.Now = At(19.9);

        var (run, output) = StartInbox();

        (await output.WaitForAsync("PROGRESS ", Patience)).ShouldBe(
            $"PROGRESS 03_reviewer_to_requester.md for {request} until 2026-12-12T10:40:00Z");
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_AfterTheLiveDeadline_ShouldSayOverdue_AndSendNothing()
    {
        var request = await SendAsync();
        await ReceiptAsync(request);
        _clock.Now = At(20.5);

        var (run, output) = StartInbox();

        (await output.WaitForAsync("OVERDUE ", Patience)).ShouldBe(
            $"OVERDUE {request} deadline=2026-12-12T10:20:00Z");
        await NoLine(output, "PROGRESS");
        Box.ReadLetters().Count.ShouldBe(2);
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_AProgressLetterStampedAfterTheDeadline_ShouldNotAppear()
    {
        // Plan, chapter 17.4: the guard on every attempt. The body is written before the deadline, the stamp is
        // taken after it, so the letter would extend nothing: it must not be published.
        var request = await SendAsync();
        await ReceiptAsync(request);
        _clock.Now = At(19.99);
        _tool.AfterBodyWritten = () => _clock.Now = At(20.5);

        var (run, output) = StartInbox();

        (await output.WaitForAsync("OVERDUE ", Patience)).ShouldBe(
            $"OVERDUE {request} deadline=2026-12-12T10:20:00Z");
        output.Lines.ShouldNotContain(line => line.StartsWith("PROGRESS ", StringComparison.Ordinal));
        Box.ReadLetters().Count.ShouldBe(2);
        Directory.EnumerateFiles(Path.Combine(_box, ".intercom"), "*.tmp").ShouldBeEmpty();
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_AProgressLetterStampedAtTheDeadlineItself_ShouldAppear()
    {
        // A stamp at the deadline itself is in time (plan, chapter 4), for the guard as for the requester.
        var request = await SendAsync();
        await ReceiptAsync(request);
        _clock.Now = At(19.99);
        _tool.AfterBodyWritten = () => _clock.Now = At(20);

        var (run, output) = StartInbox();

        (await output.WaitForAsync("PROGRESS ", Patience)).ShouldBe(
            $"PROGRESS 03_reviewer_to_requester.md for {request} until 2026-12-12T10:40:00Z");
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_OverdueAfterALateReceipt_WhileTheRequestersWaitStaysNoReceipt()
    {
        // The reviewer, letter 85: OVERDUE says only what the reviewer can measure.
        var request = await SendAsync();
        _clock.Now = At(3);
        await ReceiptAsync(request);
        (await _tool.RunAsync($"wait {request}").WaitAsync(Patience)).Lines[^1].ShouldStartWith("NO-RECEIPT ");

        _clock.Now = At(23.5);
        var (run, output) = StartInbox();

        (await output.WaitForAsync("OVERDUE ", Patience)).ShouldBe(
            $"OVERDUE {request} deadline=2026-12-12T10:23:00Z");
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_AnUnreadableOwnReply_ShouldHoldTheProgressLetter_AndNoneAfterIt()
    {
        var request = await SendAsync();
        await ReceiptAsync(request);
        var reply = Path.Combine(_box, FromReviewer(3, LetterHeader.ForReply(Request(1, T0).Name, At(10))));
        _clock.Now = At(19);
        (Task<int> Run, SynchronizedLines Output) inbox;
        using (new FileStream(reply, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            inbox = StartInbox();
            await inbox.Output.WaitForAsync("WATCHING ", Patience);
            await NoLine(inbox.Output, "PROGRESS");
        }

        await NoLine(inbox.Output, "PROGRESS");
        Box.ReadLetters().Count.ShouldBe(3);
        await Stop(inbox.Run);
    }

    [Fact]
    public async Task Inbox_ABlockedProgressLetter_ShouldNotHoldBackANewRequest()
    {
        // The reviewer, letter 85: a new request's receipt window must not wait for a blocked progress letter.
        var request = await SendAsync();
        await ReceiptAsync(request);
        _clock.Now = At(19);
        var publishLock = FileLock.TryAcquire(Path.Combine(_box, ".intercom", "publish.lock"))!;
        (Task<int> Run, SynchronizedLines Output) inbox;
        try
        {
            inbox = StartInbox();
            await inbox.Output.WaitForAsync($"REQUEST {request} ", Patience);
            MailboxFiles.Publish(_box, 3, "requester", "reviewer", LetterHeader.ForRequest(At(19)));
            await inbox.Output.WaitForAsync("REQUEST 03_requester_to_reviewer.md awaiting-receipt ",
                TimeSpan.FromSeconds(5));
            inbox.Output.Lines.ShouldNotContain(line => line.StartsWith("PROGRESS", StringComparison.Ordinal));
        }
        finally
        {
            publishLock.Dispose();
        }

        (await inbox.Output.WaitForAsync("PROGRESS ", Patience)).ShouldStartWith(
            "PROGRESS 04_reviewer_to_requester.md for 01_requester_to_reviewer.md ");
        await Stop(inbox.Run);
    }

    [Fact]
    public async Task Inbox_ShouldReportAnUnmarkedLetterOfTheRequester_UntilTheReviewerReadsIt()
    {
        MailboxFiles.Publish(_box, 1, "requester", "reviewer", header: null, "# By hand\n");
        var (first, output) = StartInbox();
        (await output.WaitForAsync("NEW ", Patience)).ShouldBe(
            $"NEW 01_requester_to_reviewer.md path={Path.Combine(_box, First)}");
        await Stop(first);

        (await Run("read", First, "--as", "reviewer")).Lines.Single().ShouldBe($"READ {First}");
        using var again = new CancellationTokenSource();
        var (second, restarted) = _tool.StartArgs(["inbox"], again.Token);
        await restarted.WaitForAsync("WATCHING ", Patience);
        await NoLine(restarted, "NEW ");
        await again.CancelAsync();
        (await second.WaitAsync(Patience)).ShouldBe(ExitCodes.Done);
    }

    [Fact]
    public async Task Inbox_WithMinutes_ShouldEndWithATimeout()
    {
        var (run, output) = StartInbox("--minutes", "1");

        (await output.WaitForAsync("WATCHING ", Patience)).ShouldContain(" until 2026-12-12T10:01:00Z as reviewer, ");
        _clock.Now = At(1.5);

        (await run.WaitAsync(Patience)).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldBe("TIMEOUT after 1 min");
    }

    [Fact]
    public async Task Reply_BeforeTheReceipt_AfterTheWindow_ShouldBeLate()
    {
        var request = await SendAsync();
        _clock.Now = At(3);

        (await ReplyAsync(request)).Lines.Single()
            .ShouldBe("SENT 02_reviewer_to_requester.md sent=2026-12-12T10:03:00Z (late)");
        (await _tool.RunAsync($"wait {request}").WaitAsync(Patience)).Lines[^1].ShouldStartWith("NO-RECEIPT ");
    }

    [Fact]
    public async Task ANoteWithoutAReceipt_ShouldSendNothing_UntilTheReceiptIsPublished()
    {
        // An interruption between the text and the receipt (plan, chapter 17.3).
        var request = await SendAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(NotePath(request))!);
        File.WriteAllText(NotePath(request), "base=0\nRégi szöveg.");
        _clock.Now = At(19);
        var (run, output) = StartInbox();
        await output.WaitForAsync("REQUEST ", Patience);
        await NoLine(output, "PROGRESS");

        (await ReceiptAsync(request)).Lines[0]
            .ShouldBe("SENT 02_reviewer_to_requester.md sent=2026-12-12T10:19:00Z (late)");

        File.ReadAllText(NotePath(request)).ShouldBe("base=0\nMég dolgozom rajta.");
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_ARequestPastItsWindowWithoutAReceipt_ShouldHaveNoDeadline()
    {
        var request = await SendAsync();
        _clock.Now = At(3);

        var (run, output) = StartInbox();

        (await output.WaitForAsync("REQUEST ", Patience)).ShouldBe(
            $"REQUEST {request} no-receipt path={Path.Combine(_box, request)}");
        await NoLine(output, "OVERDUE");
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_WithAProgressLimitOfZero_ShouldSendNone()
    {
        _tool.With("FORGE_INTERCOM_PROGRESS_LIMIT", "0");
        var request = await SendAsync();
        (await ReceiptAsync(request)).Lines[1].ShouldEndWith(" progress-left=0");
        _clock.Now = At(19);

        var (run, output) = StartInbox();

        (await output.WaitForAsync("PROGRESS-SKIPPED ", Patience)).ShouldEndWith(": limit reached");
        await NoLine(output, "PROGRESS ");
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_AHeldNote_ShouldNotHoldTheRound()
    {
        // The reviewer, letter 85: a foreign handle on a file of a due progress letter must not hold back a new
        // request; the attempt is tried again every round, reported once after stuckSeconds, and the inbox goes on.
        _tool.With("FORGE_INTERCOM_STUCK_SECONDS", "1");
        var request = await SendAsync();
        await ReceiptAsync(request);
        _clock.Now = At(19);
        (Task<int> Run, SynchronizedLines Output) inbox;
        using (new FileStream(NotePath(request), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            inbox = StartInbox();
            await inbox.Output.WaitForAsync($"REQUEST {request} ", Patience);
            var second = await SendAsync();
            await inbox.Output.WaitForAsync($"REQUEST {second} ", TimeSpan.FromSeconds(5));
            (await inbox.Output.WaitForAsync("PROGRESS-SKIPPED ", Patience)).ShouldStartWith(
                $"PROGRESS-SKIPPED {request} due=2026-12-12T10:19:00Z: blocked: ");
            inbox.Run.IsCompleted.ShouldBeFalse();
        }

        (await inbox.Output.WaitForAsync("PROGRESS ", Patience)).ShouldStartWith(
            $"PROGRESS 04_reviewer_to_requester.md for {request} ");
        await Stop(inbox.Run);
    }

    [Fact]
    public async Task Inbox_AnUnreadableOwnReplyAfterTheDeadline_ShouldNotSayOverdue()
    {
        // The reviewer may have answered: OVERDUE would claim there is no reply.
        var request = await SendAsync();
        await ReceiptAsync(request);
        var reply = Path.Combine(_box, FromReviewer(3, LetterHeader.ForReply(Request(1, T0).Name, At(10))));
        _clock.Now = At(20.5);
        (Task<int> Run, SynchronizedLines Output) inbox;
        using (new FileStream(reply, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            inbox = StartInbox();
            await inbox.Output.WaitForAsync("WATCHING ", Patience);
            await NoLine(inbox.Output, "OVERDUE");
        }

        await NoLine(inbox.Output, "OVERDUE");
        await Stop(inbox.Run);
    }

    [Fact]
    public async Task Inbox_AClockCorrection_ShouldNotReportAnUnreadableOwnLetterEarly()
    {
        // The reviewer, letter 88: how long an own letter has been unreadable is measured on the monotonic clock.
        var request = await SendAsync();
        await ReceiptAsync(request);
        var reply = Path.Combine(_box, FromReviewer(3, LetterHeader.ForReply(Request(1, T0).Name, At(10))));
        _clock.Now = At(19);
        (Task<int> Run, SynchronizedLines Output) inbox;
        using (new FileStream(reply, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            inbox = StartInbox();
            await inbox.Output.WaitForAsync("WATCHING ", Patience);
            _clock.Correct(TimeSpan.FromMinutes(5));
            await NoLine(inbox.Output, "UNREADABLE");

            _clock.Now = _clock.Now.AddSeconds(30);
            (await inbox.Output.WaitForAsync("UNREADABLE ", Patience)).ShouldStartWith(
                "UNREADABLE 03_reviewer_to_requester.md: ");
        }

        await NoLine(inbox.Output, "OVERDUE");
        await Stop(inbox.Run);
    }

    [Fact]
    public async Task Inbox_AnInTimeReplyRenamedUnderTheLock_ShouldNeverBeCalledOverdue()
    {
        // The reviewer, letter 88: a reply stamped in time stays out of sight until its rename, under the publish lock.
        // A look without the lock must not call its request overdue; the other expired request shows the inbox works.
        var first = await SendAsync();
        await ReceiptAsync(first);
        var second = await SendAsync();
        await ReceiptAsync(second);
        _clock.Now = At(20.5);
        (Task<int> Run, SynchronizedLines Output) inbox;
        using (TakePublishLock())
        {
            inbox = StartInbox();
            await inbox.Output.WaitForAsync($"REQUEST {second} ", Patience);
            MailboxFiles.Publish(_box, 5, "requester", "reviewer", LetterHeader.ForRequest(At(20.5)));
            await inbox.Output.WaitForAsync("REQUEST 05_requester_to_reviewer.md ", Patience);
            inbox.Output.Lines.ShouldNotContain(line => line.StartsWith("OVERDUE", StringComparison.Ordinal));
            FromReviewer(6, LetterHeader.ForReply(Request(1, T0).Name, At(19.5)));
        }

        (await inbox.Output.WaitForAsync("OVERDUE ", Patience)).ShouldBe(
            $"OVERDUE {second} deadline=2026-12-12T10:20:00Z");
        await NoLine(inbox.Output, $"OVERDUE {first} ");
        await Stop(inbox.Run);
    }

    [Fact]
    public async Task Inbox_ManyDueProgressLettersBehindATakenLock_ShouldNotHoldBackANewRequest()
    {
        // The reviewer, letter 88: the publish lock is tried once a round, not once a due request, so a round behind a
        // taken lock stays short however many letters are due; each of them is still reported after stuckSeconds.
        _tool.With("FORGE_INTERCOM_STUCK_SECONDS", "1");
        var requests = AcknowledgedRequests(30);
        _clock.Now = At(19);
        (Task<int> Run, SynchronizedLines Output) inbox;
        using (TakePublishLock())
        {
            inbox = StartInbox();
            await inbox.Output.WaitForAsync($"REQUEST {requests[^1]} ", Patience);
            MailboxFiles.Publish(_box, 61, "requester", "reviewer", LetterHeader.ForRequest(At(19)));
            await inbox.Output.WaitForAsync("REQUEST 61_requester_to_reviewer.md ", Patience);

            // Written right after a round's look: a lock tried once a request would keep it unseen for 30 x 100 ms.
            MailboxFiles.Publish(_box, 62, "requester", "reviewer", LetterHeader.ForRequest(At(19)));
            var latency = System.Diagnostics.Stopwatch.StartNew();
            await inbox.Output.WaitForAsync("REQUEST 62_requester_to_reviewer.md ", Patience);
            latency.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1.5));

            await WaitForCount(inbox.Output, "PROGRESS-SKIPPED ", 30);
            inbox.Output.Lines.Where(line => line.StartsWith("PROGRESS-SKIPPED ", StringComparison.Ordinal))
                .ShouldAllBe(line => line.EndsWith(": blocked: another publisher holds the publish lock"));
        }

        await WaitForCount(inbox.Output, "PROGRESS ", 30);
        await Stop(inbox.Run);
    }

    [Fact]
    public async Task Inbox_SlowProgressLetters_ShouldNotHoldBackANewRequest()
    {
        // The reviewer, letter 88: under the lock a round does about a moment's work, and the rest waits for the next
        // round, after its look at new requests. The requester's send gets the lock between two rounds.
        _tool.With("FORGE_INTERCOM_POLL_MILLISECONDS", "100");
        AcknowledgedRequests(20);
        _clock.Now = At(19);
        _tool.AfterBodyWritten = () => Thread.Sleep(150);
        var (run, output) = StartInbox();
        _tool.AfterBodyWritten = null;
        await output.WaitForAsync("PROGRESS ", Patience);

        var latency = System.Diagnostics.Stopwatch.StartNew();
        var request = await SendAsync();
        await output.WaitForAsync($"REQUEST {request} ", Patience);

        // All 20 in one round would hold the lock and the look for the rest of them, up to 19 x 150 ms.
        latency.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1.2));
        await WaitForCount(output, "PROGRESS ", 20);
        await Stop(run);
    }

    [Fact]
    public async Task Inbox_AProgressLetterThatFailsSlowly_ShouldNotKeepTheNextOneWaiting()
    {
        // The reviewer, letter 88: the next round goes on from the next due request, so one that takes the round's
        // moment and fails cannot keep the others waiting behind it.
        var requests = AcknowledgedRequests(2);
        _clock.Now = At(19);
        var attempts = 0;
        _tool.AfterBodyWritten = () =>
        {
            Thread.Sleep(150);
            if (Interlocked.Increment(ref attempts) == 1)
            {
                throw new IOException("A scanner holds the file.");
            }
        };
        var (run, output) = StartInbox();

        (await output.WaitForAsync("PROGRESS ", Patience)).ShouldStartWith(
            $"PROGRESS 05_reviewer_to_requester.md for {requests[1]} ");
        await WaitForCount(output, "PROGRESS ", 2);
        output.Lines.Last(line => line.StartsWith("PROGRESS ", StringComparison.Ordinal)).ShouldStartWith(
            $"PROGRESS 06_reviewer_to_requester.md for {requests[0]} ");
        await Stop(run);
    }
}
