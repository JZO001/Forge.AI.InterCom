using System.Globalization;
using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Tests.Hosting;

public sealed class SettingsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static Func<string, string?> Environment(Dictionary<string, string?> values) =>
        name => values.GetValueOrDefault(name);

    [Fact]
    public void WithoutAFile_ShouldUseTheDefaults()
    {
        var settings = Settings.Load(null, Environment([]));

        settings.Requester.ShouldBe(new Participant("requester", "Requester"));
        settings.Reviewer.ShouldBe(new Participant("reviewer", "Reviewer"));
        settings.Times.ReceiptWindow.ShouldBe(TimeSpan.FromMinutes(2));
        settings.Times.ReplyTime.ShouldBe(TimeSpan.FromMinutes(10));
        settings.Times.ProgressLead.ShouldBe(TimeSpan.FromMinutes(1));
        settings.Poll.ShouldBe(TimeSpan.FromSeconds(1));
        settings.Settle.ShouldBe(TimeSpan.FromSeconds(3));
        settings.Replace.ShouldBe(TimeSpan.FromSeconds(10));
        settings.ProgressLimit.ShouldBe(6);
    }

    [Fact]
    public void TheProgressLimit_ShouldComeFromTheFileOrTheEnvironment()
    {
        var file = _temp.WriteFile("forge-intercom.json", """{ "progressLimit": 5 }""");

        Settings.Load(file, Environment([])).ProgressLimit.ShouldBe(5);
        Settings.Load(file, Environment(new() { ["FORGE_INTERCOM_PROGRESS_LIMIT"] = "0" })).ProgressLimit.ShouldBe(0);
    }

    [Fact]
    public void TheFile_ShouldSetTheValuesItNames()
    {
        var file = _temp.WriteFile("forge-intercom.json", """
            {
              // comments and trailing commas are fine
              "requester": { "id": "alpha", "name": "Alpha" },
              "reviewer": { "id": "beta" },
              "replyMinutes": 15,
            }
            """);

        var settings = Settings.Load(file, Environment([]));

        settings.Requester.ShouldBe(new Participant("alpha", "Alpha"));
        settings.Reviewer.ShouldBe(new Participant("beta", "Reviewer"));
        settings.ReplyMinutes.ShouldBe(15);
        settings.ReceiptSeconds.ShouldBe(120);
    }

    [Fact]
    public void TheEnvironment_ShouldOverrideTheFileWithInvariantNumbers()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("hu-HU");
            var file = _temp.WriteFile("forge-intercom.json", """{ "replyMinutes": 15 }""");

            var settings = Settings.Load(file, Environment(new()
            {
                ["FORGE_INTERCOM_REPLY_MINUTES"] = "0.05",
                ["FORGE_INTERCOM_PROGRESS_LEAD_SECONDS"] = "0.5",
                ["FORGE_INTERCOM_REVIEWER_ID"] = "gamma",
            }));

            settings.Times.ReplyTime.ShouldBe(TimeSpan.FromSeconds(3));
            settings.Reviewer.Id.ShouldBe("gamma");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData("FORGE_INTERCOM_REQUESTER_ID", "Alpha")]
    [InlineData("FORGE_INTERCOM_REQUESTER_ID", "a_b")]
    [InlineData("FORGE_INTERCOM_REQUESTER_ID", "reviewer")]
    [InlineData("FORGE_INTERCOM_RECEIPT_SECONDS", "0")]
    [InlineData("FORGE_INTERCOM_REPLY_MINUTES", "0,5")]
    [InlineData("FORGE_INTERCOM_PROGRESS_LEAD_SECONDS", "1200")]
    [InlineData("FORGE_INTERCOM_RECEIPT_SECONDS", "NaN")]
    [InlineData("FORGE_INTERCOM_REPLY_MINUTES", "NaN")]
    [InlineData("FORGE_INTERCOM_REPLY_MINUTES", "Infinity")]
    [InlineData("FORGE_INTERCOM_REPLY_MINUTES", "1e300")]
    [InlineData("FORGE_INTERCOM_STUCK_SECONDS", "-Infinity")]
    [InlineData("FORGE_INTERCOM_SETTLE_SECONDS", "NaN")]
    [InlineData("FORGE_INTERCOM_REPLACE_SECONDS", "1e400")]
    [InlineData("FORGE_INTERCOM_POLL_MILLISECONDS", "1e300")]
    [InlineData("FORGE_INTERCOM_POLL_MILLISECONDS", "1.5")]
    [InlineData("FORGE_INTERCOM_REPLACE_SECONDS", "1")]
    [InlineData("FORGE_INTERCOM_PROGRESS_LIMIT", "-1")]
    [InlineData("FORGE_INTERCOM_PROGRESS_LIMIT", "1001")]
    [InlineData("FORGE_INTERCOM_PROGRESS_LIMIT", "2.5")]
    public void AnInvalidValue_ShouldBeAWrongCall(string name, string value)
    {
        var exception = Should.Throw<InterComException>(() =>
            Settings.Load(null, Environment(new() { [name] = value })));

        exception.ExitCode.ShouldBe(ExitCodes.WrongCall);
    }

    [Fact]
    public void AReplaceOfTwoPolls_ShouldBeEnough()
    {
        var settings = Settings.Load(null, Environment(new()
        {
            ["FORGE_INTERCOM_REPLACE_SECONDS"] = "2",
            ["FORGE_INTERCOM_POLL_MILLISECONDS"] = "1000",
        }));

        settings.Replace.ShouldBe(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void AMisspeltKey_ShouldBeAWrongCall()
    {
        // Ignored, it would leave the setting at its default without a word.
        var file = _temp.WriteFile("forge-intercom.json", """{ "recieptSeconds": 5 }""");

        Should.Throw<InterComException>(() => Settings.Load(file, Environment([]))).Message
            .ShouldContain("recieptSeconds");
    }

    [Fact]
    public void ANonFiniteNumberInTheFile_ShouldBeAWrongCall()
    {
        var file = _temp.WriteFile("forge-intercom.json", """{ "stuckSeconds": 1e400 }""");

        Should.Throw<InterComException>(() => Settings.Load(file, Environment([]))).ExitCode
            .ShouldBe(ExitCodes.WrongCall);
    }

    [Fact]
    public void InvalidJson_ShouldBeAWrongCall()
    {
        var file = _temp.WriteFile("forge-intercom.json", "{ not json");

        Should.Throw<InterComException>(() => Settings.Load(file, Environment([]))).Message.ShouldContain("JSON");
    }

    [Fact]
    public void TheFallbackReviewer_ShouldComeFromTheFileAlone_Trimmed()
    {
        Settings.Load(null, Environment([])).FallbackReviewer.ShouldBe("");
        var file = _temp.WriteFile("forge-intercom.json", """{ "fallbackReviewer": "  a helper agent  " }""");
        var environment = Environment(new() { ["FORGE_INTERCOM_FALLBACK_REVIEWER"] = "another one" });

        Settings.Load(file, environment).FallbackReviewer.ShouldBe("a helper agent");
        Settings.Load(null, environment).FallbackReviewer.ShouldBe("");
    }

    [Fact]
    public void AFallbackReviewerOfWhitespaceOnly_ShouldMeanNone()
    {
        var file = _temp.WriteFile("forge-intercom.json", """{ "fallbackReviewer": " \t " }""");

        Settings.Load(file, Environment([])).FallbackReviewer.ShouldBe("");
    }

    [Fact]
    public void AFallbackReviewerPaddedWithSpacesAndTabs_ShouldBeTrimmed()
    {
        var file = _temp.WriteFile("forge-intercom.json", """{ "fallbackReviewer": " \t a helper\t " }""");

        Settings.Load(file, Environment([])).FallbackReviewer.ShouldBe("a helper");
    }

    public static TheoryData<string> WrongFallbackReviewers =>
    [
        "a\rb", "a\nb", "a\u0085b", "a\u2028b", "a\u2029b", "a\tb", "a {{b", "a }} b",
        // A line break at either end, or alone, which a trim would hide (the reviewer, letter 130).
        "helper\n", "\nhelper", "\r\n", "\u2028helper", "helper\u0085", " helper\u2029 ",
        new string('x', Settings.MaxFallbackReviewerLength + 1),
    ];

    [Theory]
    [MemberData(nameof(WrongFallbackReviewers))]
    public void AFallbackReviewerThatCannotStandOnOneMarkdownLine_ShouldBeAWrongSettingsFile(string value)
    {
        var file = _temp.WriteFile("forge-intercom.json",
            new System.Text.Json.Nodes.JsonObject { ["fallbackReviewer"] = value }.ToJsonString());

        var exception = Should.Throw<InterComException>(() => Settings.Load(file, Environment([])));

        exception.ExitCode.ShouldBe(ExitCodes.WrongCall);
        exception.Message.ShouldContain("fallbackReviewer");
    }

    [Fact]
    public void AFallbackReviewerOfTheLongestLength_ShouldBeAccepted()
    {
        var value = new string('x', Settings.MaxFallbackReviewerLength);
        var file = _temp.WriteFile("forge-intercom.json",
            new System.Text.Json.Nodes.JsonObject { ["fallbackReviewer"] = value }.ToJsonString());

        Settings.Load(file, Environment([])).FallbackReviewer.ShouldBe(value);
    }
}
