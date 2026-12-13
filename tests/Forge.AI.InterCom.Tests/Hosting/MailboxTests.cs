using Forge.AI.InterCom.Hosting;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Tests.Hosting;

public sealed class MailboxTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Publish_ShouldTakeTheNextNumberAndStampTheClocksTime()
    {
        var clock = new ManualClock(Letters.T0);
        var mailbox = new Mailbox(_temp.CreateFolder("box"), clock);
        mailbox.EnsureUsable();
        File.WriteAllText(Path.Combine(mailbox.Path, "README.md"), "not a letter");
        File.WriteAllText(Path.Combine(mailbox.Path, "07_reviewer_to_requester.md"), "# by hand");

        Letter letter;
        using (var held = await mailbox.LockAsync(CancellationToken.None))
        {
            letter = await mailbox.PublishAsync(held, "requester", "reviewer", LetterHeader.ForRequest, "# Plan\n",
                CancellationToken.None);
        }

        letter.FileName.ShouldBe("08_requester_to_reviewer.md");
        File.ReadAllText(letter.Path).ShouldBe(
            "<!-- forge-intercom: request sent=2026-12-12T10:00:00.0000000Z -->\n\n# Plan\n");
        mailbox.ReadLetters().Select(found => (found.FileName, found.IsMarked)).ShouldBe(
        [
            ("07_reviewer_to_requester.md", false),
            ("08_requester_to_reviewer.md", true),
        ]);
    }

    [Fact]
    public async Task TwoPublishersAtOnce_ShouldNeverShareANumber()
    {
        var path = _temp.CreateFolder("box");
        var first = new Mailbox(path, TimeProvider.System);
        var second = new Mailbox(path, TimeProvider.System);
        first.EnsureUsable();

        async Task PublishMany(Mailbox mailbox, string from, string to)
        {
            for (var index = 0; index < 25; index++)
            {
                using var held = await mailbox.LockAsync(CancellationToken.None);
                await mailbox.PublishAsync(held, from, to, LetterHeader.ForRequest, $"# {from} {index}\n",
                    CancellationToken.None);
            }
        }

        await Task.WhenAll(
            Task.Run(() => PublishMany(first, "requester", "reviewer")),
            Task.Run(() => PublishMany(second, "reviewer", "requester")));

        var numbers = first.ReadLetters().Select(letter => letter.Name.Number).ToList();
        numbers.ShouldBe(Enumerable.Range(1, 50));
        Directory.EnumerateFiles(first.StateFolder, "*.tmp").ShouldBeEmpty();
    }

    [Fact]
    public async Task Publish_WhenAFileOutsideTheLockTookTheNumber_ShouldMoveOn()
    {
        var mailbox = new Mailbox(_temp.CreateFolder("box"), TimeProvider.System);
        mailbox.EnsureUsable();

        using var held = await mailbox.LockAsync(CancellationToken.None);
        var letter = await mailbox.PublishAsync(held, "requester", "reviewer", sent =>
        {
            // A hand-written file appears between the choice of the number and the rename.
            File.WriteAllText(Path.Combine(mailbox.Path, "01_reviewer_to_requester.md"), "# by hand");
            return LetterHeader.ForRequest(sent);
        }, "# Plan\n", CancellationToken.None);

        letter.FileName.ShouldBe("02_requester_to_reviewer.md");
        File.ReadAllText(Path.Combine(mailbox.Path, "01_reviewer_to_requester.md")).ShouldBe("# by hand");
    }

    [Fact]
    public void ReadLetters_ShouldOrderByNumberBeyondNinetyNine()
    {
        var path = _temp.CreateFolder("box");
        foreach (var name in new[] { "100_a_to_b.md", "99_b_to_a.md", "101_a_to_b.md" })
        {
            File.WriteAllText(Path.Combine(path, name), "x");
        }

        new Mailbox(path, TimeProvider.System).ReadLetters().Select(letter => letter.Name.Number)
            .ShouldBe([99, 100, 101]);
    }

    [Fact]
    public void EnsureUsable_WhenThePathCannotBeAFolder_ShouldReportTheMailboxAsUnusable()
    {
        var blocker = _temp.WriteFile("file", "a file, not a folder");
        var mailbox = new Mailbox(Path.Combine(blocker, "box"), TimeProvider.System);

        var exception = Should.Throw<InterComException>(mailbox.EnsureUsable);

        exception.ExitCode.ShouldBe(ExitCodes.Unusable);
        exception.Prefix.ShouldBe("MAILBOX-ERROR");
    }

    private static async Task MarkRead(Mailbox mailbox, string participant, params string[] names)
    {
        using var held = await mailbox.LockAsync(CancellationToken.None);
        await mailbox.MarkReadAsync(held, participant, names, CancellationToken.None);
    }

    [Fact]
    public async Task ReadMarks_ShouldBeKeptPerParticipant()
    {
        var mailbox = new Mailbox(_temp.CreateFolder("box"), TimeProvider.System);

        await MarkRead(mailbox, "requester", "02_reviewer_to_requester.md", "02_reviewer_to_requester.md");
        await MarkRead(mailbox, "requester", "04_reviewer_to_requester.md");

        (await mailbox.ReadMarksAsync("requester", CancellationToken.None)).ShouldBe(
            ["02_reviewer_to_requester.md", "04_reviewer_to_requester.md"],
            ignoreOrder: true);
        (await mailbox.ReadMarksAsync("reviewer", CancellationToken.None)).ShouldBeEmpty();
        File.ReadAllLines(Path.Combine(mailbox.ParticipantFolder("requester"), "read")).Length.ShouldBe(2);
    }

    [Fact]
    public async Task ReadMarks_WhileAWriterHasTheFileOpen_ShouldStillBeRead()
    {
        var mailbox = new Mailbox(_temp.CreateFolder("box"), TimeProvider.System);
        await MarkRead(mailbox, "requester", "02_reviewer_to_requester.md");
        var file = Path.Combine(mailbox.ParticipantFolder("requester"), "read");

        // An appender as File.AppendAllLines opens the file: writing, sharing reading only.
        using (new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            (await mailbox.ReadMarksAsync("requester", CancellationToken.None))
                .ShouldBe(["02_reviewer_to_requester.md"]);
        }
    }

    [Fact]
    public async Task MarkRead_WhileAnotherHandleBlocksTheFileForAMoment_ShouldWaitForIt()
    {
        var mailbox = new Mailbox(_temp.CreateFolder("box"), TimeProvider.System);
        await MarkRead(mailbox, "requester", "02_reviewer_to_requester.md");
        var file = Path.Combine(mailbox.ParticipantFolder("requester"), "read");

        var blocker = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        var marking = MarkRead(mailbox, "requester", "04_reviewer_to_requester.md");
        await Task.Delay(200);
        marking.IsCompleted.ShouldBeFalse();
        await blocker.DisposeAsync();
        await marking.WaitAsync(TimeSpan.FromSeconds(10));

        (await mailbox.ReadMarksAsync("requester", CancellationToken.None)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task LeftoverTemporaryFiles_ShouldGoOnlyByTheirOwnLock_AndNoForeignOneEver()
    {
        // The reviewer, letter 88: the mailbox may sit in a synced folder, so only the tool's own names go, in the
        // folders it writes them to; a file written under the publish lock goes only under it, however old, and a
        // probe, written without a lock, only once it is older than stuckSeconds.
        var mailbox = new Mailbox(_temp.CreateFolder("box"), TimeProvider.System, TimeSpan.FromSeconds(30));
        mailbox.EnsureUsable();
        var participant = mailbox.ParticipantFolder("reviewer");
        var progress = Path.Combine(participant, "progress");
        string Leftover(string folder, string name, bool old = true)
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, name);
            File.WriteAllText(file, "x");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow - (old ? TimeSpan.FromMinutes(5) : TimeSpan.Zero));
            return file;
        }

        string Id() => Guid.NewGuid().ToString("N");
        var oldProbe = Leftover(mailbox.StateFolder, $"probe-{Id()}.tmp");
        var freshProbe = Leftover(mailbox.StateFolder, $"probe-{Id()}.tmp", old: false);
        var oldPublish = Leftover(mailbox.StateFolder, $"publish-{Id()}.tmp");
        var oldNote = Leftover(progress, $"01_requester_to_reviewer.md.{Id()}.tmp");
        string[] foreign =
        [
            Leftover(mailbox.StateFolder, "~syncthing~read.tmp"),
            Leftover(mailbox.StateFolder, "probe-old.tmp"),
            Leftover(mailbox.StateFolder, $"probe-{new string('z', 32)}.tmp"),
            Leftover(mailbox.StateFolder, $"publish-{Id()}.tmp.part"),
            Leftover(participant, "editor.tmp"),
            Leftover(participant, $"read.{Id()}.tmp"),
            Leftover(progress, "notes.tmp"),
            Leftover(progress, $"not-a-letter.{Id()}.tmp"),
            Leftover(Path.Combine(mailbox.StateFolder, "cache"), $"publish-{Id()}.tmp"),
            Leftover(Path.Combine(progress, "deeper"), $"01_requester_to_reviewer.md.{Id()}.tmp"),
        ];

        // Another command starts while a publisher holds the lock with its note being written.
        using (await mailbox.LockAsync(CancellationToken.None))
        {
            mailbox.EnsureUsable();
        }

        File.Exists(oldProbe).ShouldBeFalse();
        File.Exists(freshProbe).ShouldBeTrue();
        File.Exists(oldPublish).ShouldBeTrue("a publish's own goes only under the publish lock");
        File.Exists(oldNote).ShouldBeTrue("a note's own goes only under the publish lock");
        foreign.ShouldAllBe(file => File.Exists(file));

        using (var held = await mailbox.LockAsync(CancellationToken.None))
        {
            await mailbox.PublishAsync(held, "requester", "reviewer", LetterHeader.ForRequest, "# Plan\n",
                CancellationToken.None);
        }

        File.Exists(oldPublish).ShouldBeFalse();
        File.Exists(oldNote).ShouldBeFalse();
        File.Exists(freshProbe).ShouldBeTrue();
        foreign.ShouldAllBe(file => File.Exists(file));
    }

    [Fact]
    public async Task ReadMarks_WhileAForeignHandleHoldsTheFileForAMoment_ShouldWaitForIt()
    {
        var mailbox = new Mailbox(_temp.CreateFolder("box"), TimeProvider.System);
        await MarkRead(mailbox, "requester", "02_reviewer_to_requester.md");
        var file = Path.Combine(mailbox.ParticipantFolder("requester"), "read");

        var blocker = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var reading = mailbox.ReadMarksAsync("requester", CancellationToken.None);
        await Task.Delay(200);
        reading.IsCompleted.ShouldBeFalse();
        await blocker.DisposeAsync();

        (await reading.WaitAsync(TimeSpan.FromSeconds(10))).ShouldBe(["02_reviewer_to_requester.md"]);
    }

    /// <summary>
    /// A reviewer's answer put into place attempt by attempt, as <see cref="Mailbox.PlaceAsync{TStamp}"/> does: each
    /// attempt is stamped with the next of the given times, and a scanner grabs the temporary file of the attempts it
    /// is told to, so their rename fails.
    /// </summary>
    private sealed class Attempts(string folder, Letter request, DateTimeOffset[] stamps, Func<int, bool> scanned)
        : IDisposable
    {
        private readonly List<FileStream> _scanner = [];

        public int Count { get; private set; }

        public string NewTemporary() => Path.Combine(folder, $"publish-{Guid.NewGuid():N}.tmp");

        public LetterHeader Write(string temporary)
        {
            var header = LetterHeader.ForReply(request.Name, stamps[Math.Min(Count, stamps.Length - 1)]);
            File.WriteAllText(temporary, header.Format() + "\n\n# Answer\n");
            if (scanned(Count++))
            {
                _scanner.Add(new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.Read));
            }

            return header;
        }

        public void Dispose() => _scanner.ForEach(handle => handle.Dispose());
    }

    [Fact]
    public async Task Place_WhenARenameIsHeldUpPastTheDeadline_ShouldStampTheSuccessfulAttempt()
    {
        // The deadline is 10:20:30; the first attempt, stamped 10:20:24, is held up; the next succeeds at 10:20:36.
        var folder = _temp.CreateFolder("box", ".intercom");
        var target = _temp.Combine("box", "03_reviewer_to_requester.md");
        var request = Letters.Request(1, Letters.T0);
        var receipt = Letters.Receipt(2, request, Letters.At(0.5));
        using var attempts = new Attempts(folder, request, [Letters.At(20.4), Letters.At(20.6)],
            attempt => attempt == 0);

        var stamp = await Mailbox.PlaceAsync(attempts.NewTemporary, attempts.Write, target, () => File.Exists(target),
            TimeSpan.FromSeconds(10), CancellationToken.None);

        attempts.Count.ShouldBe(2);
        stamp!.Sent.ShouldBe(Letters.At(20.6));
        var published = LetterHeader.Parse(File.ReadLines(target).First());
        published!.Sent.ShouldBe(Letters.At(20.6));
        var reply = new Letter(new LetterName(3, "reviewer", "requester"), published, target);
        RequestState.Evaluate(request, [request, receipt, reply], ProtocolTimes.Default).Decide(Letters.At(21))
            .ShouldBe(WaitDecision.NoReply);
    }

    [Fact]
    public async Task Place_WhenTheNumberIsTaken_ShouldGiveUpAtOnceAndLeaveNothing()
    {
        var folder = _temp.CreateFolder("box", ".intercom");
        var target = _temp.Combine("box", "03_reviewer_to_requester.md");
        File.WriteAllText(target, "# by hand");
        using var attempts = new Attempts(folder, Letters.Request(1, Letters.T0), [Letters.T0], _ => false);

        (await Mailbox.PlaceAsync(attempts.NewTemporary, attempts.Write, target, () => File.Exists(target),
            TimeSpan.FromSeconds(10), CancellationToken.None)).ShouldBeNull();

        File.ReadAllText(target).ShouldBe("# by hand");
        Directory.EnumerateFiles(folder, "*.tmp").ShouldBeEmpty();
    }

    [Fact]
    public async Task Place_WhenEveryAttemptIsHeldUp_ShouldSayTheMailboxIsUnusable()
    {
        var folder = _temp.CreateFolder("box", ".intercom");
        var target = _temp.Combine("box", "03_reviewer_to_requester.md");
        using var attempts = new Attempts(folder, Letters.Request(1, Letters.T0), [Letters.T0], _ => true);

        var exception = await Should.ThrowAsync<InterComException>(() => Mailbox.PlaceAsync(attempts.NewTemporary,
            attempts.Write, target, () => File.Exists(target), TimeSpan.FromMilliseconds(200),
            CancellationToken.None));

        exception.Prefix.ShouldBe("MAILBOX-ERROR");
        File.Exists(target).ShouldBeFalse();
    }

    [Fact]
    public async Task Publish_ShouldStampRightBeforeTheRename_AfterTheBodyIsWritten()
    {
        // Plan, chapter 17.6 (the reviewer, letters 79 and 82): a long body must not leave the stamp behind.
        var clock = new ManualClock(Letters.T0);
        var mailbox = new Mailbox(_temp.CreateFolder("box"), clock)
        {
            AfterBodyWritten = () => clock.Now = Letters.At(5),
        };
        mailbox.EnsureUsable();
        var body = "# Válasz: árvíztűrő tükörfúrógép\n\n" + new string('é', 10_000) + "\n";

        Letter letter;
        using (var held = await mailbox.LockAsync(CancellationToken.None))
        {
            letter = await mailbox.PublishAsync(held, "requester", "reviewer", LetterHeader.ForRequest, body,
                CancellationToken.None);
        }

        letter.Header!.Sent.ShouldBe(Letters.At(5));
        File.ReadAllText(letter.Path).ShouldBe(
            "<!-- forge-intercom: request sent=2026-12-12T10:05:00.0000000Z -->\n\n" + body);
    }

    [Theory]
    [InlineData(19.5, true)]
    [InlineData(20, true)]
    [InlineData(20.001, false)]
    public async Task Publish_WithAGuard_ShouldPublishOnlyAStampItAccepts(double stampMinutes, bool published)
    {
        // Plan, chapter 17.4: the guard sees the stamp taken right before the rename; a stamp at the deadline itself
        // is in time.
        var deadline = Letters.At(20);
        var clock = new ManualClock(Letters.At(19));
        var mailbox = new Mailbox(_temp.CreateFolder("box"), clock)
        {
            AfterBodyWritten = () => clock.Now = Letters.At(stampMinutes),
        };
        mailbox.EnsureUsable();
        var request = new LetterName(1, "requester", "reviewer");

        Letter? letter;
        using (var held = await mailbox.LockAsync(CancellationToken.None))
        {
            letter = await mailbox.PublishAsync(held, "reviewer", "requester",
                sent => LetterHeader.ForProgress(request, 1, sent), "Still working.\n",
                new PublishGuard(stamp => stamp.Sent <= deadline, TimeSpan.FromSeconds(5)), CancellationToken.None);
        }

        (letter is not null).ShouldBe(published);
        mailbox.ReadLetters().Count.ShouldBe(published ? 1 : 0);
        Directory.EnumerateFiles(mailbox.StateFolder, "*.tmp").ShouldBeEmpty();
    }
}
