namespace Forge.AI.InterCom.Hosting;

/// <summary>Where the mailbox is, which settings file was used, and which rule decided.</summary>
internal sealed record MailboxLocation(string Path, string? SettingsFile, string Source);

/// <summary>
/// Finds the settings file and the mailbox (plan, chapter 5). The first rule that answers decides:
/// <list type="number">
/// <item>the <c>FORGE_INTERCOM_MAILBOX</c> environment variable, a full path;</item>
/// <item>the nearest <c>forge-intercom.json</c> upwards from the start folder, its <c>mailboxRoot</c> and
/// <c>mailboxName</c>;</item>
/// <item>the main checkout's <c>forge-intercom.json</c>, for a worktree of a branch older than the file;</item>
/// <item>the solution file at the main checkout's root, else at the worktree's root, never the nearest one: a nested
/// solution (e.g. a sample's) would give a second mailbox, and so would a worktree's own solution while the main
/// checkout has one; without git, the nearest solution file upwards;</item>
/// <item>the main checkout's folder name.</item>
/// </list>
/// Nothing found is an error: two sides must never look at two mailboxes.
/// </summary>
internal static class MailboxLocator
{
    public const string RootFolderName = "Forge.AI.InterCom";

    /// <summary>Finds the settings file only: the nearest one upwards, else the main checkout's.</summary>
    public static string? FindSettingsFile(string startDirectory)
    {
        var nearest = Upwards(startDirectory).Select(folder => Path.Combine(folder, Settings.FileName))
            .FirstOrDefault(File.Exists);
        if (nearest is not null)
        {
            return nearest;
        }

        var git = GitLayout.Find(startDirectory);
        if (git?.MainCheckout is { } main)
        {
            var file = Path.Combine(main, Settings.FileName);
            if (File.Exists(file))
            {
                return file;
            }
        }

        return null;
    }

    /// <summary>The root of the worktree (or checkout) a folder is in; null outside git.</summary>
    public static string? WorktreeRoot(string startDirectory) => GitLayout.Find(startDirectory)?.TopLevel;

    /// <summary>
    /// The checkouts of the repository a folder is in, each once: the worktree's root, then the main checkout when it
    /// is another folder and known; the folder itself outside git.
    /// </summary>
    public static IReadOnlyList<string> CheckoutRoots(string startDirectory)
    {
        if (GitLayout.Find(startDirectory) is not { } git)
        {
            return [Path.GetFullPath(startDirectory)];
        }

        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(git.TopLevel));
        if (git.MainCheckout is not { } main)
        {
            return [top];
        }

