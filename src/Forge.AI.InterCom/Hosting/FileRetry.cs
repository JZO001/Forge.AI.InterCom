namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// A file operation that another handle can block for a moment: a reader of the file, the status command's look, a
/// virus scanner or a sync client. Measured on Windows: a reader blocks a replacing rename even when it shares
/// deletion, and the rename fails with a denied access, not a sharing violation. So the operation is tried again for at
/// most <c>stuckSeconds</c>, measured on the system's monotonic clock (an operational bound, not a protocol time, so a
/// correction of the clock neither shortens nor lengthens it), and then the mailbox counts as unusable.
/// </summary>
internal static class FileRetry
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(15);

    /// <param name="action">The operation; it may run more than once.</param>
    /// <param name="stuck">How long to try.</param>
    /// <param name="failure">What could not be done, for the error line, e.g. "path could not be written".</param>
    /// <param name="cancellationToken">Stops the trying.</param>
    public static async Task RunAsync(Action action, TimeSpan stuck, string failure,
        CancellationToken cancellationToken)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (true)
        {
            try
            {
                action();
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (TimeProvider.System.GetElapsedTime(started) >= stuck)
                {
                    throw InterComException.Unusable("MAILBOX-ERROR",
                        $"{failure} for {Output.Seconds(stuck.TotalSeconds)} s: {exception.Message}", exception);
                }
            }

            await Task.Delay(Interval, cancellationToken).ConfigureAwait(false);
        }
    }
}
