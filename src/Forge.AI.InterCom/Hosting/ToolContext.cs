using System.Text;

namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// What the tool takes from its process: the folder it starts in, the environment, the user's Documents folder, the
/// clock and the standard streams. The tests give their own, so no test touches the real Documents folder.
/// </summary>
internal sealed record ToolContext(
    string StartDirectory,
    Func<string, string?> Environment,
    string DocumentsFolder,
    TimeProvider Time,
    TextReader In,
    TextWriter Out)
{
    /// <summary>A test's look at the moment a letter's body is on disk, before its stamp is taken (plan, chapter
    /// 17.6).</summary>
    internal Action? AfterBodyWritten { get; init; }

    /// <summary>A test's look at the moment right before <c>init</c> changes or deletes a file, after it decided what
    /// to do with it (plan, chapter 18.6); the relative path is given.</summary>
    internal Action<string>? BeforeInitChange { get; init; }

    /// <summary>
    /// The context of the running process. Both standard streams are UTF-8, whatever the console's code page: a draft
    /// piped in from a shell must arrive with its accents (measured: the console's own reader garbled them).
    /// </summary>
    public static ToolContext FromProcess()
    {
        var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        return new ToolContext(
            Directory.GetCurrentDirectory(),
            System.Environment.GetEnvironmentVariable,
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments),
            TimeProvider.System,
            new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                detectEncodingFromByteOrderMarks: true),
            output);
    }
}
