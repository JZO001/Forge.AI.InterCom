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

/// <summary>A look at a role's slot: its lock held or not, and the running instance when its file is readable.</summary>
internal sealed record SlotLook(bool Held, WatcherInstance? Instance)
{
    public static SlotLook Free { get; } = new(false, null);

    /// <summary>What the status lines say after their prefix: <c>none</c>, <c>running pid=… instance=… since=…</c>,
    /// or <c>running instance=unknown</c> for a held lock without a readable instance file.</summary>
    public string Describe()
    {
        if (!Held)
        {
            return "none";
        }

        return Instance is null ? "running instance=unknown" : $"running {Instance.Describe()}";
    }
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
/// <c>--replace</c> is the only way to take over: it asks the running instance, by its id, to go, and waits for the
/// lock. Every stop request is a file of its own, <c>watch.stop.&lt;target instance&gt;.&lt;request&gt;</c>, so a
/// replacer withdraws only its own and never another's (the reviewer, letter 76: with one shared file, a replacer
/// could delete the request another had just written). A watcher goes only when a stop request names its own instance;
/// the clock and the process id are diagnostics. No process is ever stopped by its id.
/// </summary>
internal sealed class WatcherSlot : IDisposable
{
    private const string LockFile = "watch.lock";
    private const string InstanceFile = "watch.instance";
    private const string StopPrefix = "watch.stop.";

    /// <summary>
    /// How long a held lock may be someone else's moment: the status command's look, a virus scanner or a sync client
    /// opens the file for a moment, while a running watcher holds it without a break. Only a lock still held after
    /// this is a watcher's; a killed watcher's instance file stays behind, so it alone proves nothing.
    /// </summary>
    private static readonly TimeSpan Moment = TimeSpan.FromSeconds(1);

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
    /// <param name="replaceWait">How long to wait for the running watcher to go; then one moment (1 s) more, should it
    /// have read the request just before it was withdrawn. Writing the request may take up to <paramref name="stuck"/>
    /// on top, while another handle holds the file.</param>
    /// <param name="stuck">How long a file of the slot may stay blocked before the mailbox counts as unusable.</param>
    /// <param name="time">The system's clock: every wait here is operational, not a protocol time, and is measured on
    /// its monotonic timestamp; only the times written into the slot's files are its wall time.</param>
    /// <param name="cancellationToken">Stops the waiting.</param>
    public static Task<(ClaimOutcome Outcome, WatcherSlot? Slot, WatcherInstance? Other)> ClaimAsync(
        string folder, bool replace, TimeSpan replaceWait, TimeSpan stuck, TimeProvider time,
        CancellationToken cancellationToken) =>
        ClaimAsync(folder, replace, replaceWait, stuck, time, published: null, cancellationToken);

