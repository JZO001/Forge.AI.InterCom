using System.Globalization;
using System.Text;
using Forge.AI.InterCom.Cli;
using Forge.AI.InterCom.Hosting;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Tests;

/// <summary>A unique temporary folder, removed at the end. No test touches the real Documents folder.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "forge-intercom-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string CreateFolder(params string[] parts)
    {
        var folder = Combine(parts);
        Directory.CreateDirectory(folder);
        return folder;
    }

    public string WriteFile(string relative, string content)
    {
        var file = Combine(relative.Split('/'));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return file;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A watcher of a test may still hold a file for a moment; the folder is under the temp folder.
        }
    }
}

/// <summary>
/// A clock that stands still unless a test moves it, read safely from the tool's thread. "Now" and the monotonic
/// timestamp are manual: delays still run by the system's timers, so the tool polls as usual, and every protocol
/// decision and every measured wait follows the test's clock.
/// </summary>
internal sealed class ManualClock : TimeProvider
{
    private long _ticks;
    private long _elapsed;

    public ManualClock(DateTimeOffset now) => _ticks = now.UtcTicks;

    /// <summary>The wall clock. Moving it forward is time passing, so the monotonic clock moves with it; moving it back
    /// is not, so that clock stays.</summary>
    public DateTimeOffset Now
    {
        get => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        set
        {
            var before = Interlocked.Exchange(ref _ticks, value.UtcTicks);
            if (value.UtcTicks > before)
            {
                Interlocked.Add(ref _elapsed, value.UtcTicks - before);
            }
        }
    }

    /// <summary>A correction of the operating system's clock: the wall clock jumps, and no time passes.</summary>
    public void Correct(TimeSpan jump) => Interlocked.Add(ref _ticks, jump.Ticks);

    public override DateTimeOffset GetUtcNow() => Now;

    public override long GetTimestamp() => Interlocked.Read(ref _elapsed);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
}

/// <summary>Builds letters in memory for the pure protocol tests.</summary>
internal static class Letters
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    public static DateTimeOffset At(double minutes) => T0 + TimeSpan.FromMinutes(minutes);

    public static Letter Request(int number, DateTimeOffset sent) =>
        Make(number, "requester", "reviewer", LetterHeader.ForRequest(sent));

    public static Letter Receipt(int number, Letter request, DateTimeOffset sent) =>
        Make(number, "reviewer", "requester", LetterHeader.ForReceipt(request.Name, sent));

    public static Letter Progress(int number, Letter request, int progress, DateTimeOffset sent) =>
        Make(number, "reviewer", "requester", LetterHeader.ForProgress(request.Name, progress, sent));

    public static Letter Reply(int number, Letter request, DateTimeOffset sent) =>
        Make(number, "reviewer", "requester", LetterHeader.ForReply(request.Name, sent));

    public static Letter Unmarked(int number) =>
        new(new LetterName(number, "reviewer", "requester"), null, $"{number:00}_reviewer_to_requester.md");

    private static Letter Make(int number, string from, string to, LetterHeader header)
    {
        var name = new LetterName(number, from, to);
        return new Letter(name, header, name.FileName);
    }
}

/// <summary>Runs the tool in this process against a temporary mailbox, with its own environment and output.</summary>
internal sealed class ToolRunner
{
    private readonly Dictionary<string, string?> _environment = new(StringComparer.Ordinal);

    public ToolRunner(string startDirectory, string documentsFolder, TimeProvider? time = null)
    {
        StartDirectory = startDirectory;
        DocumentsFolder = documentsFolder;
        Time = time ?? TimeProvider.System;
    }

    public string StartDirectory { get; set; }

    public string DocumentsFolder { get; }

    public TimeProvider Time { get; }

    public string Input { get; set; } = string.Empty;

    /// <summary>Called when a letter's body is on disk, before its stamp (plan, chapter 17.6).</summary>
    public Action? AfterBodyWritten { get; set; }

    /// <summary>Called right before init changes a file, with its relative path (plan, chapter 18.6).</summary>
    public Action<string>? BeforeInitChange { get; set; }

