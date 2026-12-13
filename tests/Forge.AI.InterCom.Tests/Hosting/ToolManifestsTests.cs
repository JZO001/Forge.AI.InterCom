using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Tests.Hosting;

/// <summary>
/// A tool manifest that hides this tool's entry (plan, chapter 24): a <c>.config/dotnet-tools.json</c> with
/// <c>"isRoot": true</c> that does not list the tool, beside a <c>dotnet-tools.json</c> that does, in one checkout. The
/// manifests are read as the SDK reads them, strict JSON with the property names in their case (the reviewer, letter
/// 60); the git layouts are built from files, as in <see cref="MailboxLocatorTests"/>.
/// </summary>
public sealed class ToolManifestsTests : IDisposable
{
    private const string Script = """ "dotnet-script": { "version": "2.0.1", "commands": [ "dotnet-script" ] } """;
    private const string Tool = """ "forge.ai.intercom": { "version": "0.1.3", "commands": [ "forge-intercom" ] } """;
    private const string Hiding = $$"""{ "isRoot": true, "tools": { {{Script}} } }""";
    private const string Root = $$"""{ "isRoot": true, "tools": { {{Tool}} } }""";

    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Folder(string name, string? config, string? root)
    {
        var folder = _temp.CreateFolder(name);
        if (config is not null)
        {
            _temp.WriteFile($"{name}/.config/dotnet-tools.json", config);
        }

        if (root is not null)
        {
            _temp.WriteFile($"{name}/dotnet-tools.json", root);
        }

        return folder;
    }

    private static string Line(string folder) =>
        $"MANIFEST-HIDDEN {Path.Combine(folder, ".config", "dotnet-tools.json")}: \"isRoot\": true hides the " +
        $"forge.ai.intercom entry of {Path.Combine(folder, "dotnet-tools.json")}; list the tool in this manifest, " +
        "or set \"isRoot\": false";

    /// <summary>The measured case: the line names both manifests of the checkout.</summary>
    [Fact]
    public void HiddenLine_WhenARootConfigManifestDoesNotListTheTool_ShouldNameBothManifests()
    {
        var folder = Folder("Repo", Hiding, Root);

        ToolManifests.HiddenLine(folder).ShouldBe(Line(folder));
    }

    /// <summary>A manifest that lists nothing still ends the search when it says "isRoot": true.</summary>
    [Fact]
    public void HiddenLine_WhenTheConfigManifestHasNoTools_ShouldStillName()
    {
        var folder = Folder("Repo", """{ "version": 1, "isRoot": true }""", Root);

        ToolManifests.HiddenLine(folder).ShouldBe(Line(folder));
    }

    /// <summary>The SDK reads these too (measured on SDK 11.0.101, plan 24.7): no "version", the version 1, an entry
    /// with "rollForward", a prerelease version.</summary>
    /// <param name="config">The .config manifest.</param>
    [Theory]
    [InlineData("""{ "isRoot": true, "tools": {} }""")]
    [InlineData($$"""{ "version": 1, "isRoot": true, "tools": { {{Script}} } }""")]
    [InlineData("""{"isRoot": true, "tools": {"x": {"version": "1.0", "commands": ["x"], "rollForward": false}}}""")]
    [InlineData("""{ "isRoot": true, "tools": { "x": { "version": "1.0.0-local.1", "commands": [ "x", "y" ] } } }""")]
    public void HiddenLine_WhenTheSdkReadsTheConfigManifest_ShouldName(string config)
    {
        var folder = Folder("Repo", config, Root);

        ToolManifests.HiddenLine(folder).ShouldBe(Line(folder));
    }

