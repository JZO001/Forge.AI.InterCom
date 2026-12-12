using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Tests.Hosting;

/// <summary>
/// The mailbox from every starting point of a repository (plan, chapters 5 and 10): the main checkout, a nested
/// solution's folder, a worktree, a worktree of a branch older than the settings file. The git layout is built from
/// files, the way git writes it, so no git process runs.
/// </summary>
public sealed class MailboxLocatorTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly string _documents;

    public MailboxLocatorTests() => _documents = _temp.CreateFolder("Documents");

    public void Dispose() => _temp.Dispose();

    /// <summary>Repo/.git, Repo/Repo.slnx, Repo/POC/OrderDesk.slnx, and a worktree Repo-branch.</summary>
    private (string Main, string Worktree) Repository(bool worktreeHasSolution = true)
    {
        var main = _temp.CreateFolder("Repo");
        _temp.CreateFolder("Repo", ".git", "worktrees", "Repo-branch");
        _temp.WriteFile("Repo/Repo.slnx", "<Solution />");
        _temp.WriteFile("Repo/POC/OrderDesk.slnx", "<Solution />");
        _temp.CreateFolder("Repo", "POC", "Eval");
        var worktree = _temp.CreateFolder("Repo-branch");
        _temp.WriteFile("Repo-branch/.git", $"gitdir: {_temp.Combine("Repo", ".git", "worktrees", "Repo-branch")}\n");
        _temp.WriteFile("Repo/.git/worktrees/Repo-branch/commondir", "../..\n");
        if (worktreeHasSolution)
        {
            _temp.WriteFile("Repo-branch/Repo.slnx", "<Solution />");
        }

        return (main, worktree);
    }

    private MailboxLocation Resolve(string start, Dictionary<string, string?>? environment = null)
    {
        Func<string, string?> lookup = name => environment?.GetValueOrDefault(name);
        var context = new ToolContext(start, lookup, _documents, TimeProvider.System, TextReader.Null,
            TextWriter.Null);
        var file = MailboxLocator.FindSettingsFile(start);
        return MailboxLocator.Resolve(context, file, Settings.Load(file, lookup));
    }

    private string Expected(string name) => Path.Combine(_documents, "Forge.AI.InterCom", name);

    [Fact]
    public void FromTheMainCheckout_ShouldUseTheSolutionsName()
    {
        var (main, _) = Repository();

        Resolve(main).Path.ShouldBe(Expected("Repo"));
    }

    [Fact]
    public void FromANestedSolutionsFolder_ShouldStillUseTheRootSolution()
    {
        var (main, _) = Repository();

        Resolve(Path.Combine(main, "POC", "Eval")).Path.ShouldBe(Expected("Repo"));
        Resolve(Path.Combine(main, "POC")).Path.ShouldBe(Expected("Repo"));
    }

    [Fact]
    public void FromAWorktree_ShouldUseTheSameMailbox()
    {
        var (_, worktree) = Repository();

        Resolve(worktree).Path.ShouldBe(Expected("Repo"));
    }

    [Fact]
    public void FromAWorktreeWithoutASolution_ShouldUseTheMainCheckoutsFolderName()
    {
        var (_, worktree) = Repository(worktreeHasSolution: false);

        var location = Resolve(worktree);

        location.Path.ShouldBe(Expected("Repo"));
        location.Source.ShouldBe("git main checkout");
    }

    [Fact]
    public void AWorktreeOfABranchOlderThanTheSettingsFile_ShouldUseTheMainCheckoutsSettings()
    {
        var (main, worktree) = Repository();
        File.WriteAllText(Path.Combine(main, "forge-intercom.json"), """{ "mailboxName": "Pinned" }""");

        MailboxLocator.FindSettingsFile(worktree).ShouldBe(Path.Combine(main, "forge-intercom.json"));
        Resolve(worktree).Path.ShouldBe(Expected("Pinned"));
        Resolve(Path.Combine(main, "POC", "Eval")).Path.ShouldBe(Expected("Pinned"));
    }

    [Fact]
    public void TheNearestSettingsFile_ShouldWin()
    {
        var (main, worktree) = Repository();
        File.WriteAllText(Path.Combine(main, "forge-intercom.json"), """{ "mailboxName": "Main" }""");
        File.WriteAllText(Path.Combine(worktree, "forge-intercom.json"), """{ "mailboxName": "Branch" }""");

        Resolve(worktree).Path.ShouldBe(Expected("Branch"));
    }

    [Fact]
    public void TheEnvironmentVariable_ShouldWinOverEverything()
    {
        var (main, _) = Repository();
        File.WriteAllText(Path.Combine(main, "forge-intercom.json"), """{ "mailboxName": "Main" }""");
        var explicitPath = _temp.Combine("elsewhere", "box");

        var location = Resolve(main, new() { ["FORGE_INTERCOM_MAILBOX"] = explicitPath });

        location.Path.ShouldBe(explicitPath);
        location.Source.ShouldBe("FORGE_INTERCOM_MAILBOX");
    }

    [Fact]
    public void ARelativeMailboxRoot_ShouldBeRelativeToTheSettingsFile()
    {
        var (main, _) = Repository();
        File.WriteAllText(Path.Combine(main, "forge-intercom.json"),
            """{ "mailboxRoot": "../boxes", "mailboxName": "Repo" }""");

        Resolve(Path.Combine(main, "POC")).Path.ShouldBe(_temp.Combine("boxes", "Repo"));
    }

    [Fact]
    public void SeveralSolutions_ShouldUseTheOneNamedLikeTheRepository()
    {
        var (main, worktree) = Repository();
        _temp.WriteFile("Repo/Other.sln", "");
        _temp.WriteFile("Repo-branch/Other.slnx", "");

        Resolve(main).Path.ShouldBe(Expected("Repo"));
        Resolve(worktree).Path.ShouldBe(Expected("Repo"));
    }

    [Fact]
    public void SeveralSolutionsWithoutAMatch_ShouldFail()
    {
        var main = _temp.CreateFolder("Repo");
        _temp.CreateFolder("Repo", ".git");
        _temp.WriteFile("Repo/One.slnx", "");
        _temp.WriteFile("Repo/Two.sln", "");

        Should.Throw<InterComException>(() => Resolve(main)).Message.ShouldContain("several solution files");
    }

    [Fact]
    public void WithoutGit_ShouldUseTheNearestSolutionUpwards()
    {
        var folder = _temp.CreateFolder("plain", "src", "app");
        _temp.WriteFile("plain/Plain.slnx", "");

        Resolve(folder).Path.ShouldBe(Expected("Plain"));
    }

    [Fact]
    public void WithNothingToGoBy_ShouldFail()
    {
        var folder = _temp.CreateFolder("nothing", "here");

        Should.Throw<InterComException>(() => Resolve(folder)).Message.ShouldContain("No mailbox");
    }
}
