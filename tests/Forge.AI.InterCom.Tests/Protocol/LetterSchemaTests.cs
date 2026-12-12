using System.Globalization;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Tests.Protocol;

public class LetterSchemaTests
{
    [Theory]
    [InlineData("01_claude_to_aurora.md", 1, "claude", "aurora")]
    [InlineData("100_requester_to_reviewer.md", 100, "requester", "reviewer")]
    [InlineData("07_code-bot_to_r2.md", 7, "code-bot", "r2")]
    public void LetterName_Parse_ShouldReadNumberAndParticipants(string fileName, int number, string from, string to)
    {
        var name = LetterName.Parse(fileName);

        name.ShouldBe(new LetterName(number, from, to));
        name!.FileName.ShouldBe(fileName);
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("1_claude_to_aurora.md")]
    [InlineData("01_Claude_to_aurora.md")]
    [InlineData("01_claude_aurora.md")]
    [InlineData("01_claude_to_aurora.txt")]
    [InlineData("01_cla_ude_to_aurora.md")]
    [InlineData("1234567890_claude_to_aurora.md")]
    [InlineData("00_claude_to_aurora.md")]
    [InlineData("001_claude_to_aurora.md")]
    [InlineData("0100_claude_to_aurora.md")]
    public void LetterName_Parse_WhenTheFileIsNotALetter_ShouldGiveNull(string fileName) =>
        LetterName.Parse(fileName).ShouldBeNull();

    [Fact]
    public void LetterName_FileName_ShouldPadToTwoDigitsAndGrowBeyond()
    {
        new LetterName(9, "a", "b").FileName.ShouldBe("09_a_to_b.md");
        new LetterName(100, "a", "b").FileName.ShouldBe("100_a_to_b.md");
    }

    [Fact]
    public void LetterHeader_ShouldFormatAndParseEveryKind()
    {
        var request = new LetterName(1, "claude", "aurora");
        var sent = new DateTimeOffset(2026, 12, 12, 10, 0, 24, TimeSpan.Zero).AddTicks(4_076_526);
        var headers = new[]
        {
            LetterHeader.ForRequest(sent),
            LetterHeader.ForReceipt(request, sent),
            LetterHeader.ForProgress(request, 3, sent),
            LetterHeader.ForReply(request, sent),
        };

        headers.Select(header => header.Format()).ShouldBe(
        [
            "<!-- forge-intercom: request sent=2026-12-12T10:00:24.4076526Z -->",
            "<!-- forge-intercom: receipt 01_claude_to_aurora.md sent=2026-12-12T10:00:24.4076526Z -->",
            "<!-- forge-intercom: progress:3 01_claude_to_aurora.md sent=2026-12-12T10:00:24.4076526Z -->",
            "<!-- forge-intercom: reply 01_claude_to_aurora.md sent=2026-12-12T10:00:24.4076526Z -->",
        ]);
        headers.Select(header => LetterHeader.Parse(header.Format())).ShouldBe(headers);
    }

    [Fact]
    public void LetterHeader_ShouldKeepUtcFromAnotherOffset()
    {
        var local = new DateTimeOffset(2026, 12, 12, 11, 0, 0, TimeSpan.FromHours(1));

        LetterHeader.ForRequest(local).Format()
            .ShouldBe("<!-- forge-intercom: request sent=2026-12-12T10:00:00.0000000Z -->");
    }

    [Fact]
    public void LetterHeader_ShouldNotDependOnTheCurrentCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("hu-HU");
            var header = LetterHeader.ForReceipt(new LetterName(1, "a", "b"), Letters.T0.AddTicks(5));

            var text = header.Format();

            text.ShouldBe("<!-- forge-intercom: receipt 01_a_to_b.md sent=2026-12-12T10:00:00.0000005Z -->");
            LetterHeader.Parse(text).ShouldBe(header);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData("\uFEFF<!-- forge-intercom: request sent=2026-12-12T10:00:00.0000000Z -->")]
    [InlineData("<!-- forge-intercom: request sent=2026-12-12T10:00:00.0000000Z -->\r")]
    [InlineData("  <!--   forge-intercom:  request   sent=2026-12-12T10:00:00.0000000Z   -->  ")]
    public void LetterHeader_Parse_ShouldTolerateBomCarriageReturnAndSpaces(string line) =>
        LetterHeader.Parse(line).ShouldBe(LetterHeader.ForRequest(Letters.T0));

    [Theory]
    [InlineData(null)]
    [InlineData("# A heading")]
    [InlineData("<!-- In-Reply-To: 01_claude_to_aurora.md -->")]
    [InlineData("<!-- forge-intercom: request 01_a_to_b.md sent=2026-12-12T10:00:00.0000000Z -->")]
    [InlineData("<!-- forge-intercom: receipt sent=2026-12-12T10:00:00.0000000Z -->")]
    [InlineData("<!-- forge-intercom: progress:0 01_a_to_b.md sent=2026-12-12T10:00:00.0000000Z -->")]
    [InlineData("<!-- forge-intercom: progress 01_a_to_b.md sent=2026-12-12T10:00:00.0000000Z -->")]
    [InlineData("<!-- forge-intercom: reply 01_a_to_b.md -->")]
    [InlineData("<!-- forge-intercom: reply 01_a_to_b.md sent=2026-12-12 10:00 -->")]
    [InlineData("<!-- forge-intercom: reply 01_A_to_b.md sent=2026-12-12T10:00:00.0000000Z -->")]
    [InlineData("<!-- forge-intercom: answer 01_a_to_b.md sent=2026-12-12T10:00:00.0000000Z -->")]
    public void LetterHeader_Parse_WhenMalformed_ShouldGiveNull(string? line) =>
        LetterHeader.Parse(line).ShouldBeNull();
}