    /// <summary>Nothing hides the entry: the search goes on, the tool is listed where it stops, the root lists no tool,
    /// or a manifest is missing.</summary>
    /// <param name="config">The .config manifest; null for none.</param>
    /// <param name="root">The root manifest; null for none.</param>
    [Theory]
    [InlineData("""{ "version": 1, "isRoot": false, "tools": {} }""", Root)]
    [InlineData("""{ "isRoot": true, "tools": { "Forge.AI.InterCom": { "version": "0.1.3", "commands": [ "x" ] } } }""",
        Root)]
    [InlineData(Hiding, """{ "version": 1, "isRoot": true, "tools": {} }""")]
    [InlineData(null, Root)]
    [InlineData(Hiding, null)]
    public void HiddenLine_WhenNothingHidesTheEntry_ShouldBeNull(string? config, string? root) =>
        ToolManifests.HiddenLine(Folder("Repo", config, root)).ShouldBeNull();

    /// <summary>
    /// A manifest the SDK stops on itself gives no line: a comment, a trailing comma, invalid JSON, another shape; and
    /// "ISROOT" is no "isRoot" (the reviewer measured each on SDK 11.0.101, letter 60).
    /// </summary>
    /// <param name="config">The .config manifest.</param>
    [Theory]
    [InlineData("""{ "version": 1, "isRoot": true, /* mine */ "tools": {} }""")]
    [InlineData("""{ "version": 1, "isRoot": true, "tools": {}, }""")]
    [InlineData("""{ "version": 1, "isRoot": true, """)]
    [InlineData("""[ "isRoot" ]""")]
    [InlineData("""{ "version": 1, "ISROOT": true, "tools": {} }""")]
    [InlineData("""{ "version": 1, "isRoot": "true", "tools": {} }""")]
    public void HiddenLine_WhenTheSdkCouldNotReadTheConfigManifestAsARoot_ShouldBeNull(string config) =>
        ToolManifests.HiddenLine(Folder("Repo", config, Root)).ShouldBeNull();

    /// <summary>
    /// A manifest of a shape the SDK stops on gives no line either (each measured on SDK 11.0.101, plan 24.7): no
    /// "isRoot", or one that is null; a "version" that is 0, 2, a string or null; "tools" an array or null; an entry
    /// that is no object, or empty; no "version" in an entry, or a number; no "commands", none, a string, or a number
    /// in it; "rollForward" a string; a name that cannot be decoded, a lone surrogate (the reviewer, letter 66).
    /// </summary>
    /// <param name="config">The .config manifest.</param>
    [Theory]
    [InlineData("""{ "version": 1, "tools": {} }""")]
    [InlineData("""{ "isRoot": null, "tools": {} }""")]
    [InlineData("""{ "version": 0, "isRoot": true, "tools": {} }""")]
    [InlineData("""{ "version": 2, "isRoot": true, "tools": {} }""")]
    [InlineData("""{ "version": "1", "isRoot": true, "tools": {} }""")]
    [InlineData("""{ "version": null, "isRoot": true, "tools": {} }""")]
    [InlineData("""{ "isRoot": true, "tools": [] }""")]
    [InlineData("""{ "isRoot": true, "tools": null }""")]
    [InlineData("""{ "isRoot": true, "tools": { "x": 1 } }""")]
    [InlineData("""{ "isRoot": true, "tools": { "x": {} } }""")]
    [InlineData("""{ "isRoot": true, "tools": { "x": { "commands": [ "x" ] } } }""")]
    [InlineData("""{ "isRoot": true, "tools": { "x": { "version": 2, "commands": [ "x" ] } } }""")]
    [InlineData("""{ "isRoot": true, "tools": { "x": { "version": "1.0.0" } } }""")]
    [InlineData("""{ "isRoot": true, "tools": { "x": { "version": "1.0.0", "commands": [] } } }""")]
    [InlineData("""{ "isRoot": true, "tools": { "x": { "version": "1.0.0", "commands": "x" } } }""")]
    [InlineData("""{ "isRoot": true, "tools": { "x": { "version": "1.0.0", "commands": [ 1 ] } } }""")]
    [InlineData("""{"isRoot": true, "tools": {"x": {"version": "1.0", "commands": ["x"], "rollForward": "x"}}}""")]
    [InlineData("""{ "isRoot": true, "tools": { "\uD800": { "version": "1.0.0", "commands": [ "x" ] } } }""")]
    public void HiddenLine_WhenTheSdkStopsOnTheConfigManifestsShape_ShouldBeNull(string config) =>
        ToolManifests.HiddenLine(Folder("Repo", config, Root)).ShouldBeNull();

