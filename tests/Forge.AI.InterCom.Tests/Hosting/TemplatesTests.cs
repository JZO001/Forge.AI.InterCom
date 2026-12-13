using System.Text.RegularExpressions;
using Forge.AI.InterCom.Cli;
using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Tests.Hosting;

/// <summary>
/// The templates against drift (plan, chapter 18.11): each renders without a placeholder left, each command it names
/// is one the tool has with options its usage names, and each output prefix it names is one the code writes. The
/// settings are neutral: invariant 1 holds for the test data too.
/// </summary>
public sealed partial class TemplatesTests
{
    private static readonly Settings Sample = new()
    {
        Requester = new Participant("asker", "Asker"),
        Reviewer = new Participant("checker", "Checker"),
    };

    private static readonly string[] Commands =
        ["send", "wait", "watch", "status", "read", "next", "respond", "inbox", "pending", "init", "help"];

    public static TheoryData<string> Names => [.. Templates.All];

    private static string Rendered(string name) =>
        Templates.Render(Templates.Load(name), Templates.Values(Sample, "Sample"));

    private static readonly Settings SampleWithFallback = Sample with { FallbackReviewer = "a helper agent" };

    private static string RenderedWithFallback(string name) =>
        Templates.Render(Templates.Load(name), Templates.Values(SampleWithFallback, "Sample"));

    /// <summary>Both branches of every section, so each command and prefix in either is checked.</summary>
    private static string BothWays(string name) => Rendered(name) + "\n" + RenderedWithFallback(name);

