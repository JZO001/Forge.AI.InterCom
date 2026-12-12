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
    /// <summary>The context of the running process.</summary>
    public static ToolContext FromProcess()
    {
        var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        return new ToolContext(
            Directory.GetCurrentDirectory(),
            System.Environment.GetEnvironmentVariable,
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments),
            TimeProvider.System,
            Console.In,
            output);
    }
}