    public ToolRunner With(string name, string? value)
    {
        _environment[name] = value;
        return this;
    }

    public Task<(int ExitCode, IReadOnlyList<string> Lines)> RunAsync(
        string arguments, CancellationToken cancellationToken = default) =>
        RunArgsAsync(Split(arguments), cancellationToken);

    /// <summary>Runs a command whose arguments may hold spaces, e.g. a receipt text.</summary>
    public async Task<(int ExitCode, IReadOnlyList<string> Lines)> RunArgsAsync(
        string[] arguments, CancellationToken cancellationToken = default)
    {
        var output = new SynchronizedLines();
        var context = new ToolContext(StartDirectory, name => _environment.GetValueOrDefault(name),
            DocumentsFolder, Time, new StringReader(Input), output)
        {
            AfterBodyWritten = AfterBodyWritten,
            BeforeInitChange = BeforeInitChange,
        };
        var code = await CommandLine.RunAsync(arguments, context, cancellationToken);
        return (code, output.Lines);
    }

    /// <summary>Starts a long-running command and gives its output as it grows.</summary>
    public (Task<int> Run, SynchronizedLines Output) Start(string arguments, CancellationToken cancellationToken) =>
        StartArgs(Split(arguments), cancellationToken);

    /// <summary>Starts a long-running command whose arguments may hold spaces.</summary>
    public (Task<int> Run, SynchronizedLines Output) StartArgs(string[] arguments,
        CancellationToken cancellationToken)
    {
        var output = new SynchronizedLines();
        var context = new ToolContext(StartDirectory, name => _environment.GetValueOrDefault(name),
            DocumentsFolder, Time, new StringReader(Input), output)
        {
            AfterBodyWritten = AfterBodyWritten,
            BeforeInitChange = BeforeInitChange,
        };
        var run = Task.Run(() => CommandLine.RunAsync(arguments, context, cancellationToken), cancellationToken);
        return (run, output);
    }

    private static string[] Split(string arguments) =>
        arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>A writer that collects whole lines, readable from another thread while the tool writes.</summary>
internal sealed class SynchronizedLines : TextWriter
{
    private readonly object _gate = new();
    private readonly StringBuilder _buffer = new();

    public override Encoding Encoding => Encoding.UTF8;

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
            {
                return _buffer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.TrimEnd('\r')).ToList();
            }
        }
    }

    public override void Write(char value)
    {
        lock (_gate)
        {
            _buffer.Append(value);
        }
    }

    public override void Write(string? value)
    {
        lock (_gate)
        {
            _buffer.Append(value);
        }
    }

    /// <summary>Waits until a line starts with the prefix; fails the test after the timeout.</summary>
    public async Task<string> WaitForAsync(string prefix, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var line = Lines.FirstOrDefault(candidate => candidate.StartsWith(prefix, StringComparison.Ordinal));
            if (line is not null)
            {
                return line;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException(
            $"No line starting with '{prefix}' in {timeout}. Lines:\n{string.Join('\n', Lines)}");
    }
}

/// <summary>Writes letters into a real mailbox folder, as the reviewer's side would publish them.</summary>
internal static class MailboxFiles
{
    public static string Publish(string mailbox, int number, string from, string to, LetterHeader? header,
        string body = "# A letter\n")
    {
        var name = new LetterName(number, from, to).FileName;
        Directory.CreateDirectory(mailbox);
        var path = Path.Combine(mailbox, name);
        File.WriteAllText(path, (header is null ? string.Empty : header.Format() + "\n\n") + body);
        return name;
    }

    public static string Stamp(DateTimeOffset moment) =>
        moment.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}

/// <summary>A theory that runs on Windows alone, and shows as skipped elsewhere rather than passing silently: for a
/// test of a Windows script (plan, 27.6).</summary>
[System.AttributeUsage(System.AttributeTargets.Method)]
internal sealed class WindowsOnlyTheoryAttribute : TheoryAttribute
{
    public WindowsOnlyTheoryAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Windows only: the script runs under Windows PowerShell.";
        }
    }
}
