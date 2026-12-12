using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Tests.Hosting;

/// <summary>
/// The mailbox from every starting point of a repository (plan, chapters 5 and 10): the main checkout, a nested
/// solution's folder, a worktree, a worktree of a branch older than the settings file. The git layouts are built from
/// files, the way git writes them (measured with git on 2026-12-12), so no git process runs. The solution is named
/// unlike the repository's folder, so a test tells the solution rule from the main checkout's name.
/// </summary>
public sealed class MailboxLocatorTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly string _documents;

    public MailboxLocatorTests() => _documents = _temp.CreateFolder("Documents");

    public void Dispose() => _temp.Dispose();

    /// <summary>Repo/.git, Repo/Product.slnx, Repo/POC/OrderDesk.slnx, and a worktree Repo-branch.</summary>
    private (string Main, string Worktree) Repository(bool worktreeHasSolution = true)
    {
        var main = _temp.CreateFolder("Repo");
        _temp.CreateFolder("Repo", ".git", "worktrees", "Repo-branch");
        _temp.WriteFile("Repo/Product.slnx", "<Solution />");
        _temp.WriteFile("Repo/POC/OrderDesk.slnx", "<Solution />");
        _temp.CreateFolder("Repo", "POC", "Eval");
        var worktree = _temp.CreateFolder("Repo-branch");
        _temp.WriteFile("Repo-branch/.git", $"gitdir: {_temp.Combine("Repo", ".git", "worktrees", "Repo-branch")}\n");
        _temp.WriteFile("Repo/.git/worktrees/Repo-branch/commondir", "../..\n");
        if (worktreeHasSolution)
        {
            _temp.WriteFile("Repo-branch/Product.slnx", "<Solution />");
        }

        return (main, worktree);
    }

    /// <summary>A worktree whose common git folder is not named <c>.git</c>: a bare repository's, or a separate git
    /// folder's.</summary>
    private string WorktreeOfABareRepository(bool hasSolution)
    {
        _temp.CreateFolder("Bare.git", "worktrees", "Bare-branch");
        _temp.WriteFile("Bare.git/worktrees/Bare-branch/commondir", "../..\n");
        var worktree = _temp.CreateFolder("Bare-branch");
        _temp.WriteFile("Bare-branch/.git", $"gitdir: {_temp.Combine("Bare.git", "worktrees", "Bare-branch")}\n");
        if (hasSolution)
        {
            _temp.WriteFile("Bare-branch/Product.slnx", "<Solution />");
        }

        return worktree;
    }

    private MailboxLocation Resolve(string start, Dictionary<string, string?>? environment = null,
        string? documents = null)
    {
        Func<string, string?> lookup = name => environment?.GetValueOrDefault(name);
        var context = new ToolContext(start, lookup, documents ?? _documents, TimeProvider.System, TextReader.Null,
            TextWriter.Null);
        var file = MailboxLocator.FindSettingsFile(start);
        return MailboxLocator.Resolve(context, file, Settings.Load(file, lookup));
    }

    private string Expected(string name) => Path.Combine(_documents, "Forge.AI.InterCom", name);

    [Fact]
    public void FromTheMainCheckout_ShouldUseTheSolutionsName()
    {
        var (main, _) = Repository();

        var location = Resolve(main);

        location.Path.ShouldBe(Expected("Product"));
        location.Source.ShouldBe("solution file");
    }

    [Fact]
    public void FromANestedSolutionsFolder_ShouldStillUseTheRootSolution()
    {
        var (main, _) = Repository();

        Resolve(Path.Combine(main, "POC", "Eval")).Path.ShouldBe(Expected("Product"));
        Resolve(Path.Combine(main, "POC")).Path.ShouldBe(Expected("Product"));
    }

    [Fact]
    public void FromAWorktree_ShouldUseTheSameMailbox()
    {
        var (_, worktree) = Repository();

        Resolve(worktree).Path.ShouldBe(Expected("Product"));
    }

    [Fact]
    public void FromAWorktreeWithoutASolution_ShouldUseTheMainCheckoutsSolution()
    {
        // A branch older than the solution file: it still shares the main checkout's mailbox.
        var (main, worktree) = Repository(worktreeHasSolution: false);

        var location = Resolve(worktree);

        location.Path.ShouldBe(Resolve(main).Path);
        location.Path.ShouldBe(Expected("Product"));
        location.Source.ShouldBe("solution file");
    }

    [Fact]
    public void FromAWorktreeWithARenamedSolution_ShouldStillUseTheMainCheckoutsSolution()
    {
        var (main, worktree) = Repository(worktreeHasSolution: false);
        _temp.WriteFile("Repo-branch/Renamed.slnx", "<Solution />");

        Resolve(worktree).Path.ShouldBe(Resolve(main).Path);
        Resolve(worktree).Path.ShouldBe(Expected("Product"));
    }

    [Fact]
    public void WhenOnlyTheWorktreeHasASolution_ShouldUseTheWorktreesSolution()
    {
        // The main checkout is on a branch older than the solution file.
        var (main, worktree) = Repository();
        File.Delete(Path.Combine(main, "Product.slnx"));

        var location = Resolve(worktree);

        location.Path.ShouldBe(Expected("Product"));
        location.Source.ShouldBe("worktree's solution file");
    }

    [Fact]
    public void WithoutAnySolution_ShouldUseTheMainCheckoutsFolderName()
    {
        var (main, worktree) = Repository(worktreeHasSolution: false);
        File.Delete(Path.Combine(main, "Product.slnx"));

        var location = Resolve(worktree);

        location.Path.ShouldBe(Expected("Repo"));
        location.Source.ShouldBe("git main checkout");
        Resolve(main).Path.ShouldBe(Expected("Repo"));
    }

    [Fact]
    public void ACheckoutWithASeparateGitFolder_ShouldBeItsOwnMainCheckout()
    {
        // `git init --separate-git-dir`, and a submodule: a .git file without a commondir.
        _temp.CreateFolder("store", "Separate.gitdir");
        var checkout = _temp.CreateFolder("Separate");
        _temp.WriteFile("Separate/.git", $"gitdir: {_temp.Combine("store", "Separate.gitdir")}\n");
        _temp.CreateFolder("Super", ".git", "modules", "sub");
        var submodule = _temp.CreateFolder("Super", "sub");
        _temp.WriteFile("Super/sub/.git", "gitdir: ../.git/modules/sub\n");

        Resolve(checkout).Path.ShouldBe(Expected("Separate"));
        Resolve(submodule).Path.ShouldBe(Expected("sub"));
    }

    [Fact]
    public void AWorktreeOfABareRepository_ShouldUseItsSolution()
    {
        var worktree = WorktreeOfABareRepository(hasSolution: true);

        Resolve(worktree).Path.ShouldBe(Expected("Product"));
    }

    [Fact]
    public void AWorktreeOfABareRepositoryWithoutASolution_ShouldFailRatherThanUseItsOwnName()
    {
        var worktree = WorktreeOfABareRepository(hasSolution: false);

        Should.Throw<InterComException>(() => Resolve(worktree)).Message.ShouldContain("bare repository");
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
    public void AnAbsoluteMailboxRoot_ShouldBeUsedWithItsEnvironmentVariablesExpanded()
    {
        var (main, _) = Repository();
        var variable = "FORGE_INTERCOM_TEST_ROOT_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, _temp.Path);
        try
        {
            File.WriteAllText(Path.Combine(main, "forge-intercom.json"),
                $$"""{ "mailboxRoot": "%{{variable}}%/boxes", "mailboxName": "Repo" }""");

            Resolve(Path.Combine(main, "POC")).Path.ShouldBe(_temp.Combine("boxes", "Repo"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Fact]
    public void TheMailboxVariable_ShouldHaveItsEnvironmentVariablesExpanded()
    {
        var (main, _) = Repository();
        var variable = "FORGE_INTERCOM_TEST_BOX_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, _temp.Path);
        try
        {
            Resolve(main, new() { ["FORGE_INTERCOM_MAILBOX"] = $"%{variable}%/box" }).Path
                .ShouldBe(_temp.Combine("box"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("Repo.")]
    [InlineData("Repo ")]
    [InlineData(" Repo")]
    [InlineData("Re/po")]
    public void AMailboxNameThatWindowsWouldChange_ShouldBeAWrongCall(string name)
    {
        // Windows drops a trailing dot or space: "Repo." and "Repo" would be one folder.
        var (main, _) = Repository();

        Should.Throw<InterComException>(() => Resolve(main, new() { ["FORGE_INTERCOM_MAILBOX_NAME"] = name }))
            .Message.ShouldContain("cannot be a mailbox folder name");
    }

    [Fact]
    public void AnEmptyCommondir_ShouldNameNoMainCheckout()
    {
        var (_, worktree) = Repository(worktreeHasSolution: false);
        File.WriteAllText(_temp.Combine("Repo", ".git", "worktrees", "Repo-branch", "commondir"), string.Empty);

        Should.Throw<InterComException>(() => Resolve(worktree)).Message.ShouldContain("do not name the main checkout");
        _temp.WriteFile("Repo-branch/Product.slnx", "<Solution />");
        Resolve(worktree).Path.ShouldBe(Expected("Product"));
    }

    [Fact]
    public void ARelativeMailboxRoot_ShouldBeAWrongCall()
    {
        // Each worktree's settings file would resolve it against its own folder: two sides, two mailboxes.
        var (main, _) = Repository();
        File.WriteAllText(Path.Combine(main, "forge-intercom.json"),
            """{ "mailboxRoot": "../boxes", "mailboxName": "Repo" }""");

        var exception = Should.Throw<InterComException>(() => Resolve(Path.Combine(main, "POC")));

        exception.ExitCode.ShouldBe(ExitCodes.WrongCall);
        exception.Message.ShouldContain("not an absolute path");
    }

    [Theory]
    [InlineData("FORGE_INTERCOM_MAILBOX")]
    [InlineData("FORGE_INTERCOM_MAILBOX_ROOT")]
    public void ARelativePathInTheEnvironment_ShouldBeAWrongCall(string variable)
    {
        var (main, _) = Repository();

        Should.Throw<InterComException>(() => Resolve(main, new() { [variable] = "boxes" })).Message
            .ShouldContain("not an absolute path");
    }

    [Fact]
    public void WithoutADocumentsFolder_ShouldAskForTheRoot()
    {
        var (main, _) = Repository();

        Should.Throw<InterComException>(() => Resolve(main, documents: string.Empty)).Message
            .ShouldContain("no Documents folder");
        Resolve(main, new() { ["FORGE_INTERCOM_MAILBOX_ROOT"] = _temp.Combine("boxes") }, string.Empty).Path
            .ShouldBe(_temp.Combine("boxes", "Product"));
    }

    [Fact]
    public void SeveralSolutions_ShouldUseTheOneNamedLikeTheRepository()
    {
        var (main, worktree) = Repository();
        _temp.WriteFile("Repo/Repo.sln", "");
        _temp.WriteFile("Repo-branch/Repo.slnx", "");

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
