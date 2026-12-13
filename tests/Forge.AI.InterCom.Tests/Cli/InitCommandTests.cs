using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Tests.Cli;

/// <summary>
/// <c>init</c> and <c>init --update</c> (plan, chapter 18) on a scratch repository built from files: a <c>.git</c>
/// folder and a solution file, with the mailbox in a scratch folder. No test runs init in a real repository, and none
/// touches the Documents folder.
/// </summary>
public sealed class InitCommandTests : IDisposable
{
    private const string Protocol = "AI/Forge.AI.InterCom/protocol.md";
    private const string Requester = "AI/Forge.AI.InterCom/requester.md";
    private const string Reviewer = "AI/Forge.AI.InterCom/reviewer.md";
    private const string Codex = "AI/Forge.AI.InterCom/codex.md";
    private const string Watch = ".claude/commands/forge-intercom.watch.md";
    private const string Start = "start_codex_intercom.bat";
    private const string Unattended = "AI/Forge.AI.InterCom/codex-unattended.ps1";
    private const string UnattendedStart = "start_codex_intercom_unattended.bat";
    private const string Record = "AI/Forge.AI.InterCom/init.json";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private static readonly string[] Generated =
        [Watch, Unattended, Codex, Protocol, Requester, Reviewer, Start, UnattendedStart];
    private readonly TempFolder _temp = new();
    private readonly string _repo;
    private readonly string _box;
    private readonly ToolRunner _tool;

    public InitCommandTests()
    {
        _repo = _temp.CreateFolder("Sample");
        Directory.CreateDirectory(Path.Combine(_repo, ".git"));
        File.WriteAllText(Path.Combine(_repo, "Sample.slnx"), "<Solution />");
        _box = _temp.Combine("box");
        _tool = new ToolRunner(_repo, _temp.CreateFolder("Documents")).With("FORGE_INTERCOM_MAILBOX", _box);
    }

    public void Dispose() => _temp.Dispose();

    private Task<(int ExitCode, IReadOnlyList<string> Lines)> Init(params string[] arguments) =>
        _tool.RunArgsAsync(["init", .. arguments]).WaitAsync(Patience);

    private string RepoPath(string relative) =>
        Path.Combine(_repo, relative.Replace('/', Path.DirectorySeparatorChar));

    private string Read(string relative) => File.ReadAllText(RepoPath(relative));

    private string Readme => Path.Combine(_box, "README.md");

    private static string[] Starting(IReadOnlyList<string> lines, string prefix) =>
        [.. lines.Where(line => line.StartsWith(prefix, StringComparison.Ordinal))];

    private async Task InitializedAsync(params string[] arguments)
    {
        var (code, lines) = await Init(arguments);
        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
    }

    [Fact]
    public async Task FirstInit_ShouldWriteTheSettingsTheGuidesTheKitsTheRecordAndTheReadme()
    {
        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldBe(
        [
            $"MAILBOX {_box} (FORGE_INTERCOM_MAILBOX)",
            $"SETTINGS {Path.Combine(_repo, "forge-intercom.json")} written",
            .. Generated.Select(path => $"WROTE {path}"),
            $"WROTE {Readme}",
            "ADD-LINE CLAUDE.md: Before writing to Reviewer or watching for Reviewer's letters, read " +
            "`AI/Forge.AI.InterCom/requester.md` and follow it; `/forge-intercom.watch` runs the watch.",
            "ADD-LINE AGENTS.md: Before starting or resuming the review watch for Requester's letters, read " +
            "`AI/Forge.AI.InterCom/codex.md` and follow its active-turn workflow.",
            "INIT done: 8 written, 0 updated, 0 unchanged, 0 kept, 0 removed",
        ]);

        var settings = JsonNode.Parse(Read("forge-intercom.json"))!;
        settings["requester"]!["id"]!.GetValue<string>().ShouldBe("requester");
        settings["requester"]!["name"]!.GetValue<string>().ShouldBe("Requester");
        settings["reviewer"]!["name"]!.GetValue<string>().ShouldBe("Reviewer");
        settings["mailboxName"]!.GetValue<string>().ShouldBe("Sample");
        Read("forge-intercom.json").ShouldNotContain("\r");

        var record = JsonNode.Parse(Read(Record))!;
        record["next"].ShouldBeNull();
        record["files"]!.AsObject().Select(pair => pair.Key).ShouldBe(Generated.Order(StringComparer.Ordinal));
        foreach (var path in Generated)
        {
            Read(path).ShouldNotContain("{{");
            record["files"]![path]!.GetValue<string>().ShouldBe(GeneratedFiles.Hash(Read(path)));
        }

        Read(Protocol).ShouldContain("within 2 minutes");
        Read(Protocol).ShouldContain("`01_requester_to_reviewer.md`");
        Read(Watch).ShouldStartWith("---\ndescription: ");
        File.ReadAllText(Readme).ShouldStartWith(Templates.ReadmeMarker);
        File.ReadAllText(Readme).ShouldContain("named `Sample`");
    }

    [Fact]
    public async Task FirstInit_WithIdsAndNames_ShouldWriteThemIntoTheSettingsAndTheGuides()
    {
        var (code, lines) = await Init("--requester", "alpha", "--requester-name", "Alpha One", "--reviewer", "beta");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        var settings = JsonNode.Parse(Read("forge-intercom.json"))!;
        settings["requester"]!["name"]!.GetValue<string>().ShouldBe("Alpha One");
        settings["reviewer"]!["name"]!.GetValue<string>().ShouldBe("Beta");
        Read(Protocol).ShouldContain("`01_alpha_to_beta.md`");
        Read(Reviewer).ShouldContain("# Beta: reviewing Alpha One's requests");
        lines.ShouldContain(line => line.StartsWith(
            "ADD-LINE AGENTS.md: Before starting or resuming the review watch for Alpha One's letters",
            StringComparison.Ordinal));
    }

