namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// The names of the tool's temporary files: a stem and a fresh id, <c>&lt;stem&gt;&lt;32 hex digits&gt;.tmp</c>, such
/// as <c>publish-&lt;id&gt;.tmp</c> or <c>watch.instance.&lt;id&gt;.tmp</c>. Only a file of exactly this shape, with a
/// stem its writer uses, in the folder it writes to, is ever removed as a leftover: the mailbox may sit in a synced
/// folder, where a sync client or an editor keeps temporary files of its own (the reviewer, letter 88).
/// </summary>
internal static class Temporaries
{
    private const string Extension = ".tmp";
    private const int IdLength = 32;

    /// <summary>A new temporary file's name: the stem, a fresh id, <c>.tmp</c>.</summary>
    public static string Name(string stem) => $"{stem}{Guid.NewGuid():N}{Extension}";

    /// <summary>The stem of a name of the shape above; null for any other name.</summary>
    public static string? StemOf(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        if (!fileName.EndsWith(Extension, StringComparison.Ordinal) || fileName.Length < IdLength + Extension.Length)
        {
            return null;
        }

        var id = fileName.Length - Extension.Length - IdLength;
        return Guid.TryParseExact(fileName.AsSpan(id, IdLength), "N", out _) ? fileName[..id] : null;
    }

    /// <summary>
    /// Removes the temporary files a killed process of the tool left in one folder, never in a folder below it: those
    /// whose stem <paramref name="isOwn"/> accepts, and when <paramref name="olderThan"/> is given, only those last
    /// written longer ago. A file in use or gone is left for the next look. A file time decides the age, not a
    /// protocol question.
    /// </summary>
    public static void RemoveLeftovers(string folder, Func<string, bool> isOwn, TimeSpan? olderThan = null)
    {
        ArgumentNullException.ThrowIfNull(isOwn);
        var before = DateTime.UtcNow - (olderThan ?? TimeSpan.Zero);
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*" + Extension, SearchOption.TopDirectoryOnly))
            {
                if (StemOf(Path.GetFileName(file)) is not { } stem || !isOwn(stem))
                {
                    continue;
                }

                try
                {
                    if (olderThan is null || File.GetLastWriteTimeUtc(file) < before)
                    {
                        File.Delete(file);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // In use or gone: the next look tries again.
                }
            }
        }
        catch (DirectoryNotFoundException)
        {
            // Nothing was written there yet.
        }
    }
}
