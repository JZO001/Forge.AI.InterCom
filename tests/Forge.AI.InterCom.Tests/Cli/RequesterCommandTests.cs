using Forge.AI.InterCom.Cli;
using Forge.AI.InterCom.Hosting;
using Forge.AI.InterCom.Protocol;
using static Forge.AI.InterCom.Tests.Letters;

namespace Forge.AI.InterCom.Tests.Cli;

/// <summary>
/// The requester's commands, run in this process against a temporary mailbox with the default protocol times and a
/// manual clock: every decision follows the test's clock, so no test depends on how fast the machine is. The
/// reviewer's letters are written by the tests, by the public schema, stamped by the same clock.
/// </summary>
public sealed class RequesterCommandTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly TempFolder _temp = new();
    private readonly ManualClock _clock = new(T0);
    private readonly string _box;
    private readonly ToolRunner _tool;

    public RequesterCommandTests()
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

    public void Dispose() => _temp.Dispose();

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

    /// <summary>Awaits a started command, never longer than the patience: a broken rule fails, it does not
    /// hang.</summary>
    private static Task<int> Finish(Task<int> run) => run.WaitAsync(Patience);

    /// <summary>Gives the tool a few polls by the wall clock, then checks that it has not ended.</summary>
    private static async Task StillRunning(Task<int> run)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(150));
        run.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Send_ShouldPublishTheDraftWithARequestHeader()
    {
        var draft = _temp.WriteFile("work/draft.md", "# Terv: árvíztűrő tükörfúrógép\n\nBody.\n");

        var (code, lines) = await _tool.RunAsync($"send {draft}");

        code.ShouldBe(ExitCodes.Done);
        lines.Single().ShouldBe("SENT 01_requester_to_reviewer.md sent=2026-12-12T10:00:00Z");
        File.ReadAllText(Path.Combine(_box, "01_requester_to_reviewer.md")).ShouldBe(
            "<!-- forge-intercom: request sent=2026-12-12T10:00:00.0000000Z -->\n\n" +
            "# Terv: árvíztűrő tükörfúrógép\n\nBody.\n");
    }

    [Theory]
    [InlineData("send")]
    [InlineData("send missing.md")]
    [InlineData("send - --bogus")]
    [InlineData("wait")]
    [InlineData("watch --minutes x")]
    [InlineData("watch --minutes NaN")]
    [InlineData("watch --minutes Infinity")]
    [InlineData("watch --minutes 1e300")]
    [InlineData("watch --minutes 10081")]
    [InlineData("frobnicate")]
    [InlineData("")]
    public async Task AWrongCall_ShouldExitOneWithOneErrorLine(string arguments)
    {
        var (code, lines) = await _tool.RunAsync(arguments);

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldStartWith("ERROR ");
    }

    [Fact]
    public async Task AnUnexpectedFault_ShouldStillBeOneLineAndExitTwo()
    {
        var output = new SynchronizedLines();
        var context = new ToolContext(_tool.StartDirectory,
            name => name == "FORGE_INTERCOM_MAILBOX" ? _box : null, _tool.DocumentsFolder, _clock,
            new FaultyReader(), output);

        var code = await CommandLine.RunAsync(["send", "-"], context, CancellationToken.None);

        code.ShouldBe(ExitCodes.Unusable);
        output.Lines.Single().ShouldBe("ERROR unexpected InvalidOperationException: first line second line");
    }

    /// <summary>A standard input that fails with a message of two lines.</summary>
    private sealed class FaultyReader : TextReader
    {
        public override Task<string> ReadToEndAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("first line\nsecond line");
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
    public async Task SendAndWait_WithoutAReviewer_ShouldEndNoReceiptAtTheWindowsEnd()
    {
        _tool.Input = "# A plan\n";
        var (run, output) = _tool.Start("send - --wait", CancellationToken.None);
        await output.WaitForAsync("WAITING 01_requester_to_reviewer.md", Patience);

        _clock.Now = At(2);
        await StillRunning(run);
        _clock.Now = At(2).AddTicks(1);

        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldBe("NO-RECEIPT 01_requester_to_reviewer.md: neither a receipt nor an answer by " +
            "2026-12-12T10:02:00Z, so the reviewer is not on the line");
    }

    [Fact]
    public async Task Wait_ShouldReportTheReceiptThenTheReply()
    {
        var request = await SendAsync();
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);
        await output.WaitForAsync("WAITING " + request, Patience);

        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        await output.WaitForAsync("RECEIPT 02_reviewer_to_requester.md sent=2026-12-12T10:00:30Z", Patience);
        _clock.Now = At(5);
        FromReviewer(3, LetterHeader.ForReply(Request(1), At(5)));

        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldBe("REPLY 03_reviewer_to_requester.md");
    }

    [Fact]
    public async Task Wait_WithAReceiptButNoAnswer_ShouldEndNoReplyTwentyMinutesAfterTheReceipt()
    {
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);
        await output.WaitForAsync("RECEIPT", Patience);

        _clock.Now = At(20.5);
        await StillRunning(run);
        _clock.Now = At(20.5).AddTicks(1);

        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines.ShouldBe(
        [
            "WAITING 01_requester_to_reviewer.md",
            "RECEIPT 02_reviewer_to_requester.md sent=2026-12-12T10:00:30Z",
            "NO-REPLY 01_requester_to_reviewer.md: no answer by 2026-12-12T10:20:30Z",
        ]);
    }

    [Fact]
    public async Task Wait_AProgressLetter_ShouldExtendTheDeadlineByTwentyMinutes()
    {
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);
        await output.WaitForAsync("RECEIPT", Patience);

        _clock.Now = At(19);
        FromReviewer(3, LetterHeader.ForProgress(Request(1), 1, At(19)));
        await output.WaitForAsync("PROGRESS 03_reviewer_to_requester.md until 2026-12-12T10:40:30Z", Patience);
        _clock.Now = At(30);
        await StillRunning(run);
        FromReviewer(4, LetterHeader.ForReply(Request(1), At(30)));

        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldBe("REPLY 04_reviewer_to_requester.md");
    }

    [Fact]
    public async Task Wait_BeforeANegativeDecision_ShouldReadAgainUnderThePublishLock()
    {
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);
        await output.WaitForAsync("RECEIPT", Patience);

        // A publisher holds the lock while the deadline passes; its answer, stamped before the deadline, lands only
        // after the waiter has looked. The waiter must not decide before it can read again under the lock.
        var lockPath = Path.Combine(_box, ".intercom", "publish.lock");
        using (FileLock.TryAcquire(lockPath).ShouldNotBeNull())
        {
            _clock.Now = At(21);
            await StillRunning(run);
            FromReviewer(3, LetterHeader.ForReply(Request(1), At(20)));
        }

        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldBe("REPLY 03_reviewer_to_requester.md");
    }

    [Fact]
    public async Task Wait_AtTheReceiptWindowsEnd_ShouldReadAgainUnderThePublishLock()
    {
        var request = await SendAsync();
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);
        await output.WaitForAsync("WAITING", Patience);

        // The receipt is stamped inside the window but lands only after the window, while the publisher holds the lock.
        var lockPath = Path.Combine(_box, ".intercom", "publish.lock");
        using (FileLock.TryAcquire(lockPath).ShouldNotBeNull())
        {
            _clock.Now = At(3);
            await StillRunning(run);
            FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(1.9)));
        }

        await output.WaitForAsync("RECEIPT 02_reviewer_to_requester.md sent=2026-12-12T10:01:54Z", Patience);
        await StillRunning(run);
        FromReviewer(3, LetterHeader.ForReply(Request(1), At(3)));

        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines.ShouldNotContain(line => line.StartsWith("NO-RECEIPT", StringComparison.Ordinal));
        output.Lines[^1].ShouldBe("REPLY 03_reviewer_to_requester.md");
    }

    [Fact]
    public async Task Wait_AnUnreadableLetter_ShouldHoldTheDecisionButNotForever()
    {
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);
        await output.WaitForAsync("RECEIPT", Patience);
        var locked = Path.Combine(_box, "03_reviewer_to_requester.md");

        using (new FileStream(locked, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            _clock.Now = At(21);
            await StillRunning(run);
            _clock.Now = At(21.4);
            await StillRunning(run);
            _clock.Now = At(21.5);

            (await Finish(run)).ShouldBe(ExitCodes.Unusable);
        }

        output.Lines[^1].ShouldStartWith("MAILBOX-ERROR ");
        output.Lines[^1].ShouldContain("03_reviewer_to_requester.md could not be read for 30 s");
    }

    [Fact]
    public async Task Wait_AnUnreadableLetter_ShouldHoldByTheTimePassed_NotByAClockCorrection()
    {
        // The reviewer, letter 88: how long the hold has lasted is measured on the monotonic clock, so a correction of
        // the operating system's clock neither ends it early nor makes it last longer.
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);
        await output.WaitForAsync("RECEIPT", Patience);

        using (new FileStream(Path.Combine(_box, "03_reviewer_to_requester.md"), FileMode.CreateNew,
                   FileAccess.ReadWrite, FileShare.None))
        {
            _clock.Now = At(21);
            await StillRunning(run);
            _clock.Correct(TimeSpan.FromHours(1));
            await StillRunning(run);
        }

        // Readable now: an unmarked letter, which answers nothing.
        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldStartWith("NO-REPLY ");
    }

    [Fact]
    public async Task Wait_ForARequestThatCannotBeReadThisMoment_ShouldReadItAgain()
    {
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        var path = Path.Combine(_box, request);
        Task<int> run;
        SynchronizedLines output;

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            (run, output) = _tool.Start($"wait {request}", CancellationToken.None);
            await StillRunning(run);
            output.Lines.ShouldBeEmpty();
        }

        await output.WaitForAsync("RECEIPT 02_reviewer_to_requester.md", Patience);
        FromReviewer(3, LetterHeader.ForReply(Request(1), At(1)));
        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldBe("REPLY 03_reviewer_to_requester.md");
    }

    [Fact]
    public async Task Wait_ForARequestThatStaysUnreadable_ShouldGiveUpAfterStuckSeconds()
    {
        var request = await SendAsync();
        var path = Path.Combine(_box, request);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var (run, _) = _tool.Start($"wait {request}", CancellationToken.None);
            await StillRunning(run);
            _clock.Now = T0.AddSeconds(30);

            (await Finish(run)).ShouldBe(ExitCodes.Unusable);
        }
    }

    [Fact]
    public async Task Wait_AnUnreadableLetterThatCannotBeTheAnswer_ShouldNotHoldTheDecision()
    {
        // The reviewer reproduced it (letter 76): an earlier outgoing letter held open stopped the wait of another
        // request.
        await SendAsync();
        var request = await SendAsync();
        _clock.Now = At(3);
        var otherPair = Path.Combine(_box, "03_reviewer_to_someone.md");

        using (new FileStream(Path.Combine(_box, "01_requester_to_reviewer.md"), FileMode.Open, FileAccess.Read,
                   FileShare.None))
        using (new FileStream(otherPair, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            var (code, lines) = await _tool.RunAsync($"wait {request}").WaitAsync(Patience);

            code.ShouldBe(ExitCodes.Done);
            lines[^1].ShouldStartWith($"NO-RECEIPT {request}");
        }
    }

    [Fact]
    public async Task Wait_ForARequestStampedAtTheCalendarsEnd_ShouldNotWaitForever()
    {
        MailboxFiles.Publish(_box, 1, "requester", "reviewer", LetterHeader.ForRequest(DateTimeOffset.MaxValue));

        var (code, lines) = await _tool.RunAsync("wait 01_requester_to_reviewer.md").WaitAsync(Patience);

        code.ShouldBe(ExitCodes.WrongCall);
        lines[^1].ShouldStartWith("ERROR 01_requester_to_reviewer.md: its next decision, 9999-12-31T23:59:59Z, " +
            "is more than 7 days away");
    }

    [Fact]
    public async Task Wait_StartedAgainAfterALateReceipt_ShouldGiveTheSameNoReceipt()
    {
        var request = await SendAsync();
        _clock.Now = At(26);
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(25)));

        var (code, lines) = await _tool.RunAsync($"wait {request}");

        code.ShouldBe(ExitCodes.Done);
        lines[1].ShouldBe("RECEIPT 02_reviewer_to_requester.md sent=2026-12-12T10:25:00Z (late)");
        lines[^1].ShouldStartWith("NO-RECEIPT");
    }

    [Fact]
    public async Task Wait_ALetterForAnotherRequest_ShouldBeReportedAsAlso()
    {
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        var (run, output) = _tool.Start($"wait {request}", CancellationToken.None);
        await output.WaitForAsync("RECEIPT", Patience);

        FromReviewer(3, header: null, "Written by hand");
        await output.WaitForAsync("ALSO 03_reviewer_to_requester.md", Patience);
        FromReviewer(4, LetterHeader.ForReply(Request(1), At(1)));

        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldBe("REPLY 04_reviewer_to_requester.md");
    }

    [Fact]
    public async Task Wait_ForALetterThatIsNotMyRequest_ShouldBeAWrongCall()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));

        var (code, lines) = await _tool.RunAsync("wait 02_reviewer_to_requester.md");

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("is not a request");
    }

    [Fact]
    public async Task Status_ShouldListUnreadLettersOpenRequestsAndQuiet()
    {
        await SendAsync();
        await SendAsync();
        await SendAsync();
        FromReviewer(4, LetterHeader.ForReply(Request(3), At(1)), "Answer");
        FromReviewer(5, header: null, "By hand");
        _clock.Now = At(3);

        var (code, lines) = await _tool.RunAsync("status");

        code.ShouldBe(ExitCodes.Done);
        lines.ShouldBe(
        [
            $"MAILBOX {_box} (FORGE_INTERCOM_MAILBOX)",
            "WATCH none",
            "INBOX none",
            "UNREAD 04_reviewer_to_requester.md: Answer",
            "UNREAD 05_reviewer_to_requester.md (unmarked: it closes no request): By hand",
            "OPEN 01_requester_to_reviewer.md no-receipt deadline=2026-12-12T10:02:00Z expired",
            "OPEN 02_requester_to_reviewer.md no-receipt deadline=2026-12-12T10:02:00Z expired",
            "QUIET 2 open requests passed their deadlines: write no more until the reviewer answers or a person " +
            "says it is back",
        ]);
    }

    private string ReviewerFolder => Path.Combine(_box, ".intercom", "reviewer");

    [Fact]
    public async Task Status_WhileTheReviewersInboxRuns_ShouldSayItRightAfterTheWatchLine()
    {
        var (_, slot, _) = await WatcherSlot.ClaimAsync(ReviewerFolder, replace: false, TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(10), TimeProvider.System, CancellationToken.None);
        using (slot)
        {
            var (code, lines) = await _tool.RunAsync("status");

            code.ShouldBe(ExitCodes.Done);
            lines[1].ShouldBe("WATCH none");
            lines[2].ShouldBe($"INBOX running {slot!.Instance.Describe()}");
        }

        (await _tool.RunAsync("status")).Lines[2].ShouldBe("INBOX none");
    }

    [Fact]
    public async Task Status_WhileTheReviewersLockIsHeldWithoutAnInstanceFile_ShouldSayRunningWithAnUnknownInstance()
    {
        Directory.CreateDirectory(ReviewerFolder);
        using var held = new FileStream(Path.Combine(ReviewerFolder, "watch.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);

        (await _tool.RunAsync("status")).Lines[2].ShouldBe("INBOX running instance=unknown");
    }

    /// <summary>A .config manifest with "isRoot": true that does not list the tool, and a root one that does.</summary>
    private void HidingManifests()
    {
        _temp.WriteFile("work/.config/dotnet-tools.json", """{ "version": 1, "isRoot": true, "tools": {} }""");
        _temp.WriteFile("work/dotnet-tools.json", RootManifest);
    }

    private const string RootManifest =
        """{ "isRoot": true, "tools": { "forge.ai.intercom": { "version": "0.1.3", "commands": [ "x" ] } } }""";

    /// <summary>
    /// A manifest JsonDocument accepts with a property name it cannot decode, a lone surrogate, is one the SDK stops on
    /// too: the look gives no line, and the regular lines and the exit code stay (the reviewer, letter 66).
    /// </summary>
    [Fact]
    public async Task Status_WhenAConfigManifestHasANameThatCannotBeDecoded_ShouldKeepItsLines()
    {
        _temp.WriteFile("work/.config/dotnet-tools.json",
            """{ "version": 1, "isRoot": true, "tools": { "\uD800": { "version": "1.0.0", "commands": [ "x" ] } } }""");
        _temp.WriteFile("work/dotnet-tools.json", RootManifest);

        var (code, lines) = await _tool.RunAsync("status");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines[0].ShouldStartWith("MAILBOX ");
        lines[1].ShouldBe("WATCH none");
        lines[2].ShouldBe("INBOX none");
        lines.ShouldNotContain(line => line.StartsWith("MANIFEST-HIDDEN ", StringComparison.Ordinal));
    }

    /// <summary>A tool manifest that hides this tool's entry gets its line after the inbox's, and the call stays a
    /// success (plan, chapter 24).</summary>
    [Fact]
    public async Task Status_WhenAConfigManifestHidesTheToolsEntry_ShouldSayItAfterTheInbox()
    {
        HidingManifests();

        var (code, lines) = await _tool.RunAsync("status");

        code.ShouldBe(ExitCodes.Done);
        lines[2].ShouldBe("INBOX none");
        lines[3].ShouldStartWith($"MANIFEST-HIDDEN {_temp.Combine("work", ".config", "dotnet-tools.json")}: ");
        lines.Count(line => line.StartsWith("MANIFEST-HIDDEN ", StringComparison.Ordinal)).ShouldBe(1);
    }

    /// <summary>
    /// The look is a diagnosis: with the mailbox named explicitly, a git file that cannot be read during it leaves the
    /// regular lines and the exit code as they are (the reviewer, letter 60).
    /// </summary>
    [Fact]
    public async Task Status_WhenTheCheckoutsGitFileCannotBeRead_ShouldKeepItsLines()
    {
        HidingManifests();
        _temp.WriteFile("work/forge-intercom.json", "{}");
        _temp.CreateFolder("main", ".git", "worktrees", "work");
        _temp.WriteFile("main/.git/worktrees/work/commondir", "../..\n");
        var dotGit = _temp.WriteFile("work/.git", $"gitdir: {_temp.Combine("main", ".git", "worktrees", "work")}\n");
        using var held = new FileStream(dotGit, FileMode.Open, FileAccess.Read, FileShare.None);

        var (code, lines) = await _tool.RunAsync("status");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines[0].ShouldStartWith("MAILBOX ");
        lines[1].ShouldBe("WATCH none");
        lines[2].ShouldBe("INBOX none");
        lines.ShouldNotContain(line => line.StartsWith("MANIFEST-HIDDEN ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Status_WhenTheReviewerHasNoFolderYet_ShouldSayNoneAndNotCreateIt()
    {
        var (_, lines) = await _tool.RunAsync("status");

        lines[2].ShouldBe("INBOX none");
        Directory.Exists(ReviewerFolder).ShouldBeFalse();
    }

    [Fact]
    public async Task Status_WhileItsOwnWatchRuns_ShouldNotTakeItForTheReviewersInbox()
    {
        using var stop = new CancellationTokenSource();
        var (watch, output) = _tool.Start("watch --minutes 30", stop.Token);
        await output.WaitForAsync("WATCHING", Patience);

        var (_, lines) = await _tool.RunAsync("status");

        lines[1].ShouldStartWith("WATCH running pid=");
        lines[2].ShouldBe("INBOX none");
        await stop.CancelAsync();
        (await Finish(watch)).ShouldBe(ExitCodes.Done);
    }

    [Fact]
    public async Task Status_WhileLaterLettersCannotBeRead_ShouldNameThemAndNotSayQuiet()
    {
        await SendAsync();
        await SendAsync();
        FromReviewer(3, LetterHeader.ForReply(Request(1), At(1)));
        FromReviewer(4, LetterHeader.ForReply(Request(2), At(1)));
        _clock.Now = At(30);

        using (new FileStream(Path.Combine(_box, "03_reviewer_to_requester.md"), FileMode.Open, FileAccess.Read,
                   FileShare.None))
        using (new FileStream(Path.Combine(_box, "04_reviewer_to_requester.md"), FileMode.Open, FileAccess.Read,
                   FileShare.None))
        {
            var (code, lines) = await _tool.RunAsync("status");

            code.ShouldBe(ExitCodes.Done);
            lines.ShouldContain("OPEN 01_requester_to_reviewer.md no-receipt deadline=2026-12-12T10:02:00Z expired " +
                "unreadable=03_reviewer_to_requester.md");
            lines.ShouldNotContain(line => line.StartsWith("QUIET", StringComparison.Ordinal));
        }

        (await _tool.RunAsync("status")).Lines.ShouldNotContain(line =>
            line.StartsWith("OPEN", StringComparison.Ordinal));
    }

    private FileLock TakePublishLock()
    {
        Directory.CreateDirectory(Path.Combine(_box, ".intercom"));
        return FileLock.TryAcquire(Path.Combine(_box, ".intercom", "publish.lock"))!;
    }

    [Fact]
    public async Task Status_AnInTimeReplyRenamedUnderTheLock_ShouldNotCountForQuiet()
    {
        // The reviewer, letter 91: QUIET tells the requester to stop writing, so it is said only from a look under the
        // publish lock. A reply stamped in time stays out of sight until its rename, which happens under the lock.
        await SendAsync();
        await SendAsync();
        _clock.Now = At(3);
        Task<(int ExitCode, IReadOnlyList<string> Lines)> status;
        using (TakePublishLock())
        {
            status = _tool.RunAsync("status");
            await Task.Delay(300);
            status.IsCompleted.ShouldBeFalse("it waits for the lock before it says QUIET");
            FromReviewer(3, LetterHeader.ForReply(Request(1), At(1)));
        }

        var (code, lines) = await status.WaitAsync(Patience);

        code.ShouldBe(ExitCodes.Done);
        lines.ShouldContain("OPEN 02_requester_to_reviewer.md no-receipt deadline=2026-12-12T10:02:00Z expired");
        lines.ShouldNotContain(line => line.StartsWith("QUIET", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Status_ALetterUnreadableInTheLookUnderTheLock_ShouldNotCountForQuiet()
    {
        // A later letter of the reviewer that cannot be read may be the answer: the look under the lock leaves its
        // requests out of QUIET too, not only the first look.
        await SendAsync();
        await SendAsync();
        _clock.Now = At(3);
        Task<(int ExitCode, IReadOnlyList<string> Lines)> status;
        FileStream held;
        using (TakePublishLock())
        {
            status = _tool.RunAsync("status");
            await Task.Delay(300);
            held = new FileStream(Path.Combine(_box, "03_reviewer_to_requester.md"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None);
        }

        IReadOnlyList<string> lines;
        await using (held)
        {
            lines = (await status.WaitAsync(Patience)).Lines;
        }

        lines.ShouldNotContain(line => line.StartsWith("QUIET", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Status_WhileThePublishLockStaysTaken_ShouldLeaveQuietOut()
    {
        // The reviewer, letter 91: without a look under the lock, the line that stops the requester is left out; the
        // OPEN lines stay, as the snapshot they are.
        await SendAsync();
        await SendAsync();
        _clock.Now = At(3);
        IReadOnlyList<string> lines;
        using (TakePublishLock())
        {
            lines = (await _tool.RunAsync("status").WaitAsync(Patience)).Lines;
        }

        lines.Count(line => line.EndsWith(" expired", StringComparison.Ordinal)).ShouldBe(2);
        lines.ShouldNotContain(line => line.StartsWith("QUIET", StringComparison.Ordinal));
        (await _tool.RunAsync("status")).Lines[^1].ShouldStartWith("QUIET 2 ");
    }

    [Fact]
    public async Task Status_AReceiptAtTheCalendarsEnd_ShouldNotBreakTheMailbox()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), DateTimeOffset.MaxValue));

        var (code, lines) = await _tool.RunAsync("status");

        code.ShouldBe(ExitCodes.Done);
        lines.ShouldContain("OPEN 01_requester_to_reviewer.md acknowledged late-receipt " +
            "deadline=9999-12-31T23:59:59Z");
    }

    [Fact]
    public async Task Status_ALateReceipt_ShouldReopenTheRequestWithAFreshDeadline()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(25)));
        _clock.Now = At(26);

        var (_, lines) = await _tool.RunAsync("status");

        lines.Single(line => line.StartsWith("OPEN ", StringComparison.Ordinal))
            .ShouldBe("OPEN 01_requester_to_reviewer.md acknowledged late-receipt deadline=2026-12-12T10:45:00Z");
    }

    [Fact]
    public async Task ReadAndNext_ShouldMarkAndName()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReply(Request(1), At(1)));

        (await _tool.RunAsync("read 02_reviewer_to_requester.md")).Lines.Single()
            .ShouldBe("READ 02_reviewer_to_requester.md");
        (await _tool.RunAsync("status")).Lines
            .ShouldAllBe(line => !line.StartsWith("UNREAD", StringComparison.Ordinal));
        (await _tool.RunAsync("next")).Lines.Single().ShouldBe("NEXT 03_requester_to_reviewer.md");
    }

    [Fact]
    public async Task Watch_ALateReceipt_ShouldBeReportedWithTheNewDeadline()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(25)));
        _clock.Now = At(26);

        var (code, lines) = await _tool.RunAsync("watch --once");

        code.ShouldBe(ExitCodes.Done);
        lines[^1].ShouldBe("LATE-RECEIPT 02_reviewer_to_requester.md for 01_requester_to_reviewer.md " +
            "deadline=2026-12-12T10:45:00Z");
    }

    [Fact]
    public async Task Watch_ALateReceipt_ShouldBeReportedOncePerRunUntilReadOrAnswered()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(25)));
        _clock.Now = At(26);
        var receipt = "LATE-RECEIPT 02_reviewer_to_requester.md";

        async Task<IReadOnlyList<string>> WatchAWhile()
        {
            using var stop = new CancellationTokenSource();
            var (run, output) = _tool.Start("watch --minutes 30", stop.Token);
            await output.WaitForAsync("WATCHING", Patience);
            await StillRunning(run);
            await stop.CancelAsync();
            await Finish(run);
            return output.Lines;
        }

        (await WatchAWhile()).Count(line => line.StartsWith(receipt, StringComparison.Ordinal)).ShouldBe(1);
        (await WatchAWhile()).Count(line => line.StartsWith(receipt, StringComparison.Ordinal)).ShouldBe(1,
            "a restarted watcher reports it again, like an unread letter");

        await _tool.RunAsync("read 02_reviewer_to_requester.md");
        (await WatchAWhile()).ShouldNotContain(line => line.StartsWith(receipt, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Watch_ALateReceipt_ShouldBeHeldBackWhileALaterLetterCannotBeRead()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(25)));
        var later = Path.Combine(_box, FromReviewer(3, header: null, "Maybe the answer"));
        _clock.Now = At(26);
        using var stop = new CancellationTokenSource();
        Task<int> run;
        SynchronizedLines output;

        using (new FileStream(later, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (run, output) = _tool.Start("watch --minutes 30", stop.Token);
            await output.WaitForAsync("WATCHING", Patience);
            await StillRunning(run);
            output.Lines.ShouldNotContain(line => line.StartsWith("LATE-RECEIPT", StringComparison.Ordinal));
        }

        await output.WaitForAsync("LATE-RECEIPT 02_reviewer_to_requester.md", Patience);
        await stop.CancelAsync();
        await Finish(run);
    }

    [Fact]
    public async Task Watch_ALateReceiptAtOrBelowAfter_ShouldNotBeReported()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(25)));
        FromReviewer(3, header: null, "By hand");
        _clock.Now = At(26);

        var (_, lines) = await _tool.RunAsync("watch --after 2 --once");

        lines[^1].ShouldBe("NEW 03_reviewer_to_requester.md: By hand");
        lines.ShouldNotContain(line => line.StartsWith("LATE-RECEIPT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Watch_AReceiptInTime_ShouldNotBeReported()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        FromReviewer(3, header: null, "By hand");
        _clock.Now = At(5);

        var (_, lines) = await _tool.RunAsync("watch --once");

        lines[^1].ShouldBe("NEW 03_reviewer_to_requester.md: By hand");
        lines.ShouldNotContain(line => line.StartsWith("LATE-RECEIPT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Watch_ALateReceiptOfAnAnsweredRequest_ShouldNotBeReported()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(25)));
        FromReviewer(3, LetterHeader.ForReply(Request(1), At(30)), "Late answer");
        _clock.Now = At(31);

        var (_, lines) = await _tool.RunAsync("watch --once");

        lines[^1].ShouldBe("NEW 03_reviewer_to_requester.md: Late answer");
        lines.ShouldNotContain(line => line.StartsWith("LATE-RECEIPT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Read_ALetterThatIsNotThere_ShouldBeAWrongCallAndMarkNothing()
    {
        // A mistyped number would otherwise hide the answer from status and watch when it comes.
        await SendAsync();

        var (code, lines) = await _tool.RunAsync("read 02_reviewer_to_requester.md");

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldStartWith("ERROR No letter 02_reviewer_to_requester.md");
        FromReviewer(2, LetterHeader.ForReply(Request(1), At(1)), "Answer");
        (await _tool.RunAsync("status")).Lines.ShouldContain("UNREAD 02_reviewer_to_requester.md: Answer");
    }

    [Fact]
    public async Task Send_ARelativeDraftWithRoot_ShouldBeReadFromTheCallersFolder()
    {
        _temp.WriteFile("work/draft.md", "# A plan\n");
        var elsewhere = _temp.CreateFolder("elsewhere");

        var (code, lines) = await _tool.RunAsync($"send draft.md --root {elsewhere}");

        code.ShouldBe(ExitCodes.Done);
        lines.Single().ShouldStartWith("SENT 01_requester_to_reviewer.md");
    }

    [Fact]
    public async Task Help_ShouldPrintTheUsageAndExitZero()
    {
        var (code, lines) = await _tool.RunAsync("help");

        code.ShouldBe(ExitCodes.Done);
        lines[0].ShouldStartWith("forge-intercom <command>");
    }

    [Fact]
    public async Task Read_ShouldWriteItsMarksUnderThePublishLock()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReply(Request(1), At(1)));
        var lockPath = Path.Combine(_box, ".intercom", "publish.lock");
        Task<int> run;

        using (FileLock.TryAcquire(lockPath).ShouldNotBeNull())
        {
            (run, _) = _tool.Start("read 02_reviewer_to_requester.md", CancellationToken.None);
            await StillRunning(run);
        }

        (await Finish(run)).ShouldBe(ExitCodes.Done);
    }

    [Fact]
    public async Task Watch_WithALockFileThatCannotBeWritten_ShouldSayTheMailboxIsUnusable()
    {
        var folder = Path.Combine(_box, ".intercom", "requester");
        Directory.CreateDirectory(folder);
        var lockFile = Path.Combine(folder, "watch.lock");
        File.WriteAllText(lockFile, string.Empty);
        File.SetAttributes(lockFile, FileAttributes.ReadOnly);
        try
        {
            var (code, lines) = await _tool.RunAsync("watch --minutes 1");

            code.ShouldBe(ExitCodes.Unusable);
            lines[^1].ShouldStartWith("MAILBOX-ERROR ");
        }
        finally
        {
            File.SetAttributes(lockFile, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task Watch_ShouldReportUnreadLettersFirstThenNewOnes()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        FromReviewer(3, LetterHeader.ForReply(Request(1), At(1)), "First answer");
        using var stop = new CancellationTokenSource();
        var (run, output) = _tool.Start("watch --minutes 30", stop.Token);

        await output.WaitForAsync("NEW 03_reviewer_to_requester.md: First answer", Patience);
        FromReviewer(4, header: null, "Kézzel írt levél");
        await output.WaitForAsync("NEW 04_reviewer_to_requester.md: Kézzel írt levél", Patience);
        await stop.CancelAsync();

        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines.ShouldAllBe(line => !line.Contains("02_reviewer", StringComparison.Ordinal));
        output.Lines[^1].ShouldBe("STOPPED");
    }

    [Fact]
    public async Task Watch_AnUnmarkedLetter_ShouldWaitUntilItHasSettled()
    {
        _tool.With("FORGE_INTERCOM_SETTLE_SECONDS", "3");
        using var stop = new CancellationTokenSource();
        var (run, output) = _tool.Start("watch --minutes 30", stop.Token);
        await output.WaitForAsync("WATCHING", Patience);

        FromReviewer(1, header: null, "Being written");
        await StillRunning(run);
        output.Lines.ShouldAllBe(line => !line.StartsWith("NEW", StringComparison.Ordinal));
        _clock.Now = T0.AddSeconds(3);

        await output.WaitForAsync("NEW 01_reviewer_to_requester.md: Being written", Patience);
        await stop.CancelAsync();
        await Finish(run);
    }

    [Fact]
    public async Task Watch_ALetterMarkedReadByAnotherProcessMeanwhile_ShouldNotBeReported()
    {
        // The reviewer, letter 76: the running watch read the marks only at its start.
        _tool.With("FORGE_INTERCOM_SETTLE_SECONDS", "3");
        using var stop = new CancellationTokenSource();
        var (run, output) = _tool.Start("watch --minutes 30", stop.Token);
        await output.WaitForAsync("WATCHING", Patience);

        FromReviewer(1, header: null, "Read elsewhere");
        await StillRunning(run);
        (await _tool.RunAsync("read 01_reviewer_to_requester.md")).ExitCode.ShouldBe(ExitCodes.Done);
        _clock.Now = T0.AddSeconds(3);
        await StillRunning(run);
        FromReviewer(2, header: null, "Not read");
        await StillRunning(run);
        _clock.Now = T0.AddSeconds(6);

        await output.WaitForAsync("NEW 02_reviewer_to_requester.md", Patience);
        await stop.CancelAsync();
        await Finish(run);
        output.Lines.ShouldNotContain(line => line.StartsWith("NEW 01", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Watch_AClockCorrection_ShouldNeitherReportAnUnreadableLetterNorSettleOneEarly()
    {
        // The reviewer, letter 88: the stuck time and the settle time are measured on the monotonic clock.
        _tool.With("FORGE_INTERCOM_SETTLE_SECONDS", "3");
        using var stop = new CancellationTokenSource();
        var (run, output) = _tool.Start("watch --minutes 30", stop.Token);
        await output.WaitForAsync("WATCHING", Patience);
        MailboxFiles.Publish(_box, 1, "reviewer", "requester", header: null, "# By hand\n");

        using (new FileStream(Path.Combine(_box, "02_reviewer_to_requester.md"), FileMode.CreateNew,
                   FileAccess.ReadWrite, FileShare.None))
        {
            await StillRunning(run);
            _clock.Correct(TimeSpan.FromMinutes(20));
            await StillRunning(run);
            output.Lines.ShouldNotContain(line => line.StartsWith("UNREADABLE", StringComparison.Ordinal) ||
                line.StartsWith("NEW", StringComparison.Ordinal));

            _clock.Now = _clock.Now.AddSeconds(30);
            await output.WaitForAsync("UNREADABLE 02_reviewer_to_requester.md", Patience);
            await output.WaitForAsync("NEW 01_reviewer_to_requester.md", Patience);
        }

        await stop.CancelAsync();
        await Finish(run);
    }

    [Fact]
    public async Task Wait_ForARequestUnreadableThroughAClockCorrection_ShouldReadItAgain()
    {
        // The reviewer, letter 88: the request's own read is held by the time passed, not by the clock's correction.
        var request = await SendAsync();
        FromReviewer(2, LetterHeader.ForReceipt(Request(1), At(0.5)));
        Task<int> run;
        SynchronizedLines output;

        using (new FileStream(Path.Combine(_box, request), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            (run, output) = _tool.Start($"wait {request}", CancellationToken.None);
            await StillRunning(run);
            _clock.Correct(TimeSpan.FromHours(1));
            await StillRunning(run);
        }

        await output.WaitForAsync("RECEIPT 02_reviewer_to_requester.md", Patience);
        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines[^1].ShouldStartWith("NO-REPLY ");
    }

    [Fact]
    public async Task Watch_AnUnreadableLetter_ShouldBeReportedOnceThenAsNewWhenReadable()
    {
        using var stop = new CancellationTokenSource();
        var (run, output) = _tool.Start("watch --minutes 30", stop.Token);
        await output.WaitForAsync("WATCHING", Patience);
        var path = Path.Combine(_box, "01_reviewer_to_requester.md");

        using (var held = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            held.Write("# Held\n"u8);
            await StillRunning(run);
            _clock.Now = T0.AddSeconds(30);
            await output.WaitForAsync("UNREADABLE 01_reviewer_to_requester.md", Patience);
        }

        await output.WaitForAsync("NEW 01_reviewer_to_requester.md: Held", Patience);
        await stop.CancelAsync();
        await Finish(run);
        output.Lines.Count(line => line.StartsWith("UNREADABLE", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public async Task Watch_ALetterUnreadableAgainAfterItWasRead_ShouldStartItsClockAnew()
    {
        using var stop = new CancellationTokenSource();
        var (run, output) = _tool.Start("watch --minutes 30", stop.Token);
        await output.WaitForAsync("WATCHING", Patience);
        var path = Path.Combine(_box, "01_reviewer_to_requester.md");
        using (var held = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            held.Write("# Held\n"u8);
            await StillRunning(run);
            _clock.Now = T0.AddSeconds(30);
            await output.WaitForAsync("UNREADABLE 01_reviewer_to_requester.md", Patience);
        }

        await output.WaitForAsync("NEW 01_reviewer_to_requester.md", Patience);
        using (await OpenExclusiveAsync(path))
        {
            await StillRunning(run);
            _clock.Now = T0.AddSeconds(59);
            await StillRunning(run);
            output.Lines.Count(line => line.StartsWith("UNREADABLE", StringComparison.Ordinal)).ShouldBe(1);
            // Its new clock started when the watcher first saw the handle: at 30 s, or under load as late as 59 s.
            // 90 s is past both; at 59 s the old clock (from the first episode) would have spoken already.
            _clock.Now = T0.AddSeconds(90);
            await Until(() => output.Lines.Count(line => line.StartsWith("UNREADABLE", StringComparison.Ordinal)) == 2);
        }

        await stop.CancelAsync();
        await Finish(run);
    }

    /// <summary>An exclusive handle on a letter the watcher may still be reading right after its NEW line.</summary>
    private static async Task<FileStream> OpenExclusiveAsync(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            catch (IOException) when (attempt < 250)
            {
                await Task.Delay(20);
            }
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }

        condition().ShouldBeTrue();
    }

    [Fact]
    public async Task Status_WhileAForeignHandleHoldsTheReadMarksForAMoment_ShouldWaitForIt()
    {
        await SendAsync();
        FromReviewer(2, LetterHeader.ForReply(Request(1), At(1)));
        await _tool.RunAsync("read 02_reviewer_to_requester.md");
        var marks = Path.Combine(_box, ".intercom", "requester", "read");

        var blocker = new FileStream(marks, FileMode.Open, FileAccess.Read, FileShare.None);
        var (run, output) = _tool.Start("status", CancellationToken.None);
        await StillRunning(run);
        await blocker.DisposeAsync();

        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines.ShouldNotContain(line => line.StartsWith("UNREAD", StringComparison.Ordinal));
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
        var (run, output) = _tool.Start("watch --minutes 1", CancellationToken.None);
        await output.WaitForAsync("WATCHING", Patience);

        _clock.Now = At(0.9);
        await StillRunning(run);
        _clock.Now = At(1);

        (await Finish(run)).ShouldBe(ExitCodes.Done);
        output.Lines[0].ShouldStartWith("MAILBOX ");
        output.Lines[1].ShouldStartWith("WATCHING ");
        output.Lines[^1].ShouldBe("TIMEOUT after 1 min");
    }

    [Fact]
    public async Task Watch_ASecondOne_ShouldSayRunningAndAReplaceShouldTakeOver()
    {
        using var stop = new CancellationTokenSource();
        var (first, firstOutput) = _tool.Start("watch --minutes 30", stop.Token);
        await firstOutput.WaitForAsync("WATCHING", Patience);

        var (code, lines) = await _tool.RunAsync("watch --minutes 30");
        code.ShouldBe(ExitCodes.Done);
        lines[^1].ShouldStartWith("RUNNING pid=");

        var (second, secondOutput) = _tool.Start("watch --minutes 30 --replace", stop.Token);
        (await Finish(first)).ShouldBe(ExitCodes.Done);
        firstOutput.Lines[^1].ShouldStartWith("REPLACED");
        await secondOutput.WaitForAsync("WATCHING", Patience);
        (await _tool.RunAsync("status")).Lines.ShouldContain(line =>
            line.StartsWith("WATCH running pid=", StringComparison.Ordinal));

        await stop.CancelAsync();
        (await Finish(second)).ShouldBe(ExitCodes.Done);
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
