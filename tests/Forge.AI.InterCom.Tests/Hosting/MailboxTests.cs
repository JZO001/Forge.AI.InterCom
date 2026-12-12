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
            letter = mailbox.Publish(held, "requester", "reviewer", LetterHeader.ForRequest, "# Plan\n");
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
                mailbox.Publish(held, from, to, LetterHeader.ForRequest, $"# {from} {index}\n");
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
        var letter = mailbox.Publish(held, "requester", "reviewer", sent =>
        {
            // A hand-written file appears between the choice of the number and the rename.
            File.WriteAllText(Path.Combine(mailbox.Path, "01_reviewer_to_requester.md"), "# by hand");
            return LetterHeader.ForRequest(sent);
        }, "# Plan\n");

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

        mailbox.ReadMarks("requester").ShouldBe(["02_reviewer_to_requester.md", "04_reviewer_to_requester.md"],
            ignoreOrder: true);
        mailbox.ReadMarks("reviewer").ShouldBeEmpty();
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
            mailbox.ReadMarks("requester").ShouldBe(["02_reviewer_to_requester.md"]);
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

        mailbox.ReadMarks("requester").Count.ShouldBe(2);
    }

    [Fact]
    public async Task LeftoverTemporaryFiles_ShouldBeRemovedWhenNoWriterCanOwnThem()
    {
        var mailbox = new Mailbox(_temp.CreateFolder("box"), TimeProvider.System, TimeSpan.FromSeconds(30));
        mailbox.EnsureUsable();
        var participant = mailbox.ParticipantFolder("requester");
        Directory.CreateDirectory(participant);
        string Leftover(string folder, string name, bool old)
        {
            var file = Path.Combine(folder, name);
            File.WriteAllText(file, "x");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow - (old ? TimeSpan.FromMinutes(5) : TimeSpan.Zero));
            return file;
        }

        var oldProbe = Leftover(mailbox.StateFolder, "probe-old.tmp", old: true);
        var freshProbe = Leftover(mailbox.StateFolder, "probe-fresh.tmp", old: false);
        var oldInstance = Leftover(participant, "watch.instance.old.tmp", old: true);
        var freshInstance = Leftover(participant, "watch.instance.fresh.tmp", old: false);
        var freshPublish = Leftover(mailbox.StateFolder, "publish-fresh.tmp", old: false);

        mailbox.EnsureUsable();

        File.Exists(oldProbe).ShouldBeFalse();
        File.Exists(oldInstance).ShouldBeFalse();
        File.Exists(freshProbe).ShouldBeTrue();
        File.Exists(freshInstance).ShouldBeTrue();
        File.Exists(freshPublish).ShouldBeTrue("a publish's own is removed only under the publish lock");

        using (var held = await mailbox.LockAsync(CancellationToken.None))
        {
            mailbox.Publish(held, "requester", "reviewer", LetterHeader.ForRequest, "# Plan\n");
        }

        File.Exists(freshPublish).ShouldBeFalse();
        File.Exists(freshProbe).ShouldBeTrue();
    }
}
