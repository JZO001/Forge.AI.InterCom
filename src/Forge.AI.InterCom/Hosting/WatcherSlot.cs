using System.Globalization;
using System.Text;

namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// A running watcher, as its <c>watch.instance</c> file tells: the instance id, the process id and the start.
/// </summary>
internal sealed record WatcherInstance(string Id, int ProcessId, DateTimeOffset Since)
{
    public string Describe() => string.Create(CultureInfo.InvariantCulture,
        $"pid={ProcessId} instance={Id} since={Output.Time(Since)}");

    public string Format() => string.Create(CultureInfo.InvariantCulture,
        $"instance={Id} pid={ProcessId} since={Since.UtcDateTime:O}");

    public static WatcherInstance? Parse(string? text)
    {
        var fields = Fields(text);
        return fields.TryGetValue("instance", out var id) &&
            fields.TryGetValue("pid", out var pid) &&
            int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out var processId) &&
            fields.TryGetValue("since", out var since) &&
            DateTimeOffset.TryParse(since, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal,
                out var started)
            ? new WatcherInstance(id, processId, started)
            : null;
    }

    internal static Dictionary<string, string> Fields(string? text) =>
        (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(field => field.Split('=', 2))
        .Where(pair => pair.Length == 2)
        .GroupBy(pair => pair[0], StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.First()[1], StringComparer.Ordinal);
}

/// <summary>The outcome of claiming a role's watcher slot.</summary>
internal enum ClaimOutcome
{
    /// <summary>This process is the role's watcher now.</summary>
    Claimed,

    /// <summary>Another watcher runs, and was not asked to go: the watch is on, in another process's output.</summary>
    Running,

    /// <summary>The watcher asked to go did not let go in time: this one cannot start.</summary>
    Busy,
}

/// <summary>
/// One watcher per role (plan, chapter 6). The watcher holds the role's <c>watch.lock</c> with an exclusive handle,
/// which the operating system releases when the process dies, and writes its instance id to <c>watch.instance</c>.
/// <c>--replace</c> is the only way to take over: it asks the running instance, by its id, to go (<c>watch.stop</c>),
/// and waits for the lock. A watcher goes only when a stop request names its own instance; the clock and the process
/// id are diagnostics. No process is ever stopped by its id.
/// </summary>
internal sealed class WatcherSlot : IDisposable
{
    private const string LockFile = "watch.lock";
    private const string InstanceFile = "watch.instance";
    private const string StopFile = "watch.stop";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly FileLock _lock;
    private readonly string _folder;

    private WatcherSlot(FileLock heldLock, string folder, WatcherInstance instance)
    {
        _lock = heldLock;
        _folder = folder;
        Instance = instance;
    }

    public WatcherInstance Instance { get; }

    /// <summary>Claims the role's slot, or tells who holds it.</summary>
    /// <param name="folder">The role's own state folder in the mailbox.</param>
    /// <param name="replace">Ask the running watcher to go, and take its place.</param>
    /// <param name="replaceWait">How long to wait for the running watcher to go.</param>
    /// <param name="time">The clock.</param>
    /// <param name="cancellationToken">Stops the waiting.</param>
    public static async Task<(ClaimOutcome Outcome, WatcherSlot? Slot, WatcherInstance? Other)> ClaimAsync(
        string folder, bool replace, TimeSpan replaceWait, TimeProvider time, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        var lockPath = Path.Combine(folder, LockFile);
        var held = FileLock.TryAcquire(lockPath);
        if (held is null)
        {
            var running = await RunningInstanceAsync(folder, time, cancellationToken).ConfigureAwait(false);
            if (!replace || running is null)
            {
                return (running is null ? ClaimOutcome.Busy : ClaimOutcome.Running, null, running);
            }

            var request = Guid.NewGuid().ToString("N");
            WriteAtomically(Path.Combine(folder, StopFile), string.Create(CultureInfo.InvariantCulture,
                $"target={running.Id} request={request} sent={time.GetUtcNow().UtcDateTime:O}"));
            held = await FileLock.AcquireAsync(lockPath, replaceWait, time, cancellationToken).ConfigureAwait(false);
            RemoveStopRequest(folder, request);
            if (held is null)
            {
                var now = ReadInstance(folder);
                return now is not null && now.Id != running.Id
                    ? (ClaimOutcome.Running, null, now)
                    : (ClaimOutcome.Busy, null, now ?? running);
            }
        }

        var instance = new WatcherInstance(Guid.NewGuid().ToString("N"), Environment.ProcessId, time.GetUtcNow());
        WriteAtomically(Path.Combine(folder, InstanceFile), instance.Format());
        return (ClaimOutcome.Claimed, new WatcherSlot(held, folder, instance), null);
    }

    /// <summary>The role's running watcher, if any: the lock is held and the instance file names it.</summary>
    public static WatcherInstance? Running(string folder) =>
        FileLock.IsHeld(Path.Combine(folder, LockFile)) ? ReadInstance(folder) : null;

    /// <summary>Whether a stop request names this instance.</summary>
    public bool StopRequested()
    {
        var fields = WatcherInstance.Fields(ReadText(Path.Combine(_folder, StopFile)));
        return fields.TryGetValue("target", out var target) && target == Instance.Id;
    }

    public void Dispose()
    {
        // The instance file is this watcher's while it holds the lock: remove it before letting go.
        if (ReadInstance(_folder)?.Id == Instance.Id)
        {
            TryDelete(Path.Combine(_folder, InstanceFile));
        }

        _lock.Dispose();
    }

    private static async Task<WatcherInstance?> RunningInstanceAsync(string folder, TimeProvider time,
        CancellationToken cancellationToken)
    {
        // A watcher that has just taken the lock writes its instance file right after: give it a moment.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var instance = ReadInstance(folder);
            if (instance is not null)
            {
                return instance;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25), time, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    private static WatcherInstance? ReadInstance(string folder) =>
        WatcherInstance.Parse(ReadText(Path.Combine(folder, InstanceFile)));

    private static void RemoveStopRequest(string folder, string request)
    {
        var path = Path.Combine(folder, StopFile);
        var fields = WatcherInstance.Fields(ReadText(path));
        if (fields.TryGetValue("request", out var written) && written == request)
        {
            TryDelete(path);
        }
    }

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void WriteAtomically(string path, string text)
    {
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, text, Utf8NoBom);
        File.Move(temporary, path, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another process has it open this moment; a stale file names an instance that no longer runs.
        }
    }
}
