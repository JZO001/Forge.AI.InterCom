using System.Globalization;
using System.Text.RegularExpressions;

namespace Forge.AI.InterCom.Protocol;

/// <summary>
/// A letter's file name, <c>NN_&lt;from&gt;_to_&lt;to&gt;.md</c>: NN is its number in the mailbox (two digits up to 99,
/// then as many as it takes, without a superfluous leading zero, so one number has one spelling), from and to are the
/// participants' ids.
/// </summary>
internal sealed partial record LetterName(int Number, string From, string To)
{
    /// <summary>The highest number a file name may carry: nine digits always fit an <see cref="int"/>.</summary>
    public const int MaxNumber = 999_999_999;

    /// <summary>The name of the file, the number padded to two digits.</summary>
    public string FileName => string.Create(CultureInfo.InvariantCulture, $"{Number:00}_{From}_to_{To}.md");

    /// <summary>Reads a file name; null when the file is not a letter (the mailbox README, a temporary file).</summary>
    public static LetterName? Parse(string fileName)
    {
        var match = Pattern().Match(fileName);
        if (!match.Success)
        {
            return null;
        }

        var number = int.Parse(match.Groups["number"].Value, NumberStyles.None, CultureInfo.InvariantCulture);
        return new LetterName(number, match.Groups["from"].Value, match.Groups["to"].Value);
    }

    public override string ToString() => FileName;

    [GeneratedRegex(
        "^(?<number>0[1-9]|[1-9][0-9]{1,8})_(?<from>" + ParticipantId.Pattern + ")_to_(?<to>" +
        ParticipantId.Pattern + @")\.md\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
