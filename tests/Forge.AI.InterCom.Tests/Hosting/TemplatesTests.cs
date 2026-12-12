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
        foreach (Match match in CommandInText().Matches(Rendered(name)))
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
        foreach (Match span in Backticked().Matches(Rendered(name)))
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

    [GeneratedRegex(@"^[A-Z][A-Z]+(-[A-Z]+)*$")]
    private static partial Regex Prefix();

    [GeneratedRegex(@"""([A-Z][A-Z]+(?:-[A-Z]+)*)[ "":]")]
    private static partial Regex SourcePrefix();
}
