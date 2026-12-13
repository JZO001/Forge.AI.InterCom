namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// An exclusive lock on a file, held by an open handle that shares nothing. The operating system releases it when the
/// process dies, so a crash never leaves a lock behind; the file itself may stay.
/// </summary>
internal sealed class FileLock : IDisposable
{
    private readonly FileStream _stream;

    private FileLock(FileStream stream, string path)
    {
        _stream = stream;
        Path = path;
    }

    public string Path { get; }

    /// <summary>
    /// Takes the lock if it is free; null when another handle holds it. A denied access (a read-only file, a missing
    /// permission) and a missing folder are not a held lock: they are thrown, so the mailbox shows as unusable, not
    /// as taken.
    /// </summary>
    public static FileLock? TryAcquire(string path)
    {
        try
        {
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new FileLock(stream, path);
        }
        catch (IOException exception) when (exception is not (DirectoryNotFoundException or DriveNotFoundException
                                                or FileNotFoundException or PathTooLongException))
        {
            return null;
        }
    }

    /// <summary>Takes the lock, trying again every few milliseconds until the timeout, measured on the monotonic clock
    /// (a correction of the system's clock neither shortens nor lengthens it).</summary>
    public static async Task<FileLock?> AcquireAsync(
        string path, TimeSpan timeout, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(time);
        var started = time.GetTimestamp();
        while (true)
        {
            var held = TryAcquire(path);
            if (held is not null)
            {
                return held;
            }

            if (time.GetElapsedTime(started) >= timeout)
            {
                return null;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(15), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether another handle holds the lock now: a moment's look, the answer may change at once. The look itself
    /// opens the file for a moment, so a lock taker must try again for a moment before it trusts a held lock.
    /// </summary>
    public static bool IsHeld(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A watcher's exclusive handle, or a file that cannot be opened for another reason (an I/O error, a
            // denied access): the look cannot tell them apart, and says so as "held" (plan, 22.3).
            return true;
        }
    }

    public void Dispose() => _stream.Dispose();
}