    /// <summary>The claim above, with a test's look at the moment a replacer can first see the new id:
    /// <paramref name="published"/> is called right after the instance file is written, before the claim
    /// returns.</summary>
    internal static async Task<(ClaimOutcome Outcome, WatcherSlot? Slot, WatcherInstance? Other)> ClaimAsync(
        string folder, bool replace, TimeSpan replaceWait, TimeSpan stuck, TimeProvider time, Func<Task>? published,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        var lockPath = Path.Combine(folder, LockFile);
        var held = await FileLock.AcquireAsync(lockPath, Moment, time, cancellationToken).ConfigureAwait(false);
        if (held is null)
        {
            var running = await RunningInstanceAsync(folder, time, cancellationToken).ConfigureAwait(false);
            if (!replace)
            {
                return (running is null ? ClaimOutcome.Busy : ClaimOutcome.Running, null, running);
            }

            held = await ReplaceAsync(folder, running, replaceWait, stuck, time, cancellationToken)
                .ConfigureAwait(false);
            if (held is null)
            {
                var now = ReadInstance(folder);
                return now is not null && now.Id != running?.Id
                    ? (ClaimOutcome.Running, null, now)
                    : (ClaimOutcome.Busy, null, now ?? running);
            }
        }

        try
        {
            // A killed process's temporary files of the slot (the reviewer, letter 88): an instance file is written
            // only by the slot's holder, so any of its temporary files is a leftover now; a stop request is written
            // without the lock, so only an old one's is.
            Temporaries.RemoveLeftovers(folder, stem => stem == InstanceFile + ".");
            Temporaries.RemoveLeftovers(folder, IsStopTemporaryStem, stuck);

            // Every request left now names an instance that no longer holds the slot: a replacer killed before it
            // withdrew its own, or one still waiting for a watcher that has gone. Neither can stop anybody. They go
            // before the new id is out (the reviewer, letter 79): a request for the new id, written as soon as a
            // replacer sees it, is valid and must stay. One for an old id that comes later stops nobody either.
            foreach (var leftover in StopRequests(folder, "*"))
            {
                TryDelete(leftover);
            }

            var instance = new WatcherInstance(Guid.NewGuid().ToString("N"), Environment.ProcessId,
                time.GetUtcNow());
            await WriteAtomicallyAsync(Path.Combine(folder, InstanceFile), instance.Format(), stuck, cancellationToken)
                .ConfigureAwait(false);
            if (published is not null)
            {
                await published().ConfigureAwait(false);
            }

            return (ClaimOutcome.Claimed, new WatcherSlot(held, folder, instance), null);
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The take-over: asks the running watcher, by its instance id, to go, and waits for the lock. Without a running
    /// instance to ask, it only waits. Null when the lock did not come free in time.
    /// </summary>
    private static async Task<FileLock?> ReplaceAsync(string folder, WatcherInstance? running, TimeSpan replaceWait,
        TimeSpan stuck, TimeProvider time, CancellationToken cancellationToken)
    {
        var lockPath = Path.Combine(folder, LockFile);
        string? stopFile = null;
        if (running is not null)
        {
            var request = Guid.NewGuid().ToString("N");
            stopFile = StopFile(folder, running.Id, request);
            await WriteAtomicallyAsync(stopFile, string.Create(CultureInfo.InvariantCulture,
                    $"target={running.Id} request={request} sent={time.GetUtcNow().UtcDateTime:O}"), stuck,
                cancellationToken).ConfigureAwait(false);
        }

        FileLock? held;
        try
        {
            held = await FileLock.AcquireAsync(lockPath, replaceWait, time, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Taken back whatever happens, a cancellation too: a request left behind would stop the running watcher
            // with nobody to take its place.
            if (stopFile is not null)
            {
                TryDelete(stopFile);
            }
        }

        if (stopFile is not null)
        {
            // The running watcher may have read the request just before it was taken back: let it go first.
            held ??= await FileLock.AcquireAsync(lockPath, Moment, time, cancellationToken).ConfigureAwait(false);
        }

        return held;
    }

    /// <summary>
    /// One look at a role's slot (plan, 22.3): whether its lock is held, and the instance file's description when it
    /// can be read. The lock is the proof, the instance file only a description: a held lock without a readable
    /// instance file (the moment a watcher starts, or a damaged file) is still a running watcher. "Held" is what
    /// <see cref="FileLock.IsHeld"/> sees: the file could not be opened for reading with full sharing, which a
    /// watcher's exclusive handle and another I/O error on that file look alike in. Nothing is created or written.
    /// </summary>
    public static SlotLook Probe(string folder) =>
        FileLock.IsHeld(Path.Combine(folder, LockFile)) ? new SlotLook(true, ReadInstance(folder)) : SlotLook.Free;

    /// <summary>Whether a stop request names this instance.</summary>
    public bool StopRequested() => StopRequests(_folder, Instance.Id).Any();

    /// <summary>The stop requests for the given target instance (or <c>*</c> for any), the ones being written left
    /// out.</summary>
    private static IEnumerable<string> StopRequests(string folder, string target) =>
        Directory.EnumerateFiles(folder, $"{StopPrefix}{target}.*")
            .Where(file => !file.EndsWith(".tmp", StringComparison.Ordinal));

    /// <summary>Whether a temporary file's stem (<see cref="Temporaries"/>) is a stop request's:
    /// <c>watch.stop.&lt;target id&gt;.&lt;request id&gt;.</c>, both ids of the tool's own shape (the reviewer, letter
    /// 91).</summary>
    private static bool IsStopTemporaryStem(string stem)
    {
        if (!stem.StartsWith(StopPrefix, StringComparison.Ordinal) || !stem.EndsWith('.'))
        {
            return false;
        }

        var ids = stem[StopPrefix.Length..^1].Split('.');
        return ids.Length == 2 && ids.All(id => Guid.TryParseExact(id, "N", out _));
    }

    private static string StopFile(string folder, string target, string request) =>
        Path.Combine(folder, $"{StopPrefix}{target}.{request}");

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

    /// <summary>A small file's text, read without blocking its writer; null when it is not there or not readable
    /// now.</summary>
    private static string? ReadText(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes a file whole: a temporary name, then a replacing rename, tried again while a reader has the
    /// file open. The temporary file never stays behind.</summary>
    private static async Task WriteAtomicallyAsync(string path, string text, TimeSpan stuck,
        CancellationToken cancellationToken)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, Temporaries.Name(Path.GetFileName(path) + "."));
        var moved = false;
        try
        {
            await File.WriteAllTextAsync(temporary, text, Utf8NoBom, cancellationToken).ConfigureAwait(false);
            await FileRetry.RunAsync(() => File.Move(temporary, path, overwrite: true), stuck,
                $"{path} could not be replaced", cancellationToken).ConfigureAwait(false);
            moved = true;
        }
        finally
        {
            if (!moved)
            {
                TryDelete(temporary);
            }
        }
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
