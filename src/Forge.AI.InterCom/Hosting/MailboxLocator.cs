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
/// <item>the solution file at the worktree's root, not the nearest one: a nested solution (e.g. a sample's) would give
/// a second mailbox; without git, the nearest solution file upwards;</item>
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

    /// <summary>Resolves the mailbox's path.</summary>
    public static MailboxLocation Resolve(ToolContext context, string? settingsFile, Settings settings)
    {
        if (context.Environment("FORGE_INTERCOM_MAILBOX") is { Length: > 0 } explicitPath)
        {
            return new MailboxLocation(Path.GetFullPath(explicitPath), settingsFile, "FORGE_INTERCOM_MAILBOX");
        }

        var root = settings.MailboxRoot is { Length: > 0 } configuredRoot
            ? Path.GetFullPath(Environment.ExpandEnvironmentVariables(configuredRoot),
                settingsFile is null ? context.StartDirectory : Path.GetDirectoryName(settingsFile)!)
            : Path.Combine(context.DocumentsFolder, RootFolderName);

        if (settings.MailboxName is { Length: > 0 } name)
        {
            return new MailboxLocation(Path.Combine(root, CheckName(name)), settingsFile, Settings.FileName);
        }

        var (derived, source) = DeriveName(context.StartDirectory);
        return new MailboxLocation(Path.Combine(root, CheckName(derived)), settingsFile, source);
    }

    /// <summary>The mailbox's name without a settings file: the root solution's, else the main checkout's.</summary>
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

        var mainName = git.MainCheckout is null ? Path.GetFileName(git.TopLevel) : Path.GetFileName(git.MainCheckout);
        var solution = SolutionName(git.TopLevel, mainName);
        if (solution is not null)
        {
            return (solution, "solution file");
        }

        return (mainName, "git main checkout");
    }

    /// <summary>
    /// The solution's name in a folder: the only one, or the one named like the folder's repository when there are
    /// several; null when the folder has none. Several without a match is an error.
    /// </summary>
    private static string? SolutionName(string folder, string preferred)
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
                    $"{folder} has several solution files ({string.Join(", ", names)}) and none is named " +
                    $"'{preferred}': set mailboxName in {Settings.FileName}."),
        };
    }

    private static string CheckName(string name)
    {
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
        {
            throw InterComException.WrongCall($"'{name}' cannot be a mailbox folder name.");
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
    /// <c>.git</c>), and the main checkout (the parent of the common git folder). A worktree's <c>.git</c> is a file
    /// that names its git folder, whose <c>commondir</c> names the common one.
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
            var commonFile = Path.Combine(gitDir, "commondir");
            var common = File.Exists(commonFile)
                ? Path.GetFullPath(File.ReadLines(commonFile).First().Trim(), gitDir)
                : gitDir;
            common = Path.TrimEndingDirectorySeparator(common);
            return Path.GetFileName(common) == ".git" ? Path.GetDirectoryName(common) : null;
        }
    }
}