    /// <summary>
    /// A root manifest that lists the tool but that the SDK stops on gives no line, since "isRoot": false would only
    /// lead to that error: no "isRoot" ("Missing 'isRoot' entry", measured on SDK 11.0.101), or an entry it stops on
    /// after the tool's own, as it checks every entry and decodes every name.
    /// </summary>
    /// <param name="root">The root manifest.</param>
    [Theory]
    [InlineData($$"""{ "version": 1, "tools": { {{Tool}} } }""")]
    [InlineData($$"""{ "isRoot": true, "tools": { {{Tool}}, "x": { "version": "1.0.0" } } }""")]
    [InlineData($$"""{ "isRoot": true, "tools": { {{Tool}}, "\uD800": { "version": "1.0.0", "commands": ["x"] } } }""")]
    public void HiddenLine_WhenTheSdkStopsOnTheRootManifest_ShouldBeNull(string root) =>
        ToolManifests.HiddenLine(Folder("Repo", Hiding, root)).ShouldBeNull();

    /// <summary>A normal checkout is looked at once.</summary>
    [Fact]
    public void HiddenLines_InAMainCheckout_ShouldNameItOnce()
    {
        var main = Folder("Repo", Hiding, Root);
        _temp.CreateFolder("Repo", ".git");

        ToolManifests.HiddenLines(_temp.CreateFolder("Repo", "src")).ShouldBe([Line(main)]);
    }

    /// <summary>
    /// From a linked worktree the main checkout's manifests count too, each pair within its checkout: an ignored
    /// manifest of a person's own exists only there (the measured case).
    /// </summary>
    [Fact]
    public void HiddenLines_FromALinkedWorktree_ShouldNameTheMainCheckoutsPair()
    {
        var (main, worktree) = Repository(mainConfig: Hiding, worktreeConfig: null);

        ToolManifests.HiddenLines(worktree).ShouldBe([Line(main)]);
    }

    /// <summary>Both checkouts with a hiding manifest give a line each, the worktree's first.</summary>
    [Fact]
    public void HiddenLines_WhenBothCheckoutsHideTheEntry_ShouldNameEach()
    {
        var (main, worktree) = Repository(mainConfig: Hiding, worktreeConfig: Hiding);

        ToolManifests.HiddenLines(worktree).ShouldBe([Line(worktree), Line(main)]);
    }

    /// <summary>A layout that cannot be read is no fault of the command's: the look gives nothing.</summary>
    [Fact]
    public void HiddenLines_WhenTheWorktreesGitFileCannotBeRead_ShouldGiveNothing()
    {
        var (_, worktree) = Repository(mainConfig: Hiding, worktreeConfig: Hiding);
        using var held = new FileStream(Path.Combine(worktree, ".git"), FileMode.Open, FileAccess.Read, FileShare.None);

        ToolManifests.HiddenLines(worktree).ShouldBeEmpty();
    }

    /// <summary>Outside git the folder itself is looked at.</summary>
    [Fact]
    public void HiddenLines_OutsideGit_ShouldLookAtTheFolder()
    {
        var folder = Folder("Plain", Hiding, Root);

        ToolManifests.HiddenLines(folder).ShouldBe([Line(folder)]);
    }

    // Repo/.git with a linked worktree Repo-branch, each with the root manifest and the given .config manifest.
    private (string Main, string Worktree) Repository(string? mainConfig, string? worktreeConfig)
    {
        var main = Folder("Repo", mainConfig, Root);
        _temp.CreateFolder("Repo", ".git", "worktrees", "Repo-branch");
        _temp.WriteFile("Repo/.git/worktrees/Repo-branch/commondir", "../..\n");
        var worktree = Folder("Repo-branch", worktreeConfig, Root);
        _temp.WriteFile("Repo-branch/.git", $"gitdir: {_temp.Combine("Repo", ".git", "worktrees", "Repo-branch")}\n");
        return (main, worktree);
    }
}