    [Theory]
    [MemberData(nameof(Names))]
    public void ATemplate_ShouldBeEmbedded_AndRenderWithNoPlaceholderLeft(string name)
    {
        var text = Rendered(name);

        text.ShouldNotBeNullOrWhiteSpace();
        text.ShouldNotContain("{{");
        text.ShouldNotContain("\r");
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void ACommandInATemplate_ShouldBeTheTools_WithOptionsItsUsageNames(string name)
    {
        var usage = CommandLine.Usage;
        foreach (Match match in CommandInText().Matches(BothWays(name)))
        {
            Commands.ShouldContain(match.Groups[1].Value, $"{name}: {match.Value}");
            foreach (Match option in Option().Matches(match.Groups[2].Value))
            {
                Regex.IsMatch(usage, Regex.Escape(option.Value) + "(?![a-z-])")
                    .ShouldBeTrue($"{name}: {match.Value}: {option.Value} is not in the usage");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AnOutputPrefixInATemplate_ShouldBeOneTheCodeWrites(string name)
    {
        var written = PrefixesInTheSources();
        foreach (Match span in Backticked().Matches(BothWays(name)))
        {
            var first = span.Groups[1].Value.Split(' ')[0];
            if (Prefix().IsMatch(first))
            {
                written.ShouldContain(first, $"{name}: `{span.Groups[1].Value}`");
            }
        }
    }

    [Theory]
    [InlineData(120, "2 minutes")]
    [InlineData(60, "1 minute")]
    [InlineData(30, "30 seconds")]
    [InlineData(1, "1 second")]
    [InlineData(90, "90 seconds")]
    [InlineData(1.5, "1.5 seconds")]
    [InlineData(1.04, "1 second")]
    public void ADuration_ShouldReadAsPeopleSayIt(double seconds, string expected) =>
        Templates.Duration(seconds).ShouldBe(expected);

    /// <summary>Every upper-case word the tool's sources start a string with: the output lines' prefixes.</summary>
    private static HashSet<string> PrefixesInTheSources()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "src", "Forge.AI.InterCom")))
        {
            folder = folder.Parent;
        }

        folder.ShouldNotBeNull("the repository's src folder, above the test's output");
        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(folder.FullName, "src", "Forge.AI.InterCom"), "*.cs",
                     SearchOption.AllDirectories))
        {
            foreach (Match match in SourcePrefix().Matches(File.ReadAllText(file)))
            {
                prefixes.Add(match.Groups[1].Value);
            }
        }

        return prefixes;
    }

    [GeneratedRegex(@"dotnet forge-intercom ([a-z]+)([^`\n]*)")]
    private static partial Regex CommandInText();

    [GeneratedRegex(@"--[a-z][a-z-]*")]
    private static partial Regex Option();

    [GeneratedRegex(@"`([^`\n]+)`")]
    private static partial Regex Backticked();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^[A-Z][A-Z]+(-[A-Z]+)*$")]
    private static partial Regex Prefix();

    [GeneratedRegex(@"""([A-Z][A-Z]+(?:-[A-Z]+)*)[ "":]")]
    private static partial Regex SourcePrefix();

    private static readonly Dictionary<string, string> SectionValues = new(StringComparer.Ordinal)
    {
        ["set"] = "on",
        ["empty"] = "",
        ["name"] = "Asker",
    };

    [Fact]
    public void ASection_ShouldKeepItsLines_WhenItsConditionHolds_AndLoseItsTagLines()
    {
        const string template = "a\n{{#set}}\nb {{name}}\n{{/set}}\n{{^set}}\nc\n{{/set}}\n" +
            "{{#empty}}\nd\n{{/empty}}\n  {{^empty}}\ne\n{{/empty}}\nf\n";

        Templates.Render(template, SectionValues).ShouldBe("a\nb Asker\ne\nf\n");
    }

    [Fact]
    public void AValue_ShouldBePutInOnce_AsItIs()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["a"] = "{{b}}", ["b"] = "B" };

        Templates.Render("x {{a}}\n", values).ShouldBe("x {{b}}\n");
    }

    public static TheoryData<string> BrokenTemplates =>
    [
        "a\n{{/set}}\n",
        "{{#set}}\na\n{{/empty}}\n",
        "{{#set}}\na\n",
        "{{#set}}\n{{^empty}}\na\n{{/empty}}\n{{/set}}\n",
        "{{#unknown}}\na\n{{/unknown}}\n",
        "a {{#set}} b {{/set}}\n",
        "{{^set}}\n{{unknown}}\n{{/set}}\n",
        "{{#set}}\n{{^set}}\na\n{{/set}}\n",
        "x {{^set}}\n",
    ];

    [Theory]
    [MemberData(nameof(BrokenTemplates))]
    public void ATemplateOutOfTheSectionGrammar_ShouldBeTheToolsOwnFault(string template) =>
        Should.Throw<InvalidOperationException>(() => Templates.Render(template, SectionValues));

    [Theory]
    [MemberData(nameof(Names))]
    public void ATemplate_ShouldRenderBothWays_WithAndWithoutAFallbackReviewer(string name)
    {
        var without = Rendered(name);
        var with = RenderedWithFallback(name);

        with.ShouldNotContain("{{");
        if (name == Templates.Requester)
        {
            with.ShouldContain($"The fallback reviewer is {SampleWithFallback.FallbackReviewer}.");
            without.ShouldNotContain("fallback", Case.Insensitive);
        }
        else
        {
            with.ShouldBe(without, "only the requester's guide names the fallback reviewer (plan, chapter 20.1)");
        }
    }

    /// <summary>A repository that has just installed the tool has no rule on when to ask (plan, chapter 26): the
    /// guides name default occasions, which the repository's rules replace occasion by occasion.</summary>
    [Fact]
    public void TheGuides_ShouldNameTheDefaultOccasions_AndBoundTheFollowUps()
    {
        foreach (var rendered in new[] { Rendered(Templates.Requester), RenderedWithFallback(Templates.Requester) })
        {
            var guide = Whitespace().Replace(rendered, " ");
            guide.ShouldContain("a rule of theirs on an occasion replaces the default for it, and the others stay");
            guide.ShouldContain("**A plan**, when it is ready, before the coding starts");
            guide.ShouldContain("do not leave the mode to send it");
            guide.ShouldContain("**A finished change**, after your own checks");
            guide.ShouldContain("At most two follow-ups for a plan or a change, whoever answers them");
            guide.ShouldContain("a point you did not take that is still held open, go to the person, with both views");
            guide.ShouldContain("write only when you expect an answer, and say so in the letter");
            guide.ShouldContain("Every occasion passes the gate (below)");
            guide.ShouldContain("When unsure, ask; when you skip by this rule, tell the person so in a few words");
            guide.ShouldContain("plan review | code review | follow-up | question");
            guide.ShouldContain("quotes each required point in a line, as fixed (how) or not taken (why)");
            guide.ShouldContain("When the follow-up gets no answer, act as `NO-RECEIPT` and `NO-REPLY` say below, " +
                "then bring the plan or the change to the person with what you know");
            guide.ShouldNotContain("for a plan, go on with it as it stands");
        }

        // The fallback reviewer's half (plan, 26.6 and 26.8): the maintainer's decision on plans, a served occasion,
        // and where a follow-up goes and how it counts.
        var fallback = Whitespace().Replace(RenderedWithFallback(Templates.Requester), " ");
        fallback.ShouldContain("a plan or a change goes to the fallback reviewer too while the gate is closed");
        fallback.ShouldContain("An occasion it served is served");
        fallback.ShouldContain("Its answer has no letter number, so a follow-up to it quotes the points it follows");
        fallback.ShouldContain("A follow-up goes to whoever the gate gives at the time");
        fallback.ShouldContain("saying that the answer it follows was given outside the mailbox");
        fallback.ShouldContain("is the same follow-up, and counts once");
        fallback.ShouldContain("Its required points start a follow-up within the same count of two");
        var reviewer = Whitespace().Replace(Rendered(Templates.Reviewer), " ");
        reviewer.ShouldContain("put all of it in the first answer, and say which commit you read");
        reviewer.ShouldContain("The verdict may say that the fixes need no second look");
        reviewer.ShouldContain("under a heading \"Found late\"");
        reviewer.ShouldContain("Suggestions may follow; they keep nothing open");
        var protocol = Whitespace().Replace(Rendered(Templates.Protocol), " ");
        protocol.ShouldContain("At most two follow-ups for a plan or a change; what is still open after them goes");
        protocol.ShouldContain("counts toward `QUIET` the same way");
    }

    /// <summary>A background command tells only its end, so a receipt that came meanwhile went unseen (plan, chapter
    /// 25): the wait runs under a monitor, the receipt is told, and an expired monitor's wait goes on.</summary>
    [Fact]
    public void TheRequestersGuide_ShouldRunTheWaitUnderAMonitor_AndTellTheReceipt()
    {
        foreach (var rendered in new[] { Rendered(Templates.Requester), RenderedWithFallback(Templates.Requester) })
        {
            // One line, as a reader takes it: the template's line breaks are no part of what it says.
            var guide = Whitespace().Replace(rendered, " ");
            guide.ShouldContain("Run it under a monitor that hands you each of its lines as it comes");
            guide.ShouldContain("the Monitor tool, `timeout_ms` 1800000");
            guide.ShouldContain("tell the person so in a few words, without being asked");
            guide.ShouldContain("does not prove that Checker is still reading");
            guide.ShouldContain("start `dotnet forge-intercom wait <request>` under a new one at once");
            guide.ShouldContain("do not start it again until its cause is gone");
            guide.ShouldContain("for the gate (above), its `sent=` time counts");
            guide.ShouldNotContain("in the background, and act on its last line");
        }
    }
}
