using System.Globalization;

namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// The output contract (plan, chapter 6): one event per line, written at once, with a fixed upper-case prefix, so a
/// CLI's monitor can follow it line by line.
/// </summary>
internal static class Output
{
    /// <summary>A moment as people and scripts read it in the output: UTC, to the second.</summary>
    public static string Time(DateTimeOffset moment) =>
        moment.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>A number of seconds as the output writes it: invariant, at most one decimal.</summary>
    public static string Seconds(double seconds) => seconds.ToString("0.#", CultureInfo.InvariantCulture);

    public static void Line(TextWriter writer, string line)
    {
        writer.WriteLine(line);
        writer.Flush();
    }
}
