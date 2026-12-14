using System.Security.Cryptography;
using System.Text;

namespace Forge.AI.InterCom.Hosting;

/// <summary>A file <c>init</c> generates: its path from the root, its template, the kit it belongs to (null: every
/// repository gets it), and whether it is written with CRLF line ends (plan, 22.10: <c>cmd.exe</c> reads a batch file
/// with LF unreliably); the rest are written with LF.</summary>
internal sealed record GeneratedFile(string Path, string Template, string? Kit, bool Crlf = false);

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

    /// <summary>
    /// The fallback reviewer <c>init</c> writes with the <c>claude-code</c> kit when the settings name none (plan,
    /// chapter 23: the maintainer's decision, a code review also when the reviewer is not there).
    /// </summary>
    public const string ClaudeCodeFallbackReviewer =
        "a Fable subagent, started with Claude Code's Agent tool and model \"fable\"";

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
        new("start_codex_intercom.bat", Templates.CodexStart, CodexKit, Crlf: true),
        new(Folder + "/codex-unattended.ps1", Templates.CodexUnattended, CodexKit),
        new("start_codex_intercom_unattended.bat", Templates.CodexUnattendedStart, CodexKit, Crlf: true),
    ];

    /// <summary>
    /// The paths a record may name: those a kit of this or an earlier version writes. A path is checked against them
    /// before any write or delete, since the record is a tracked file anyone can edit (plan, chapter 18.6). A template
    /// a later version drops keeps its path here, so its file can still be removed.
    /// </summary>
    public static IReadOnlySet<string> KnownPaths { get; } =
        All.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);

    /// <summary>Whether the file at a path is written with CRLF line ends.</summary>
    public static bool IsCrlf(string path) => All.Any(file => file.Path == path && file.Crlf);

    /// <summary>A rendered text (LF) with the line ends its file is written with.</summary>
    public static string WithLineEnds(string path, string text) =>
        IsCrlf(path) ? text.Replace("\n", "\r\n", StringComparison.Ordinal) : text;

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
    /// its normalised text. A foreign handle that keeps the file from being read is waited for, at most
    /// <paramref name="stuck"/>.</summary>
    public static async Task<DiskFile> LookAsync(string fullPath, TimeSpan stuck, CancellationToken cancellationToken)
    {
        var look = DiskFile.Absent;
        await FileRetry.RunAsync(() => look = LookOnce(fullPath), stuck, $"{fullPath} could not be read",
            cancellationToken).ConfigureAwait(false);
        return look;
    }

    /// <summary>A text file's content, read shared for writing and deletion, so the read never makes an editor's
    /// save fail; null when the file is not there.</summary>
    public static string? ReadTextShared(string fullPath)
    {
        try
        {
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>One look at a path, as <see cref="LookAsync"/>; an I/O error (a foreign handle) is thrown, for the
    /// caller's retry.</summary>
    public static DiskFile LookOnce(string fullPath)
    {
        if (Directory.Exists(fullPath))
        {
            return DiskFile.Folder;
        }

        byte[] bytes;
        try
        {
            // Shared for writing and deletion: the look never makes an editor's save fail. A save it reads half of
            // gives another hash, so the file counts as changed: the safe side.
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return DiskFile.Absent;
        }

        try
        {
            var raw = StrictUtf8.GetString(bytes);
            var text = Normalise(raw);
            return new DiskFile(DiskKind.File, Hash(text), text, raw);
        }
        catch (DecoderFallbackException)
        {
            return DiskFile.NotUtf8;
        }
    }

    /// <summary>
    /// A folder's path with its links resolved, part by part (a junction or a symbolic link anywhere on it), so two
    /// paths to one folder give one answer. A part that does not exist is kept as written.
    /// </summary>
    public static string Canonical(string path, int depth = 0)
    {
        var full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
        var root = System.IO.Path.GetPathRoot(full)!;
        var current = root;
        foreach (var part in full[root.Length..].Split(System.IO.Path.DirectorySeparatorChar,
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = System.IO.Path.Combine(current, part);
            var folder = new DirectoryInfo(current);
            if (depth < 32 && folder.Exists && folder.LinkTarget is not null &&
                folder.ResolveLinkTarget(returnFinalTarget: true) is { } target)
            {
                current = Canonical(target.FullName, depth + 1);
            }
        }

        return current;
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
    /// for, at most <paramref name="stuck"/>. With <paramref name="unchanged"/>, every replacing attempt first asks
    /// whether the target is still what the caller decided on (the reviewer, letter 105): an editor may save it while
    /// a foreign handle holds the rename back; then nothing is written, and the result is false. The check and the
    /// rename are two steps, not one atomic swap: a save between them is not seen.
    /// </summary>
    public static async Task<bool> WriteAsync(string fullPath, string text, bool overwrite, TimeSpan stuck,
        CancellationToken cancellationToken, Func<bool>? unchanged = null)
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

            var changed = false;
            await FileRetry.RunAsync(() =>
            {
                if (unchanged is not null && !unchanged())
                {
                    changed = true;
                    return;
                }

                File.Move(temporary, fullPath, overwrite: true);
                moved = true;
            }, stuck, $"{fullPath} could not be written", cancellationToken).ConfigureAwait(false);
            return !changed;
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

/// <summary>A path's state on the disk: its kind, the hash and the text as normalised, and the raw text as decoded (a
/// BOM and CR kept), which a file written with fixed line ends is checked against (plan, 22.10).</summary>
internal sealed record DiskFile(DiskKind Kind, string? Hash, string? Text, string? Raw = null)
{
    public static DiskFile Absent { get; } = new(DiskKind.Absent, null, null);

    public static DiskFile Folder { get; } = new(DiskKind.Folder, null, null);

    public static DiskFile NotUtf8 { get; } = new(DiskKind.NotUtf8, null, null);
}