        main = Path.TrimEndingDirectorySeparator(Path.GetFullPath(main));
        return string.Equals(top, main, PathComparison) ? [top] : [top, main];
    }

    // Windows and macOS file systems ignore case by default; elsewhere two folders may differ only in it (the
    // reviewer, letter 66).
    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    /// <summary>Resolves the mailbox's path.</summary>
    public static MailboxLocation Resolve(ToolContext context, string? settingsFile, Settings settings)
    {
        if (context.Environment("FORGE_INTERCOM_MAILBOX") is { Length: > 0 } explicitPath)
        {
            return new MailboxLocation(
                Absolute(Environment.ExpandEnvironmentVariables(explicitPath), "FORGE_INTERCOM_MAILBOX"),
                settingsFile, "FORGE_INTERCOM_MAILBOX");
        }

        var root = settings.MailboxRoot is { Length: > 0 } configuredRoot
            ? Absolute(Environment.ExpandEnvironmentVariables(configuredRoot),
                "mailboxRoot (or FORGE_INTERCOM_MAILBOX_ROOT)")
            : Path.Combine(DocumentsFolder(context), RootFolderName);

        if (settings.MailboxName is { Length: > 0 } name)
        {
            return new MailboxLocation(Path.Combine(root, CheckName(name)), settingsFile, Settings.FileName);
        }

        var (derived, source) = DeriveName(context.StartDirectory);
        return new MailboxLocation(Path.Combine(root, CheckName(derived)), settingsFile, source);
    }

    /// <summary>The mailbox's name without a settings file: the main checkout's root solution, else the worktree's,
    /// else the main checkout's folder name.</summary>
    public static (string Name, string Source) DeriveName(string startDirectory)
    {
        var git = GitLayout.Find(startDirectory);
        if (git is null)
        {
            foreach (var folder in Upwards(startDirectory))
            {
                var name = SolutionName(folder, Path.GetFileName(folder));
                if (name is not null)
                {
                    return (name, "solution file");
                }
            }

            throw NotFound(startDirectory);
        }

        // The main checkout's solution first (the maintainer, 2026-12-12): every worktree follows it, so a worktree of
        // a branch without the solution file, or with a renamed one, still shares the main checkout's mailbox.
        var mainName = git.MainCheckout is null ? null : Path.GetFileName(git.MainCheckout);
        if (git.MainCheckout is not null && SolutionName(git.MainCheckout, mainName) is { } mainSolution)
        {
            return (mainSolution, "solution file");
        }

        if (git.TopLevel != git.MainCheckout && SolutionName(git.TopLevel, mainName) is { } worktreeSolution)
        {
            return (worktreeSolution, "worktree's solution file");
        }

        return mainName is not null
            ? (mainName, "git main checkout")
            : throw InterComException.WrongCall(
                $"No mailbox: {git.TopLevel} is a worktree of a bare repository or of a separate git folder, whose " +
                "files do not name the main checkout, and it has no solution file at its root. Set mailboxName in " +
                $"{Settings.FileName}, or FORGE_INTERCOM_MAILBOX.");
    }

    /// <summary>
    /// The solution's name in a folder: the only one, or the one named like the folder's repository when there are
    /// several; null when the folder has none. Several without a match is an error.
    /// </summary>
    private static string? SolutionName(string folder, string? preferred)
    {
        var names = Directory.EnumerateFiles(folder)
            .Where(file => Path.GetExtension(file).Equals(".sln", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(file).Equals(".slnx", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileNameWithoutExtension)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return names.Count switch
        {
            0 => null,
            1 => names[0],
            _ => names.FirstOrDefault(name => name!.Equals(preferred, StringComparison.OrdinalIgnoreCase)) ??
                throw InterComException.WrongCall(
                    $"{folder} has several solution files ({string.Join(", ", names)}) and none is named like the " +
                    $"repository{(preferred is null ? string.Empty : $" ('{preferred}')")}: set mailboxName in " +
                    $"{Settings.FileName}."),
        };
    }

    /// <summary>A configured path, which must be absolute: a relative one would name another mailbox from every
    /// folder it is read in.</summary>
    private static string Absolute(string path, string setting) =>
        Path.IsPathFullyQualified(path)
            ? Path.GetFullPath(path)
            : throw InterComException.WrongCall(
                $"{setting} '{path}' is not an absolute path: a relative one would name another mailbox from every " +
                "folder. Give a full path (environment variables are expanded).");

    /// <summary>The user's Documents folder; an account without one (a service, a container) must set the
    /// root.</summary>
    private static string DocumentsFolder(ToolContext context) =>
        Path.IsPathFullyQualified(context.DocumentsFolder)
            ? context.DocumentsFolder
            : throw InterComException.WrongCall(
                "This account has no Documents folder: set mailboxRoot in " + Settings.FileName +
                " or FORGE_INTERCOM_MAILBOX_ROOT.");

    private static string CheckName(string name)
    {
        // Windows drops a trailing dot or space from a folder name: two spellings would name one folder.
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or ".." ||
            string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith('.'))
        {
            throw InterComException.WrongCall(
                $"'{name}' cannot be a mailbox folder name: no invalid characters, no leading or trailing space, " +
                "no trailing dot.");
        }

        return name;
    }

    private static InterComException NotFound(string startDirectory) => InterComException.WrongCall(
        $"No mailbox: from {startDirectory} there is no {Settings.FileName}, no solution file and no git " +
        $"repository. Set mailboxName in {Settings.FileName}, or FORGE_INTERCOM_MAILBOX.");

    private static IEnumerable<string> Upwards(string startDirectory)
    {
        for (var folder = new DirectoryInfo(Path.GetFullPath(startDirectory)); folder is not null;
             folder = folder.Parent)
        {
            yield return folder.FullName;
        }
    }

    /// <summary>
    /// The git layout around a folder, read from the files, without running git: the worktree's root (the folder with
    /// <c>.git</c>), and the main checkout. A linked worktree's <c>.git</c> is a file that names its git folder, whose
    /// <c>commondir</c> names the common one; the main checkout is the common <c>.git</c> folder's parent. A
    /// <c>.git</c> file without a <c>commondir</c> (a submodule, a checkout with a separate git folder) is the only
    /// checkout there is. A common folder not named <c>.git</c> (a bare repository, a separate git folder) names no
    /// main checkout: measured with git on 2026-12-12, even <c>git worktree list</c> shows the git folder there.
    /// </summary>
    private sealed record GitLayout(string TopLevel, string? MainCheckout)
    {
        public static GitLayout? Find(string startDirectory)
        {
            foreach (var folder in Upwards(startDirectory))
            {
                var dotGit = Path.Combine(folder, ".git");
                if (Directory.Exists(dotGit))
                {
                    return new GitLayout(folder, folder);
                }

                if (File.Exists(dotGit))
                {
                    return new GitLayout(folder, MainCheckoutOf(folder, dotGit));
                }
            }

            return null;
        }

        private static string? MainCheckoutOf(string folder, string dotGitFile)
        {
            var line = File.ReadLines(dotGitFile).FirstOrDefault()?.Trim();
            if (line is null || !line.StartsWith("gitdir:", StringComparison.Ordinal))
            {
                return null;
            }

            var gitDir = Path.GetFullPath(line["gitdir:".Length..].Trim(), folder);
            if (!Directory.Exists(gitDir))
            {
                return null;
            }

            var commonFile = Path.Combine(gitDir, "commondir");
            if (!File.Exists(commonFile))
            {
                return folder;
            }

            var commonLine = File.ReadLines(commonFile).FirstOrDefault()?.Trim();
            if (string.IsNullOrEmpty(commonLine))
            {
                return null;
            }

            var common = Path.TrimEndingDirectorySeparator(Path.GetFullPath(commonLine, gitDir));
            return Path.GetFileName(common) == ".git" ? Path.GetDirectoryName(common) : null;
        }
    }
}
