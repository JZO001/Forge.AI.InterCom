using System.Text.RegularExpressions;

namespace Forge.AI.InterCom.Protocol;

/// <summary>
/// A participant's id in the file names: lower-case ASCII letters, digits and hyphens, starting with a letter. No
/// underscore, so <c>NN_from_to_to.md</c> always splits one way.
/// </summary>
internal static partial class ParticipantId
{
    /// <summary>The id's pattern, without anchors, for use inside other patterns.</summary>
    public const string Pattern = "[a-z][a-z0-9-]{0,31}";

    public static bool IsValid(string? id) => id is not null && Anchored().IsMatch(id);

    // \z, not $: $ also matches before a final line break, so "checker\n" would pass.
    [GeneratedRegex("^" + Pattern + @"\z", RegexOptions.CultureInvariant)]
    private static partial Regex Anchored();
}
