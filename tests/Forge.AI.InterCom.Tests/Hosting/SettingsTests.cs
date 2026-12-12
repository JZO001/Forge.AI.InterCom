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
        settings.Times.ReplyTime.ShouldBe(TimeSpan.FromMinutes(20));
        settings.Times.ProgressLead.ShouldBe(TimeSpan.FromMinutes(1));
        settings.Poll.ShouldBe(TimeSpan.FromSeconds(1));
        settings.Settle.ShouldBe(TimeSpan.FromSeconds(3));
        settings.Replace.ShouldBe(TimeSpan.FromSeconds(10));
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
    [InlineData("FORGE_INTERCOM_REQUESTER_ID", "Claude")]
    [InlineData("FORGE_INTERCOM_REQUESTER_ID", "a_b")]
    [InlineData("FORGE_INTERCOM_REQUESTER_ID", "reviewer")]
    [InlineData("FORGE_INTERCOM_RECEIPT_SECONDS", "0")]
    [InlineData("FORGE_INTERCOM_REPLY_MINUTES", "0,5")]
    [InlineData("FORGE_INTERCOM_PROGRESS_LEAD_SECONDS", "1200")]
    public void AnInvalidValue_ShouldBeAWrongCall(string name, string value)
    {
        var exception = Should.Throw<InterComException>(() =>
            Settings.Load(null, Environment(new() { [name] = value })));

        exception.ExitCode.ShouldBe(ExitCodes.WrongCall);
    }

    [Fact]
    public void InvalidJson_ShouldBeAWrongCall()
    {
        var file = _temp.WriteFile("forge-intercom.json", "{ not json");

        Should.Throw<InterComException>(() => Settings.Load(file, Environment([]))).Message.ShouldContain("JSON");
    }
}
