using System.Security.Cryptography;
using System.Text;

namespace Forge.AI.InterCom.Hosting;

/// <summary>A file <c>init</c> generates: its path from the root, its template, and the kit it belongs to (null: every
/// repository gets it).</summary>
internal sealed record GeneratedFile(string Path, string Template, string? Kit);

/// <summary>
/// The files <c>init</c> writes into a repository (plan, chapter 18.3), and the file operations it does on them: the
/// normalised hash, the look at a file on the disk, the check for links on a path, and the atomic write.
/// </summary>
internal static class GeneratedFiles
{
    public const string Folder = "AI/Forge.AI.InterCom";
    public const string RecordPath = Folder + "/init.json";
    public const string ClaudeCodeKit = "claude-code";
    public const string CodexKit = "codex";
    public const string NoKit = "none";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    /// <summary>Every file a kit of this version writes.</summary>
    public static IReadOnlyList<GeneratedFile> All { get; } =
    [
        new(Folder + "/protocol.md", Templates.Protocol, null),
        new(Folder + "/requester.md", Templates.Requester, null),
        new(Folder + "/reviewer.md", Templates.Reviewer, null),
        new(".claude/commands/forge-intercom.watch.md", Templates.ClaudeCodeWatch, ClaudeCodeKit),
        new(Folder + "/codex.md", Templates.Codex, CodexKit),
    ];

    /// <summary>
    /// The paths a record may name: those a kit of this or an earlier version writes. A path is checked against them
    /// before any write or delete, since the record is a tracked file anyone can edit (plan, chapter 18.6). A template
    /// a later version drops keeps its path here, so its file can still be removed.
    /// </summary>
    public static IReadOnlySet<string> KnownPaths { get; } =
        All.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);

    /// <summary>The files of the chosen kits.</summary>
    public static IEnumerable<GeneratedFile> For(string requesterKit, string reviewerKit) =>
        All.Where(file => file.Kit is null || file.Kit == requesterKit || file.Kit == reviewerKit);

    /// <summary>A text as the hash sees it: without a BOM, every CRLF turned into LF; so a checkout with CRLF
    /// (<c>core.autocrlf</c>) is the same file as the LF one <c>init</c> wrote.</summary>
    public static string Normalise(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    /// <summary>The SHA-256 of a normalised text, as the record keeps it.</summary>
    public static string Hash(string text) =>
        "sha256:" + Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(Normalise(text))));

    /// <summary>A path's state on the disk: absent, a folder, a file that is not UTF-8, or a file with its hash and
    /// its normalised text.</summary>
    public static async Task<DiskFile> LookAsync(string fullPath, TimeSpan stuck, CancellationToken cancellationToken)
    {
        if (Directory.Exists(fullPath))
        {
            return DiskFile.Folder;
        }

        byte[]? bytes = null;
        await FileRetry.RunAsync(() =>
        {
            try
            {
                bytes = File.ReadAllBytes(fullPath);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                bytes = null;
            }
        }, stuck, $"{fullPath} could not be read", cancellationToken).ConfigureAwait(false);
        if (bytes is null)
        {
            return DiskFile.Absent;
        }

        try
        {
            var text = Normalise(StrictUtf8.GetString(bytes));
            return new DiskFile(DiskKind.File, Hash(text), text);
        }
        catch (DecoderFallbackException)
        {
            return DiskFile.NotUtf8;
        }
    }

    /// <summary>
    /// Fails when a part of the path below the root is a link (a junction or a symbolic link): an allowed name under a
    /// linked folder could reach outside the repository (the reviewer, letter 97). The parts that do not exist yet are
    /// created as plain folders.
    /// </summary>
    public static void CheckNoLink(string root, string relativePath)
    {
        var current = root;
        foreach (var part in relativePath.Split('/'))
        {
            current = System.IO.Path.Combine(current, part);
            if (!File.Exists(current) && !Directory.Exists(current))
            {
                return;
            }

            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw InterComException.WrongCall(
                    $"{current} is a link (a junction or a symbolic link): init writes only through plain " +
                    "folders, so it cannot reach outside the repository.");
            }
        }
    }

    /// <summary>
    /// Writes a file whole: a temporary file beside it, then a rename. Without <paramref name="overwrite"/> the rename
    /// does not replace a file that appeared meanwhile, and the result is false. A foreign handle on the file is waited
    /// for, at most <paramref name="stuck"/>.
    /// </summary>
    public static async Task<bool> WriteAsync(string fullPath, string text, bool overwrite, TimeSpan stuck,
        CancellationToken cancellationToken)
    {
        var folder = System.IO.Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(folder);
        var temporary = System.IO.Path.Combine(folder, Temporaries.Name(System.IO.Path.GetFileName(fullPath) + "."));
        var moved = false;
        try
        {
            await File.WriteAllTextAsync(temporary, text, Utf8NoBom, cancellationToken).ConfigureAwait(false);
            if (!overwrite)
            {
                try
                {
                    File.Move(temporary, fullPath, overwrite: false);
                    moved = true;
                    return true;
                }
                catch (IOException) when (File.Exists(fullPath) || Directory.Exists(fullPath))
                {
                    return false;
                }
            }

            await FileRetry.RunAsync(() => File.Move(temporary, fullPath, overwrite: true), stuck,
                $"{fullPath} could not be written", cancellationToken).ConfigureAwait(false);
            moved = true;
            return true;
        }
        finally
        {
            if (!moved)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // A leftover; the next init removes it under its root lock.
                }
            }
        }
    }
}

internal enum DiskKind
{
    Absent,
    Folder,
    NotUtf8,
    File,
}

/// <summary>A path's state on the disk; for a file, the hash and the normalised text.</summary>
internal sealed record DiskFile(DiskKind Kind, string? Hash, string? Text)
{
    public static DiskFile Absent { get; } = new(DiskKind.Absent, null, null);

    public static DiskFile Folder { get; } = new(DiskKind.Folder, null, null);

    public static DiskFile NotUtf8 { get; } = new(DiskKind.NotUtf8, null, null);
}