    [Fact]
    public async Task FirstInit_WithAFileInTheWay_ShouldWriteNothing()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RepoPath(Requester))!);
        File.WriteAllText(RepoPath(Requester), "# Ours\n");

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.WrongCall);
        lines.ShouldBe(
        [
            $"CONFLICT {Requester}: it is not a file of forge-intercom init",
            "ERROR init wrote nothing: 1 file(s) in the way are not files of forge-intercom init; move them away and " +
            "run it again.",
        ]);
        File.Exists(RepoPath("forge-intercom.json")).ShouldBeFalse();
        File.Exists(RepoPath(Record)).ShouldBeFalse();
        File.Exists(RepoPath(Protocol)).ShouldBeFalse();
        Directory.Exists(_box).ShouldBeFalse();
        Read(Requester).ShouldBe("# Ours\n");
    }

    [Fact]
    public async Task PlainInit_OnAnInitialisedRepository_ShouldSendToUpdate()
    {
        await InitializedAsync();

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldBe($"ERROR {_repo} is initialised already: run init --update.");
    }

    [Fact]
    public async Task Update_WithoutARecord_ShouldSendToInit()
    {
        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldBe($"ERROR {_repo} is not initialised: run init first.");
    }

    [Fact]
    public async Task Update_WithNothingChanged_ShouldSayUnchangedEverywhere()
    {
        await InitializedAsync();

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done);
        Starting(lines, "UNCHANGED ").ShouldBe(
            [.. Generated.Select(path => $"UNCHANGED {path}"), $"UNCHANGED {Readme}"]);
        lines.ShouldContain($"SETTINGS {Path.Combine(_repo, "forge-intercom.json")} unchanged");
        lines[^1].ShouldBe("INIT done: 0 written, 0 updated, 8 unchanged, 0 kept, 0 removed");
    }

    [Fact]
    public async Task Update_AFileChangedByHand_ShouldBeKept_AndNamedEveryTime()
    {
        await InitializedAsync();
        File.AppendAllText(RepoPath(Requester), "\nOur own rule.\n");

        var first = (await Init("--update")).Lines;
        var second = (await Init("--update")).Lines;

        const string kept = $"KEPT {Requester}: changed by hand; delete it and run init --update for the new version";
        first.ShouldContain(kept);
        second.ShouldContain(kept);
        Read(Requester).ShouldEndWith("Our own rule.\n");
    }

    [Fact]
    public async Task Update_AFileWithCrlfAndABom_ShouldStayUnchanged()
    {
        await InitializedAsync();
        var text = Read(Protocol).ReplaceLineEndings("\r\n");
        File.WriteAllText(RepoPath(Protocol), text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        (await Init("--update")).Lines.ShouldContain($"UNCHANGED {Protocol}");
    }

    [Fact]
    public async Task Update_ARecordWithCrlfAndABom_ShouldNotBeWrittenAgain()
    {
        // A checkout with core.autocrlf turns the record into CRLF; a run that changes nothing must leave it as it is,
        // or git shows it changed (measured at the code-review repository's switch-over, 2026-12-13).
        await InitializedAsync();
        var text = Read(Record).ReplaceLineEndings("\r\n");
        File.WriteAllText(RepoPath(Record), text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var before = File.ReadAllBytes(RepoPath(Record));

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines[^1].ShouldBe("INIT done: 0 written, 0 updated, 8 unchanged, 0 kept, 0 removed");
        File.ReadAllBytes(RepoPath(Record)).ShouldBe(before);
    }

    [Fact]
    public async Task Update_ARecordOfAnotherVersion_ShouldBeWrittenWithThisVersion()
    {
        await InitializedAsync();
        var version = JsonNode.Parse(Read(Record))!["tool"]!.GetValue<string>();
        var record = JsonNode.Parse(Read(Record))!;
        record["tool"] = "0.0.1";
        File.WriteAllText(RepoPath(Record), record.ToJsonString());

        (await Init("--update")).ExitCode.ShouldBe(ExitCodes.Done);

        JsonNode.Parse(Read(Record))!["tool"]!.GetValue<string>().ShouldBe(version);
    }

    [Fact]
    public async Task Update_ThatChangesAFile_ShouldLeaveNoJournalInTheRecord()
    {
        await InitializedAsync();
        File.Delete(RepoPath(Codex));

        (await Init("--update")).Lines.ShouldContain($"WROTE {Codex}");

        var record = JsonNode.Parse(Read(Record))!;
        record["next"].ShouldBeNull();
        record["files"]!.AsObject().Count.ShouldBe(8);
    }

    [Fact]
    public async Task AnInterruptedRun_WhoseFilesAreAllInPlace_ShouldStillDropItsJournal()
    {
        // The reviewer, letter 06: every file already has its final text, so each one is UNCHANGED, and only the
        // journal tells the record from the final one; a check on the count of changes alone would keep the journal.
        await InitializedAsync();
        var record = JsonNode.Parse(Read(Record))!;
        record["next"] = record["files"]!.DeepClone();
        File.WriteAllText(RepoPath(Record), record.ToJsonString());

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        Starting(lines, "UNCHANGED ").Length.ShouldBe(9);
        JsonNode.Parse(Read(Record))!["next"].ShouldBeNull();
    }

    [Fact]
    public async Task Update_ADeletedFile_ShouldBeWrittenAgain()
    {
        await InitializedAsync();
        File.Delete(RepoPath(Codex));

        (await Init("--update")).Lines.ShouldContain($"WROTE {Codex}");
        File.Exists(RepoPath(Codex)).ShouldBeTrue();
    }

    [Fact]
    public async Task Update_AfterANameChange_ShouldRenderTheFilesAgain_ButKeepAHandChangedOne()
    {
        await InitializedAsync();
        File.WriteAllText(RepoPath("forge-intercom.json"), Read("forge-intercom.json").Replace(
            "\"Reviewer\"", "\"Rita\"", StringComparison.Ordinal));
        File.AppendAllText(RepoPath(Codex), "\nOur own step.\n");

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done);
        lines.ShouldContain($"UPDATED {Protocol}");
        lines.ShouldContain($"UPDATED {Watch}");
        lines.ShouldContain(line => line.StartsWith($"KEPT {Codex}: changed by hand", StringComparison.Ordinal));
        Read(Protocol).ShouldContain("Rita (the reviewer");
        lines.ShouldContain($"UPDATED {Readme}");
    }

    [Fact]
    public async Task Update_WithAKitSetToNone_ShouldRemoveItsFile_AndOfferNoLineForIt()
    {
        await InitializedAsync();

        var (code, lines) = await Init("--update", "--reviewer-kit", "none");

        code.ShouldBe(ExitCodes.Done);
        lines.ShouldContain($"REMOVED {Codex}");
        File.Exists(RepoPath(Codex)).ShouldBeFalse();
        lines.ShouldNotContain(line => line.StartsWith("ADD-LINE AGENTS.md", StringComparison.Ordinal));
        JsonNode.Parse(Read(Record))!["reviewerKit"]!.GetValue<string>().ShouldBe("none");
        (await Init("--update")).Lines.ShouldNotContain(line => line.Contains(Codex, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Update_AKitSetToNone_WhoseFileWasChangedByHand_ShouldLeaveItAndForgetIt()
    {
        await InitializedAsync();
        File.AppendAllText(RepoPath(Watch), "\nOur own step.\n");

        var lines = (await Init("--update", "--requester-kit", "none")).Lines;

        lines.ShouldContain($"KEPT {Watch}: no longer generated; changed by hand, so left in place");
        File.Exists(RepoPath(Watch)).ShouldBeTrue();
        JsonNode.Parse(Read(Record))!["files"]!.AsObject().ContainsKey(Watch).ShouldBeFalse();
        (await Init("--update")).Lines.ShouldNotContain(line => line.Contains(Watch, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARecordNamingAForeignPath_ShouldBeRefused_BeforeAnyWrite()
    {
        await InitializedAsync();
        var record = JsonNode.Parse(Read(Record))!;
        record["files"]!["../outside.md"] = "sha256:00";
        File.WriteAllText(RepoPath(Record), record.ToJsonString());
        File.Delete(RepoPath(Codex));

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("names '../outside.md', which no kit writes");
        File.Exists(RepoPath(Codex)).ShouldBeFalse();
    }

    [Fact]
    public async Task AnInterruptedFirstInit_ShouldBeFinishedByTheNextInit()
    {
        // The reviewer, letter 97: the journal (the record's next part) names the run's files, so the next run
        // recognises what it wrote, and writes the rest.
        await InitializedAsync();
        var record = JsonNode.Parse(Read(Record))!;
        var next = new JsonObject();
        foreach (var (path, hash) in record["files"]!.AsObject())
        {
            next[path] = hash!.GetValue<string>();
        }

        record["files"] = new JsonObject();
        record["next"] = next;
        File.WriteAllText(RepoPath(Record), record.ToJsonString());
        File.Delete(RepoPath(Reviewer));
        File.Delete(RepoPath(Watch));

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain($"WROTE {Reviewer}");
        lines.ShouldContain($"WROTE {Watch}");
        lines.ShouldContain($"UNCHANGED {Protocol}");
        JsonNode.Parse(Read(Record))!["next"].ShouldBeNull();
        JsonNode.Parse(Read(Record))!["files"]!.AsObject().Count.ShouldBe(8);
    }

    [Fact]
    public async Task AnInterruptedUpdate_ThatWroteANewKitFile_ShouldKnowItAsItsOwn()
    {
        // The kit file was written, the final record was not; since then the names changed, so the file differs from
        // its new rendering. Only the journal says it is the tool's: without it, it would be a file in the way.
        await InitializedAsync("--reviewer-kit", "none");
        var record = JsonNode.Parse(Read(Record))!;
        await InitializedAsync("--update", "--reviewer-kit", "codex");
        record["next"] = new JsonObject { [Codex] = GeneratedFiles.Hash(Read(Codex)) };
        record["reviewerKit"] = "codex";
        File.WriteAllText(RepoPath(Record), record.ToJsonString());
        File.WriteAllText(RepoPath("forge-intercom.json"), Read("forge-intercom.json").Replace(
            "\"Reviewer\"", "\"Rita\"", StringComparison.Ordinal));

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain($"UPDATED {Codex}");
        Read(Codex).ShouldContain("# Rita in Codex CLI");
    }

    [Fact]
    public async Task AFileChangedBetweenTheDecisionAndTheWrite_ShouldBeKept()
    {
        await InitializedAsync();
        File.WriteAllText(RepoPath("forge-intercom.json"), Read("forge-intercom.json").Replace(
            "\"Reviewer\"", "\"Rita\"", StringComparison.Ordinal));
        _tool.BeforeInitChange = path =>
        {
            if (path == Requester)
            {
                File.AppendAllText(RepoPath(Requester), "\nAn editor's line.\n");
            }
        };

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done);
        lines.ShouldContain($"KEPT {Requester}: changed while init ran; run init --update again");
        Read(Requester).ShouldEndWith("An editor's line.\n");
        lines.ShouldContain($"UPDATED {Protocol}");
    }

    [Fact]
    public async Task ARecordedFileThatReappearsWhileInitRuns_ShouldStayKnown_NotBecomeForeign()
    {
        await InitializedAsync();
        File.Delete(RepoPath(Requester));
        _tool.BeforeInitChange = path =>
        {
            if (path == Requester)
            {
                File.WriteAllText(RepoPath(Requester), "A person's text.\n");
            }
        };

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done);
        lines.ShouldContain($"KEPT {Requester}: changed while init ran; run init --update again");
        _tool.BeforeInitChange = null;
        var (again, next) = await Init("--update");
        again.ShouldBe(ExitCodes.Done);
        next.ShouldContain($"KEPT {Requester}: changed by hand; delete it and run init --update for the new version");
        Read(Requester).ShouldBe("A person's text.\n");
    }

    [Fact]
    public async Task ALinkedFolderOnTheWay_ShouldBeRefused_BeforeAnyWrite()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var elsewhere = _temp.CreateFolder("elsewhere");
        await JunctionAsync(Path.Combine(_repo, "AI"), elsewhere);

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("is a link (a junction or a symbolic link)");
        Directory.EnumerateFileSystemEntries(elsewhere).ShouldBeEmpty();
        File.Exists(RepoPath("forge-intercom.json")).ShouldBeFalse();
    }

    [Fact]
    public async Task AKilledInitsTemporaryFiles_ShouldBeRemoved_OnlyTheToolsOwnAndOnlyWhereThisRunChecked()
    {
        var own = RepoPath($"{Protocol}.{Guid.NewGuid():N}.tmp");
        var foreign = RepoPath("AI/Forge.AI.InterCom/protocol.md.tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        File.WriteAllText(own, "half");
        File.WriteAllText(foreign, "an editor's");
        var outside = Path.Combine(_temp.CreateFolder("commands-elsewhere"), "commands");
        Directory.CreateDirectory(outside);
        var behindALink = Path.Combine(outside, $"forge-intercom.watch.md.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(behindALink, "not ours to look at");
        if (OperatingSystem.IsWindows())
        {
            await JunctionAsync(RepoPath(".claude"), Path.GetDirectoryName(outside)!);
        }

        var (code, _) = await Init("--requester-kit", "none");

        code.ShouldBe(ExitCodes.Done);
        File.Exists(own).ShouldBeFalse();
        File.Exists(foreign).ShouldBeTrue();
        File.Exists(behindALink).ShouldBeTrue();
    }

    private static async Task JunctionAsync(string link, string target)
    {
        using var junction = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true,
        })!;
        await junction.WaitForExitAsync().WaitAsync(Patience);
        junction.ExitCode.ShouldBe(0);
    }

    [Fact]
    public async Task TwoInitsAtOnce_ShouldInitialiseOnce()
    {
        var first = Task.Run(() => Init());
        var second = Task.Run(() => Init());
        var results = await Task.WhenAll(first, second);

        results.Select(result => result.ExitCode).Order().ShouldBe([ExitCodes.Done, ExitCodes.WrongCall]);
        results.Single(result => result.ExitCode == ExitCodes.WrongCall).Lines.Single()
            .ShouldBe($"ERROR {_repo} is initialised already: run init --update.");
        (await Init("--update")).Lines[^1].ShouldBe("INIT done: 0 written, 0 updated, 8 unchanged, 0 kept, 0 removed");
    }

    [Fact]
    public async Task AFileThatIsNotUtf8_ShouldBeKept()
    {
        await InitializedAsync();
        File.WriteAllBytes(RepoPath(Requester), [0x23, 0x20, 0xC3, 0x28, 0x0A]);

        (await Init("--update")).Lines.ShouldContain(
            $"KEPT {Requester}: not valid UTF-8; delete it and run init --update for the new version");
    }

    [Fact]
    public async Task Settings_WithComments_AndAKeyMissing_ShouldNotBeRewritten()
    {
        const string text = "{\n  // Ours.\n  \"requester\": { \"id\": \"alpha\", \"name\": \"Alpha\" },\n" +
            "  \"reviewer\": { \"id\": \"beta\", \"name\": \"Beta\" }\n}\n";
        File.WriteAllText(RepoPath("forge-intercom.json"), text);

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain(
            "has comments or trailing commas, which a rewrite would drop: add mailboxName, fallbackReviewer by hand " +
            "(e.g. \"mailboxName\": \"Sample\"; \"fallbackReviewer\": ");
        Read("forge-intercom.json").ShouldBe(text);
    }

    [Fact]
    public async Task Settings_Complete_ShouldStayAsTheyAre()
    {
        const string text = "{\n  // Ours.\n  \"requester\": { \"id\": \"alpha\", \"name\": \"Alpha\" },\n" +
            "  \"reviewer\": { \"id\": \"beta\", \"name\": \"Beta\" },\n  \"mailboxName\": \"Other\",\n" +
            "  \"fallbackReviewer\": \"\",\n}\n";
        File.WriteAllText(RepoPath("forge-intercom.json"), text);

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain($"SETTINGS {Path.Combine(_repo, "forge-intercom.json")} unchanged");
        Read("forge-intercom.json").ShouldBe(text);
        File.ReadAllText(Readme).ShouldContain("named `Other`");
    }

    [Fact]
    public async Task Settings_AnOptionAgainstTheFile_ShouldBeAWrongCall()
    {
        File.WriteAllText(RepoPath("forge-intercom.json"), "{ \"requester\": { \"id\": \"alpha\" } }");

        var (code, lines) = await Init("--requester", "gamma");

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("says requester.id is 'alpha'. The file decides");
    }

    [Fact]
    public async Task Settings_FromTheEnvironment_ShouldNeverBeRenderedOrWritten()
    {
        // The reviewer, letter 97: a local trial must not commit its own deadline or role into the guides.
        _tool.With("FORGE_INTERCOM_REPLY_MINUTES", "5").With("FORGE_INTERCOM_REVIEWER_NAME", "Trial")
            .With("FORGE_INTERCOM_MAILBOX_ROOT", _temp.Combine("roots"));

        await InitializedAsync();

        Read(Protocol).ShouldContain("due 10 minutes after the receipt");
        Read(Protocol).ShouldNotContain("Trial");
        var settings = Read("forge-intercom.json");
        settings.ShouldNotContain("mailboxRoot");
        settings.ShouldNotContain("Trial");
    }

    [Theory]
    [InlineData("Bad\nName")]
    [InlineData("Bob `x`")]
    [InlineData("# Heading")]
    [InlineData("")]
    public async Task ANameThatCouldBreakATemplate_ShouldBeRefused(string name)
    {
        var (code, lines) = await Init("--reviewer-name", name);

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("is not valid: one line");
        File.Exists(RepoPath("forge-intercom.json")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("--reviewer-name", "Bob\n", "--reviewer", "checker", "The name 'Bob '")]
    [InlineData("--reviewer", "checker\n", "--reviewer-name", "Checker", "The participant id 'checker '")]
    public async Task AValueEndingInALineBreak_ShouldBeRefused_OnOneLine(string option, string value, string other,
        string otherValue, string error)
    {
        // A $ anchor also matches before a final line break; the rules must not.
        var (code, lines) = await Init(option, value, other, otherValue);

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain($"{error} is not valid");
        File.Exists(RepoPath("forge-intercom.json")).ShouldBeFalse();
    }

    [Fact]
    public async Task ASettingsFileTheCommandsReadElsewhere_ShouldBeAWrongCall_NotHidden()
    {
        var elsewhere = Path.Combine(Path.GetDirectoryName(_repo)!, "forge-intercom.json");
        File.WriteAllText(elsewhere, "{ \"mailboxName\": \"SharedBox\" }");

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain($"the tool's commands here read {elsewhere}");
        File.Exists(RepoPath("forge-intercom.json")).ShouldBeFalse();
        File.Exists(Readme).ShouldBeFalse();

        // A separate repository below that folder: an empty settings file of its own is the way out.
        File.WriteAllText(RepoPath("forge-intercom.json"), "{}");
        await InitializedAsync();
        Read("forge-intercom.json").ShouldContain("\"mailboxName\": \"Sample\"");
    }

    [Fact]
    public async Task ARunFinishingAnInterruptedOne_InterruptedItself_ShouldForgetNothing()
    {
        // A first init stopped after its first file; the next run stops at the same place.
        _tool.BeforeInitChange = path =>
        {
            if (path == Codex)
            {
                throw new IOException("Simulated failure.");
            }
        };
        (await Init()).ExitCode.ShouldBe(ExitCodes.Unusable);
        File.Exists(RepoPath(Watch)).ShouldBeTrue();
        (await Init()).ExitCode.ShouldBe(ExitCodes.Unusable);

        // A new name renders the watch command anew: it is the tool's, so it is updated, not in the way.
        _tool.BeforeInitChange = null;
        File.WriteAllText(RepoPath("forge-intercom.json"), Read("forge-intercom.json").Replace(
            "\"Reviewer\"", "\"Rita\"", StringComparison.Ordinal));
        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain($"UPDATED {Watch}");
    }

    [Fact]
    public async Task AFileThatStaysLocked_ShouldEndWithTheStoppedLine()
    {
        _tool.BeforeInitChange = path =>
        {
            if (path == Protocol)
            {
                throw InterComException.Unusable("MAILBOX-ERROR", $"{path} could not be written.");
            }
        };

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.Unusable);
        lines[^1].ShouldStartWith("ERROR init stopped after 3 of 8 changes:");
        lines[^1].ShouldEndWith("Run init --update to finish it.");
    }

    [Fact]
    public async Task AFileKeptWhileInitRan_ShouldNotCountAsAChangeMade()
    {
        _tool.BeforeInitChange = path =>
        {
            if (path == Codex)
            {
                File.WriteAllText(RepoPath(Codex), "A person's file.\n");
            }
            else if (path == Protocol)
            {
                throw new IOException("Simulated failure.");
            }
        };

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.Unusable);
        lines.ShouldContain($"KEPT {Codex}: changed while init ran; run init --update again");
        lines[^1].ShouldStartWith("ERROR init stopped after 2 of 8 changes:");
    }

    [Fact]
    public async Task AFinalRecordThatCannotBeWritten_ShouldSayInitStopped_AndTheNextRunFinishesIt()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // An exclusive handle blocks a replacing rename on Windows only.
        }

        _tool.With("FORGE_INTERCOM_STUCK_SECONDS", "1");
        FileStream? held = null;
        _tool.BeforeInitChange = path =>
        {
            if (path == Reviewer)
            {
                held = new FileStream(RepoPath(Record), FileMode.Open, FileAccess.Read, FileShare.None);
            }
        };

        var (code, lines) = await Init();
        held?.Dispose();

        code.ShouldBe(ExitCodes.Unusable);
        lines[^1].ShouldStartWith("ERROR init stopped after its changes, before its final record:");
        lines[^1].ShouldEndWith("Run init --update to finish it.");
        _tool.BeforeInitChange = null;
        var (again, next) = await Init();
        again.ShouldBe(ExitCodes.Done, string.Join('\n', next));
        Read(Record).ShouldNotContain("\"next\"");
    }

    [Fact]
    public async Task ARecordThatCannotBeWritten_AfterNoChange_ShouldAskForTheSameCommandAgain()
    {
        await InitializedAsync();
        File.Delete(RepoPath(Record));
        Directory.CreateDirectory(RepoPath(Record));
        _tool.With("FORGE_INTERCOM_STUCK_SECONDS", "1");

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.Unusable);
        lines[^1].ShouldStartWith("ERROR init could not write its record:");
        lines[^1].ShouldEndWith("Run the same command again.");
    }

    [Fact]
    public async Task CompletingTheSettings_ShouldKeepTheValuesAsWritten()
    {
        File.WriteAllText(RepoPath("forge-intercom.json"),
            "{ \"requester\": { \"id\": \"alpha\", \"name\": \"Árvíztűrő Bot\" }, " +
            "\"reviewer\": { \"id\": \"beta\", \"name\": \"Rock'n Roll Bot\" } }");

        await InitializedAsync();

        var text = Read("forge-intercom.json");
        text.ShouldContain("\"Árvíztűrő Bot\"");
        text.ShouldContain("\"Rock'n Roll Bot\"");
        text.ShouldContain("\"mailboxName\"");
    }

    [Fact]
    public async Task ALineTheRepositoryWrapped_ShouldStillBePresent()
    {
        var (_, first) = await Init();
        const string prefix = "ADD-LINE AGENTS.md: ";
        var words = Starting(first, prefix).Single()[prefix.Length..].Split(' ');
        File.WriteAllText(RepoPath("AGENTS.md"),
            "# Rules\n\n- " + string.Join(' ', words[..8]) + "\n  " + string.Join(' ', words[8..]) + "\n");

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done);
        lines.ShouldContain("LINE-PRESENT AGENTS.md");
    }

    [Fact]
    public async Task TheRequestersLine_ShouldGoWhereClaudeCodeReadsIt()
    {
        File.WriteAllText(RepoPath("CLAUDE.md"), "# Notes\n\n@AGENTS.md\n");

        var lines = (await Init()).Lines;

        lines.ShouldContain(line => line.StartsWith("ADD-LINE AGENTS.md: Before writing to Reviewer",
            StringComparison.Ordinal));
        lines.ShouldNotContain(line => line.StartsWith("ADD-LINE CLAUDE.md", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALineAlreadyThere_ShouldBeSaidPresent()
    {
        var lines = (await Init()).Lines;
        var line = Starting(lines, "ADD-LINE AGENTS.md: ").Single()["ADD-LINE AGENTS.md: ".Length..];
        File.WriteAllText(RepoPath("AGENTS.md"), "# Rules\n\n" + line + "\n");

        (await Init("--update")).Lines.ShouldContain("LINE-PRESENT AGENTS.md");
    }

    [Fact]
    public async Task TheMailboxReadme_ShouldBeLeftAlone_WhenItIsAPersonsOrAFolder()
    {
        Directory.CreateDirectory(_box);
        File.WriteAllText(Readme, "# Our notes\n");

        (await Init()).Lines.ShouldContain($"KEPT {Readme}: not written by forge-intercom");
        File.ReadAllText(Readme).ShouldBe("# Our notes\n");

        File.Delete(Readme);
        Directory.CreateDirectory(Readme);
        (await Init("--update")).Lines.ShouldContain($"KEPT {Readme}: a folder is in its place");
    }

    [Fact]
    public async Task AMailboxReadmeWhoseFirstLineOnlyStartsWithTheMarker_ShouldBeLeftAlone()
    {
        Directory.CreateDirectory(_box);
        var text = Templates.ReadmeMarker + " kept by us\n# Our notes\n";
        File.WriteAllText(Readme, text);

        (await Init()).Lines.ShouldContain($"KEPT {Readme}: not written by forge-intercom");
        File.ReadAllText(Readme).ShouldBe(text);
    }

    /// <summary>
    /// The reviewer's case (letter 105): a foreign handle holds the replacing rename back; meanwhile an editor saves
    /// the target; the handle goes. The "editor" saves only once init's temporary file is there, that is, after
    /// init's re-check right before the change, so only a check before every attempt can see it.
    /// </summary>
    private static Task<string> SaveWhileHeldAsync(FileStream held, string folder, string temporaryPattern,
        string target, string text) => Task.Run(async () =>
        {
            try
            {
                var attempt = 0;
                for (; attempt < 1000 &&
                     !Directory.EnumerateFiles(folder, temporaryPattern, SearchOption.AllDirectories).Any(); attempt++)
                {
                    await Task.Delay(5);
                }

                await Task.Delay(60);
                File.WriteAllText(target, text);

                // The handle goes some time after the save, not at once: a save and a release in the same instant
                // would fall between init's check and its rename, a gap the check does not promise to close.
                await Task.Delay(50);
                return attempt < 1000 ? $"the editor saved after {attempt} looks" : "init's temporary never seen";
            }
            finally
            {
                await held.DisposeAsync();
            }
        });

    [Fact]
    public async Task AGeneratedFileSavedWhileTheRenameIsHeldBack_ShouldBeKept()
    {
        await InitializedAsync();
        File.WriteAllText(RepoPath("forge-intercom.json"), Read("forge-intercom.json").Replace(
            "\"Reviewer\"", "\"Rita\"", StringComparison.Ordinal));
        Task<string>? editor = null;
        _tool.BeforeInitChange = path =>
        {
            if (path == Protocol)
            {
                // A reader that shares reading and writing, not deletion: it blocks the rename, not the editor.
                var held = new FileStream(RepoPath(Protocol), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                editor = SaveWhileHeldAsync(held, Path.GetDirectoryName(RepoPath(Protocol))!, "protocol.md.*.tmp",
                    RepoPath(Protocol), "An editor's save.\n");
            }
        };

        var (code, lines) = await Init("--update");
        var seen = await editor!.WaitAsync(Patience);

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain($"KEPT {Protocol}: changed while init ran; run init --update again", seen);
        Read(Protocol).ShouldBe("An editor's save.\n");
        _tool.BeforeInitChange = null;
        (await Init("--update")).Lines.ShouldContain(line =>
            line.StartsWith($"KEPT {Protocol}: changed by hand", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASettingsFileSavedWhileTheRenameIsHeldBack_ShouldStopTheRun_AndKeepTheSave()
    {
        const string start = "{ \"requester\": { \"id\": \"alpha\" }, \"reviewer\": { \"id\": \"beta\" } }";
        File.WriteAllText(RepoPath("forge-intercom.json"), start);
        var held = new FileStream(RepoPath("forge-intercom.json"), FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite);
        var editor = SaveWhileHeldAsync(held, _repo, "forge-intercom.json.*.tmp", RepoPath("forge-intercom.json"),
            "{ \"requester\": { \"id\": \"alpha\", \"name\": \"Saved\" }, \"reviewer\": { \"id\": \"beta\" } }");

        var (code, lines) = await Init();
        var seen = await editor.WaitAsync(Patience);

        code.ShouldBe(ExitCodes.WrongCall, seen);
        lines[^1].ShouldContain("changed while init ran: run init again.");
        Read("forge-intercom.json").ShouldContain("\"Saved\"");
        File.Exists(RepoPath(Protocol)).ShouldBeFalse();
    }

    [Fact]
    public async Task AMailboxReadmeTakenOverWhileTheRenameIsHeldBack_ShouldBeKept()
    {
        await InitializedAsync();
        File.WriteAllText(RepoPath("forge-intercom.json"), Read("forge-intercom.json").Replace(
            "\"Reviewer\"", "\"Rita\"", StringComparison.Ordinal));
        var held = new FileStream(Readme, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var editor = SaveWhileHeldAsync(held, _box, "readme-*.tmp", Readme, "# Ours now\n");

        var (code, lines) = await Init("--update");
        var seen = await editor.WaitAsync(Patience);

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain($"KEPT {Readme}: changed while init ran", seen);
        File.ReadAllText(Readme).ShouldBe("# Ours now\n");
    }

    [Fact]
    public async Task AMailboxReadmeThatCannotBeWritten_ShouldSayTheRepositoryIsDone()
    {
        await InitializedAsync();
        File.WriteAllText(RepoPath("forge-intercom.json"), Read("forge-intercom.json").Replace(
            "\"Reviewer\"", "\"Rita\"", StringComparison.Ordinal));
        _tool.With("FORGE_INTERCOM_STUCK_SECONDS", "1");
        int code;
        IReadOnlyList<string> lines;
        using (new FileStream(Readme, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (code, lines) = await Init("--update");
        }

        code.ShouldBe(ExitCodes.Unusable);
        lines[^1].ShouldStartWith("ERROR init set the repository up, but not the mailbox's README.md:");
        lines[^1].ShouldEndWith("Run init --update to finish it.");
        Read(Record).ShouldNotContain("\"next\"");
        (await Init("--update")).Lines.ShouldContain($"UPDATED {Readme}");
    }

    [Fact]
    public async Task TheRootLock_ShouldBeOne_ForACheckoutReachedThroughAJunction()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var alias = _temp.Combine("alias");
        await JunctionAsync(alias, _repo);

        Forge.AI.InterCom.Cli.InitCommand.RootLockPath(alias).ShouldBe(
            Forge.AI.InterCom.Cli.InitCommand.RootLockPath(_repo));
        Forge.AI.InterCom.Cli.InitCommand.RootLockPath(Path.Combine(alias, "src")).ShouldBe(
            Forge.AI.InterCom.Cli.InitCommand.RootLockPath(Path.Combine(_repo, "src")));
        Forge.AI.InterCom.Cli.InitCommand.RootLockPath(_temp.Combine("other")).ShouldNotBe(
            Forge.AI.InterCom.Cli.InitCommand.RootLockPath(_repo));
    }

    [Fact]
    public async Task TheMailboxReadme_ShouldBeReplaced_WhileItIsTheTools()
    {
        await InitializedAsync();
        File.AppendAllText(Readme, "A line the tool did not write.\n");

        (await Init("--update")).Lines.ShouldContain($"UPDATED {Readme}");
        File.ReadAllText(Readme).ShouldNotContain("A line the tool did not write.");
    }

    private static string BeforeTheFallback()
    {
        using var stream = typeof(InitCommandTests).Assembly.GetManifestResourceStream(
            "Forge.AI.InterCom.Tests.TestData.requester.without-fallback.md")!;
        using var reader = new StreamReader(stream, new UTF8Encoding(false));
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private void SetFallbackReviewer(string? value)
    {
        var settings = JsonNode.Parse(Read("forge-intercom.json"))!.AsObject();
        settings.Remove("fallbackReviewer");
        if (value is not null)
        {
            settings["fallbackReviewer"] = value;
        }

        File.WriteAllText(RepoPath("forge-intercom.json"), settings.ToJsonString());
    }

    [Fact]
    public async Task WithoutAFallbackReviewer_TheRequesterGuide_ShouldBeTheOneTheToolWroteBeforeIt()
    {
        await InitializedAsync("--fallback-reviewer", "none");

        Read(Requester).ShouldBe(BeforeTheFallback());
    }

    private byte[] RawBytes(string path) => File.ReadAllBytes(RepoPath(path));

    private static bool HasLoneLf(byte[] bytes) =>
        bytes.Select((value, index) => value == (byte)'\n' && (index == 0 || bytes[index - 1] != (byte)'\r')).Any(x => x);

    [Fact]
    public async Task TheCodexKit_ShouldWriteTheStartScriptWithCrlfAndRecordIt()
    {
        await InitializedAsync();

        var bytes = RawBytes(Start);
        HasLoneLf(bytes).ShouldBeFalse("cmd.exe reads a batch file with LF line ends unreliably (plan, 22.10)");
        bytes.ShouldAllBe(value => value < 0x80, "the script is ASCII: cmd.exe reads it in the active code page");
        var text = Read(Start);
        text.ShouldNotContain("{{");
        text.ShouldContain("dotnet forge-intercom pending");
        text.ShouldContain("Read AI/Forge.AI.InterCom/codex.md");
        text.ShouldContain("$code = $LASTEXITCODE");
        text.ShouldContain("--sandbox workspace-write");
        text.ShouldContain("--add-dir $mailbox");
        text.ShouldNotContain("for /f", Case.Insensitive, "no path may pass through the console's code page");
        JsonNode.Parse(Read(Record))!["files"]![Start]!.GetValue<string>().ShouldBe(GeneratedFiles.Hash(text));
    }

    [Fact]
    public async Task WithoutTheCodexKit_ShouldWriteNoStartScript()
    {
        await InitializedAsync("--reviewer-kit", "none");

        File.Exists(RepoPath(Start)).ShouldBeFalse();
        File.Exists(RepoPath(UnattendedStart)).ShouldBeFalse();
        File.Exists(RepoPath(Unattended)).ShouldBeFalse();
    }

    [Fact]
    public async Task TheCodexKit_ShouldWriteTheUnattendedStartAndItsScript_AndRecordThem()
    {
        await InitializedAsync();

        var start = RawBytes(UnattendedStart);
        HasLoneLf(start).ShouldBeFalse("cmd.exe reads a batch file with LF line ends unreliably (plan, 22.10)");
        start.ShouldAllBe(value => value < 0x80, "the script is ASCII: cmd.exe reads it in the active code page");
        Read(UnattendedStart).ShouldContain(
            "-ExecutionPolicy Bypass -File \"%~dp0AI\\Forge.AI.InterCom\\codex-unattended.ps1\"");
        var script = RawBytes(Unattended);
        script.ShouldAllBe(value => value < 0x80, "Windows PowerShell 5.1 reads a file without a BOM as ANSI");
        script.ShouldNotContain((byte)'\r', "only a batch file is written with CRLF");
        var record = JsonNode.Parse(Read(Record))!["files"]!;
        record[UnattendedStart]!.GetValue<string>().ShouldBe(GeneratedFiles.Hash(Read(UnattendedStart)));
        record[Unattended]!.GetValue<string>().ShouldBe(GeneratedFiles.Hash(Read(Unattended)));
    }

    [Fact]
    public async Task Update_TheUnattendedScriptChangedByHand_ShouldBeKept()
    {
        await InitializedAsync();
        File.AppendAllText(RepoPath(Unattended), "# our own interval\n");

        var (_, lines) = await Init("--update");

        lines.ShouldContain(line => line.StartsWith($"KEPT {Unattended}: changed by hand", StringComparison.Ordinal));
        Read(Unattended).ShouldContain("# our own interval");
    }

    [Fact]
    public async Task Update_AStartScriptCheckedOutWithLf_ShouldBeWrittenAgainWithCrlf()
    {
        await InitializedAsync();
        File.WriteAllText(RepoPath(Start), Read(Start).Replace("\r\n", "\n", StringComparison.Ordinal));
        HasLoneLf(RawBytes(Start)).ShouldBeTrue();

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        Starting(lines, "UPDATED ").ShouldBe([$"UPDATED {Start}"]);
        HasLoneLf(RawBytes(Start)).ShouldBeFalse();
        (await Init("--update")).Lines.ShouldContain($"UNCHANGED {Start}");
    }

    [Fact]
    public async Task Update_AStartScriptWithABom_ShouldBeWrittenAgainWithout()
    {
        await InitializedAsync();
        File.WriteAllText(RepoPath(Start), Read(Start), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        RawBytes(Start)[0].ShouldBe((byte)0xEF);

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        Starting(lines, "UPDATED ").ShouldBe([$"UPDATED {Start}"]);
        RawBytes(Start)[0].ShouldBe((byte)'@');
    }

    [Fact]
    public async Task Update_AStartScriptChangedByHand_ShouldBeKept()
    {
        await InitializedAsync();
        File.AppendAllText(RepoPath(Start), "rem our own option\r\n");

        var (_, lines) = await Init("--update");

        lines.ShouldContain(line => line.StartsWith($"KEPT {Start}: changed by hand", StringComparison.Ordinal));
        Read(Start).ShouldContain("rem our own option");
    }

    [Theory]
    [InlineData("")]
    [InlineData("a helper agent of the requester's CLI")]
    public async Task TheRequesterGuide_WithOrWithoutAFallback_ShouldCloseTheGateUntilAPersonOrAModelOpensIt(
        string? fallback)
    {
        await InitializedAsync();
        SetFallbackReviewer(fallback);
        await InitializedAsync("--update");

        var guide = Read(Requester);

        guide.ShouldContain("In a new session, or after a restart of your CLI or of the machine, the gate is closed");
        guide.ShouldContain("Only a person's or a model's act opens it, never a process's");
        guide.ShouldContain("A progress letter does not open it");
        guide.ShouldContain("| the person says Reviewer has stopped | closed | only a new word of the person's |");
        guide.ShouldContain("With the gate open, `INBOX none` stops this");
        guide.ShouldContain("the strongest closure in force decides");
        guide.ShouldContain("a later `QUIET` that includes a request whose deadline passed after that word\ncloses it again");
        guide.ShouldContain("stays in force until the person opens the gate again, even if a receipt or a reply\narrives");
        guide.ShouldNotContain("then at any time, on any topic");
    }

    [Fact]
    public async Task AFallbackReviewerSetAndSwitchedOff_ShouldChangeTheRequesterGuideAlone_AndBringItBack()
    {
        await InitializedAsync("--fallback-reviewer", "none");
        string[] others = [Protocol, Reviewer, Codex, Watch, Start];
        var before = others.ToDictionary(path => path, Read);
        var readme = File.ReadAllText(Readme);
        const string fallback = "a helper agent of the requester's CLI";

        SetFallbackReviewer(fallback);
        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        Starting(lines, "UPDATED ").ShouldBe([$"UPDATED {Requester}"]);
        lines.ShouldNotContain(line => line.StartsWith("WROTE ", StringComparison.Ordinal) ||
            line.StartsWith("KEPT ", StringComparison.Ordinal) ||
            line.StartsWith("REMOVED ", StringComparison.Ordinal));
        Read(Requester).ShouldContain($"The fallback reviewer is {fallback}.");
        Read(Requester).ShouldContain("## If Reviewer is not asked, or does not answer");
        Read(Requester).ShouldContain("With the gate closed, write no letter: give the request to the fallback reviewer");
        Read(Requester).ShouldContain("With the gate closed, after `NO-RECEIPT` or `NO-REPLY`");
        foreach (var path in others)
        {
            Read(path).ShouldBe(before[path], path);
            Read(path).ShouldNotContain(fallback);
        }

        File.ReadAllText(Readme).ShouldBe(readme);

        SetFallbackReviewer(string.Empty);
        (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        Starting(lines, "UPDATED ").ShouldBe([$"UPDATED {Requester}"]);
        Read(Requester).ShouldBe(BeforeTheFallback());
        foreach (var path in others)
        {
            Read(path).ShouldBe(before[path], path);
        }

        File.ReadAllText(Readme).ShouldBe(readme);
    }

    // Plan, chapter 23: a fallback reviewer by default with the claude-code kit.

    private JsonNode? FallbackInSettings() => JsonNode.Parse(Read("forge-intercom.json"))!["fallbackReviewer"];

    private string SettingsLine(string how) => $"SETTINGS {Path.Combine(_repo, "forge-intercom.json")} {how}";

    /// <summary>
    /// A tool manifest that hides this tool's entry in the repository gets its line right before the closing one, and
    /// the run stays a success (plan, chapter 24).
    /// </summary>
    [Fact]
    public async Task Init_WhenAConfigManifestHidesTheToolsEntry_ShouldSayItBeforeTheClosingLine()
    {
        Directory.CreateDirectory(RepoPath(".config"));
        File.WriteAllText(RepoPath(".config/dotnet-tools.json"), """{ "version": 1, "isRoot": true, "tools": {} }""");
        File.WriteAllText(RepoPath("dotnet-tools.json"),
            """{ "isRoot": true, "tools": { "forge.ai.intercom": { "version": "0.1.3", "commands": [ "x" ] } } }""");

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines[^2].ShouldStartWith($"MANIFEST-HIDDEN {RepoPath(".config/dotnet-tools.json")}: ");
        lines[^1].ShouldStartWith("INIT done: ");
        Starting(lines, "MANIFEST-HIDDEN ").Length.ShouldBe(1);
    }

    [Fact]
    public async Task FirstInit_WithTheClaudeCodeKit_ShouldWriteTheFableSubagentAsTheFallbackReviewer()
    {
        await InitializedAsync();

        FallbackInSettings()!.GetValue<string>()
            .ShouldBe("a Fable subagent, started with Claude Code's Agent tool and model \"fable\"");
        Read(Requester).ShouldContain(
            "The fallback reviewer is a Fable subagent, started with Claude Code's Agent tool and model \"fable\".");
    }

    [Fact]
    public async Task FirstInit_WithoutTheClaudeCodeKit_ShouldWriteNoFallbackReviewer()
    {
        await InitializedAsync("--requester-kit", "none");

        FallbackInSettings().ShouldBeNull();
        Read(Requester).ShouldBe(BeforeTheFallback());
    }

    [Theory]
    [InlineData("claude-code")]
    [InlineData("none")]
    public async Task TheFallbackReviewerOption_ShouldBeWrittenWithEitherKit(string kit)
    {
        await InitializedAsync("--requester-kit", kit, "--fallback-reviewer", "  a helper agent\t");

        FallbackInSettings()!.GetValue<string>().ShouldBe("a helper agent");
        Read(Requester).ShouldContain("The fallback reviewer is a helper agent.");
    }

    [Fact]
    public async Task TheFallbackReviewerOption_None_ShouldWriteAnEmptyValueThatAnUpdateKeeps()
    {
        await InitializedAsync("--fallback-reviewer", "none");
        FallbackInSettings()!.GetValue<string>().ShouldBe(string.Empty);

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain(SettingsLine("unchanged"));
        FallbackInSettings()!.GetValue<string>().ShouldBe(string.Empty);
        Read(Requester).ShouldBe(BeforeTheFallback());
    }

    [Theory]
    [InlineData("a helper\nagent")]
    [InlineData("a {{helper}} agent")]
    public async Task TheFallbackReviewerOption_WhenNotValid_ShouldBeAWrongCallThatWritesNothing(string value)
    {
        var (code, lines) = await Init("--fallback-reviewer", value);

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("fallbackReviewer is not valid");
        File.Exists(RepoPath("forge-intercom.json")).ShouldBeFalse();
        File.Exists(RepoPath(Requester)).ShouldBeFalse();
    }

    [Fact]
    public async Task TheFallbackReviewerOption_WhenTooLong_ShouldBeAWrongCall()
    {
        var (code, lines) = await Init("--fallback-reviewer", new string('a', Settings.MaxFallbackReviewerLength + 1));

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("fallbackReviewer is not valid");
    }

    [Theory]
    [InlineData("a helper agent", "a helper agent")]
    [InlineData(" a helper agent\t", "a helper agent")]
    [InlineData("", "none")]
    public async Task TheFallbackReviewerOption_SameAsTheFile_ShouldPass(string inFile, string option)
    {
        await InitializedAsync();
        SetFallbackReviewer(inFile);

        var (code, lines) = await Init("--update", "--fallback-reviewer", option);

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain(SettingsLine("unchanged"));
    }

    [Theory]
    [InlineData("a helper agent", "another agent")]
    [InlineData("", "a helper agent")]
    [InlineData("a helper agent", "none")]
    public async Task TheFallbackReviewerOption_AgainstTheFile_ShouldBeAWrongCall(string inFile, string option)
    {
        await InitializedAsync();
        SetFallbackReviewer(inFile);

        var (code, lines) = await Init("--update", "--fallback-reviewer", option);

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain($"says fallbackReviewer is '{inFile}'. The file decides");
        FallbackInSettings()!.GetValue<string>().ShouldBe(inFile);
    }

    [Fact]
    public async Task Update_WithTheKeyMissing_ShouldCompleteItAndRenderTheGuide()
    {
        await InitializedAsync("--fallback-reviewer", "none");
        SetFallbackReviewer(null);

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain(SettingsLine("completed: fallbackReviewer"));
        Starting(lines, "UPDATED ").ShouldBe([$"UPDATED {Requester}"]);
        FallbackInSettings()!.GetValue<string>().ShouldBe(GeneratedFiles.ClaudeCodeFallbackReviewer);
    }

    [Fact]
    public async Task Update_WithANullValue_ShouldTakeItAsMissing()
    {
        await InitializedAsync("--fallback-reviewer", "none");
        var settings = JsonNode.Parse(Read("forge-intercom.json"))!.AsObject();
        settings["fallbackReviewer"] = null;
        File.WriteAllText(RepoPath("forge-intercom.json"), settings.ToJsonString());

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain(SettingsLine("completed: fallbackReviewer"));
        FallbackInSettings()!.GetValue<string>().ShouldBe(GeneratedFiles.ClaudeCodeFallbackReviewer);
    }

    [Theory]
    [InlineData("none", "")]
    [InlineData(" a helper agent\t", "a helper agent")]
    public async Task Update_WithTheKeyMissing_AndTheOption_ShouldWriteTheOptionsValue(string option, string written)
    {
        // The README's command for a repository set up before 0.1.2 (the reviewer, letter 51).
        await InitializedAsync("--fallback-reviewer", "none");
        SetFallbackReviewer(null);

        var (code, lines) = await Init("--update", "--fallback-reviewer", option);

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain(SettingsLine("completed: fallbackReviewer"));
        FallbackInSettings()!.GetValue<string>().ShouldBe(written);
    }

    [Fact]
    public async Task Update_OnARecordWithoutTheClaudeCodeKit_ShouldFollowTheKitItResolves()
    {
        // The reviewer, letter 48: the kit is resolved once, before the settings are merged.
        await InitializedAsync("--requester-kit", "none");

        var (code, lines) = await Init("--update");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain(SettingsLine("unchanged"));
        FallbackInSettings().ShouldBeNull();

        (code, lines) = await Init("--update", "--requester-kit", "claude-code");

        code.ShouldBe(ExitCodes.Done, string.Join('\n', lines));
        lines.ShouldContain(SettingsLine("completed: fallbackReviewer"));
        lines.ShouldContain($"WROTE {Watch}");
        lines.ShouldContain($"UPDATED {Requester}");
        FallbackInSettings()!.GetValue<string>().ShouldBe(GeneratedFiles.ClaudeCodeFallbackReviewer);
        Read(Requester).ShouldContain("The fallback reviewer is a Fable subagent");
    }

    [Fact]
    public async Task Settings_WithComments_AndOnlyTheFallbackReviewerMissing_ShouldNameItsLineReadyToCopy()
    {
        const string text = "{\n  // Ours.\n  \"requester\": { \"id\": \"alpha\", \"name\": \"Alpha\" },\n" +
            "  \"reviewer\": { \"id\": \"beta\", \"name\": \"Beta\" },\n  \"mailboxName\": \"Other\",\n}\n";
        File.WriteAllText(RepoPath("forge-intercom.json"), text);
        var before = File.ReadAllBytes(RepoPath("forge-intercom.json"));

        var (code, lines) = await Init();

        code.ShouldBe(ExitCodes.WrongCall);
        lines.Single().ShouldContain("add fallbackReviewer by hand (e.g. \"fallbackReviewer\": " +
            "\"a Fable subagent, started with Claude Code's Agent tool and model \\\"fable\\\"\"), " +
            "and run init again.");
        File.ReadAllBytes(RepoPath("forge-intercom.json")).ShouldBe(before);
    }
}
