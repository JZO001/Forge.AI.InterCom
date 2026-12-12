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

    [Fact]
    public void ReadMarks_ShouldBeKeptPerParticipant()
    {
        var mailbox = new Mailbox(_temp.CreateFolder("box"), TimeProvider.System);

        mailbox.MarkRead("requester", ["02_reviewer_to_requester.md", "02_reviewer_to_requester.md"]);
        mailbox.MarkRead("requester", ["04_reviewer_to_requester.md"]);

        mailbox.ReadMarks("requester").ShouldBe(["02_reviewer_to_requester.md", "04_reviewer_to_requester.md"],
            ignoreOrder: true);
        mailbox.ReadMarks("reviewer").ShouldBeEmpty();
        File.ReadAllLines(Path.Combine(mailbox.ParticipantFolder("requester"), "read")).Length.ShouldBe(2);
    }
}
