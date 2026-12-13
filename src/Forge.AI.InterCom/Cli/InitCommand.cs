using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Cli;

/// <summary>
/// <c>init</c> and <c>init --update</c> (plan, chapter 18): the settings file, the generated files and their record,
/// the mailbox's <c>README.md</c>, and the line for each CLI's instruction file. Every file is decided before anything
/// is written; a conflict writes nothing; the record is the run's journal, so an interrupted run is finished by the
/// next one.
/// </summary>
internal static class InitCommand
{
    public const string Usage =
        "init [--requester <id>] [--requester-name <name>] [--reviewer <id>] [--reviewer-name <name>] " +
        "[--requester-kit claude-code|none] [--reviewer-kit codex|none] [--fallback-reviewer <text>|none] [--update]";

    /// <summary>A role's name: its option, its key in the settings file, and its default id.</summary>
    private const string Requester = "requester";

    /// <inheritdoc cref="Requester"/>
    private const string Reviewer = "reviewer";

    /// <summary>The options that take a value.</summary>
    public static readonly string[] Valued =
        [Requester, "requester-name", Reviewer, "reviewer-name", "requester-kit", "reviewer-kit",
            "fallback-reviewer"];

    /// <summary>How long a second <c>init</c> on the same root waits for the first.</summary>
    private static readonly TimeSpan RootLockWait = TimeSpan.FromSeconds(30);

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<int> RunAsync(Arguments arguments, ToolContext context,
        CancellationToken cancellationToken)
    {
        var options = new InitOptions(
            arguments.Value(Requester), arguments.Value("requester-name"), arguments.Value(Reviewer),
            arguments.Value("reviewer-name"), arguments.Value("requester-kit"), arguments.Value("reviewer-kit"),
            arguments.Value("fallback-reviewer"), arguments.Flag("update"));
        var root = arguments.Value("root");
        if (arguments.Value("as") is not null)
        {
            throw InterComException.WrongCall("init works for both sides: --as is not an option here.");
        }

        arguments.Done(0, 0, Usage);
        var start = root is null ? context.StartDirectory : Path.GetFullPath(root, context.StartDirectory);
        if (!Directory.Exists(start))
        {
            throw InterComException.WrongCall($"--root {start}: no such folder.");
        }

        var repositoryRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
            root is not null ? start : MailboxLocator.WorktreeRoot(start) ?? start));
        using var rootLock = await LockRootAsync(repositoryRoot, cancellationToken).ConfigureAwait(false);
        return await new InitRun(context, repositoryRoot, options).ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The lock that keeps two <c>init</c> runs on one root apart (the reviewer, letter 97): a lock file in the
    /// system's temporary folder, named by a hash of the root's full path, so the repository gets no extra file; the
    /// operating system releases it with the process.
    /// </summary>
    private static async Task<FileLock> LockRootAsync(string root, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Path.GetTempPath(), "forge-intercom");
        Directory.CreateDirectory(folder);
        var path = RootLockPath(root);
        return await FileLock.AcquireAsync(path, RootLockWait, TimeProvider.System, cancellationToken)
                .ConfigureAwait(false) ??
            throw InterComException.Unusable("BUSY",
                $"another init works in {root}, and did not finish in {Output.Seconds(RootLockWait.TotalSeconds)} s.");
    }

    /// <summary>
    /// The root lock's file: named by a hash of the root's canonical path, its links resolved, so one checkout reached
    /// through a junction and through its own path gets one lock (the reviewer, letter 105).
    /// </summary>
    internal static string RootLockPath(string root)
    {
        var folder = Path.Combine(Path.GetTempPath(), "forge-intercom");
        var canonical = GeneratedFiles.Canonical(root);
        var key = Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(canonical.ToUpperInvariant())))[..32];
        return Path.Combine(folder, $"init-{key}.lock");
    }

    /// <summary>The name a participant gets when none is given: the id with its first letter in upper case.</summary>
    internal static string DefaultName(string id) =>
        id.Length == 0 ? id : char.ToUpperInvariant(id[0]) + id[1..];

    private sealed record InitOptions(
        string? RequesterId, string? RequesterName, string? ReviewerId, string? ReviewerName, string? RequesterKit,
        string? ReviewerKit, string? FallbackReviewer, bool Update);

    private enum Change
    {
        Write,
        Update,
        Unchanged,
        Kept,
        Remove,
        Drop,
        Conflict,
    }

    /// <summary>What <c>init</c> does with one path (plan, chapter 18.6, the cases).</summary>
    private sealed record Decision(string Path, Change Change, string? Text, string? Hash, DiskFile Disk,
        string? KeptHash, string? Reason);

    private sealed class InitRun(ToolContext context, string root, InitOptions options)
    {
        private readonly Counts _counts = new();

        private TimeSpan Stuck { get; set; } = TimeSpan.FromSeconds(30);

        private void Line(string line) => Output.Line(context.Out, line);

        public async Task<int> ExecuteAsync(CancellationToken cancellationToken)
        {
            // 1. The settings: the file and the code's defaults decide the templates, never the environment.
            var settingsPath = Path.Combine(root, Settings.FileName);
            if (!File.Exists(settingsPath) && MailboxLocator.FindSettingsFile(root) is { } elsewhere)
            {
                // The other commands here read that file (a parent folder's, or the main checkout's seen from a
                // worktree): a new file here would hide it, with other names and another mailbox.
                throw InterComException.WrongCall(
                    $"{root} has no {Settings.FileName}, but the tool's commands here read {elsewhere}: a new file " +
                    "here would hide it. Run init where that file is, or bring it into this checkout first (for a " +
                    "worktree, merge the branch that has it); for a separate repository below that folder, write {} " +
                    $"into {settingsPath} first.");
            }

            // 2. The record, and what this run is: the kits are resolved once, before the settings are merged, as
            // the requester's kit decides the fallback reviewer's default (plan, 23.2).
            var recordPath = Path.Combine(root, GeneratedFiles.RecordPath.Replace('/', Path.DirectorySeparatorChar));
            GeneratedFiles.CheckNoLink(root, GeneratedFiles.RecordPath);
            var record = InitRecord.Read(recordPath);
            if (record is null && options.Update)
            {
                throw InterComException.WrongCall($"{root} is not initialised: run init first.");
            }

            if (record is { Next: null } && !options.Update)
            {
                throw InterComException.WrongCall($"{root} is initialised already: run init --update.");
            }

            var requesterKit = Kit(options.RequesterKit ?? record?.RequesterKit ?? GeneratedFiles.ClaudeCodeKit,
                GeneratedFiles.ClaudeCodeKit, "--requester-kit");
            var reviewerKit = Kit(options.ReviewerKit ?? record?.ReviewerKit ?? GeneratedFiles.CodexKit,
                GeneratedFiles.CodexKit, "--reviewer-kit");

            var merge = MergeSettings(settingsPath, requesterKit);
            var settings = Settings.Load(merge.Text, settingsPath, _ => null);

            // The run's own waits follow the machine's settings, as every command's do; only the rendering ignores
            // the environment.
            var located = Settings.Load(merge.Text, settingsPath, context.Environment);
            Stuck = located.Stuck;

            // 3. Every file decided before anything is written; a conflict writes nothing.
            var values = Templates.Values(settings, settings.MailboxName!);
            var desired = GeneratedFiles.For(requesterKit, reviewerKit).ToDictionary(
                file => file.Path, file => Templates.Render(Templates.Load(file.Template), values),
                StringComparer.Ordinal);
            var decisions = await DecideAsync(desired, record, cancellationToken).ConfigureAwait(false);
            StopOnConflicts(decisions);

            // 4. The mailbox: with the environment, as every command finds it.
            var location = MailboxLocator.Resolve(context with { StartDirectory = root }, settingsPath, located);
            var mailbox = new Mailbox(location.Path, context.Time, located.Stuck);
            mailbox.EnsureUsable();
            Line($"MAILBOX {location.Path} ({location.Source})");

            // 5. The writes: the settings, the journal, the files, the record.
            RemoveOwnLeftovers(decisions.Select(decision => decision.Path));
            await WriteSettingsAsync(settingsPath, merge, cancellationToken).ConfigureAwait(false);
            var files = await ApplyAsync(decisions, recordPath, requesterKit, reviewerKit, cancellationToken)
                .ConfigureAwait(false);
            var final = new InitRecord
            {
                Tool = ToolVersion,
                RequesterKit = requesterKit,
                ReviewerKit = reviewerKit,
                Files = files,
            };
            await WriteFinalRecordAsync(recordPath, final, decisions.Any(IsChange), cancellationToken)
                .ConfigureAwait(false);

            // 6. The mailbox's README, under the publish lock that every worktree shares. The repository is done by
            // now, so a failure here says so: the two roots get no transaction of their own (the reviewer, letter 105).
            try
            {
                using var heldLock = await mailbox.LockAsync(cancellationToken).ConfigureAwait(false);
                var readme = Templates.Render(Templates.Load(Templates.MailboxReadme), values);
                var (word, reason) = await mailbox.WriteReadmeAsync(heldLock, readme, cancellationToken)
                    .ConfigureAwait(false);
                var path = Path.Combine(location.Path, Mailbox.ReadmeFileName);
                Line(reason is null ? $"{word} {path}" : $"{word} {path}: {reason}");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                   or InterComException)
            {
                throw InterComException.Unusable("ERROR", "init set the repository up, but not the mailbox's " +
                    $"README.md: {exception.Message} Run init --update to finish it.", exception);
            }

            // 7. The line for each CLI's instruction file.
            InstructionLines(settings, requesterKit, reviewerKit);

            // 8. A tool manifest that hides this tool's entry in a checkout of the repository (plan, chapter 24).
            foreach (var hidden in ToolManifests.HiddenLines(root))
            {
                Line(hidden);
            }

            Line(string.Create(CultureInfo.InvariantCulture,
                $"INIT done: {_counts.Written} written, {_counts.Updated} updated, {_counts.Unchanged} unchanged, " +
                $"{_counts.Kept} kept, {_counts.Removed} removed"));
            return ExitCodes.Done;
        }

        /// <summary>Stops the run before anything is written when a path is in the way: a CONFLICT line for
        /// each.</summary>
        private void StopOnConflicts(List<Decision> decisions)
        {
            var conflicts = decisions.Where(decision => decision.Change == Change.Conflict).ToList();
            if (conflicts.Count == 0)
            {
                return;
            }

            foreach (var conflict in conflicts)
            {
                Line($"CONFLICT {conflict.Path}: {conflict.Reason}");
            }

            var count = conflicts.Count.ToString(CultureInfo.InvariantCulture);
            throw InterComException.WrongCall($"init wrote nothing: {count} file(s) in the way are not files " +
                "of forge-intercom init; move them away and run it again.");
        }

        /// <summary>The record as the run leaves it, unless the disk holds it already.</summary>
        private async Task WriteFinalRecordAsync(string recordPath, InitRecord final, bool changed,
            CancellationToken cancellationToken)
        {
            try
            {
                if (!await RecordOnDiskIsAsync(recordPath, final, cancellationToken).ConfigureAwait(false))
                {
                    await WriteRecordFileAsync(recordPath, final, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                   or InterComException)
            {
                // After changes the journal still names the run, and the next run finishes it; without changes
                // there is no journal, and the same command again writes the record.
                throw InterComException.Unusable("ERROR", changed
                    ? $"init stopped after its changes, before its final record: {exception.Message} Run init " +
                        "--update to finish it."
                    : $"init could not write its record: {exception.Message} Run the same command again.",
                    exception);
            }
        }

        private static string Kit(string value, string kit, string option) =>
            value == kit || value == GeneratedFiles.NoKit
                ? value
                : throw InterComException.WrongCall($"{option} {value}: {kit} or {GeneratedFiles.NoKit}.");

        /// <summary>The settings file's new text (null: unchanged), and how it changed (plan, chapter 18.5).</summary>
        private SettingsMerge MergeSettings(string path, string requesterKit)
        {
            GeneratedFiles.CheckNoLink(root, Settings.FileName);
            var existing = GeneratedFiles.ReadTextShared(path);
            if (existing is not null)
            {
                // A file the tool cannot read is a wrong call here as for every command.
                _ = Settings.Load(existing, path, _ => null);
            }

            var node = existing is null
                ? []
                : JsonNode.Parse(existing, new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                    as JsonObject ?? throw InterComException.WrongCall($"{path} is not a JSON object.");
            var added = new List<string>();
            var requesterId = Merge(node, Requester, "id", options.RequesterId, () => Requester, added, path);
            Merge(node, Requester, "name", options.RequesterName, () => DefaultName(requesterId), added, path);
            var reviewerId = Merge(node, Reviewer, "id", options.ReviewerId, () => Reviewer, added, path);
            Merge(node, Reviewer, "name", options.ReviewerName, () => DefaultName(reviewerId), added, path);
            if (!node.TryGetPropertyValue("mailboxName", out var name) || name is null)
            {
                // The name rules of chapter 5, without the environment: a test's or a machine's mailbox is never baked
                // into the repository's settings.
                node["mailboxName"] = MailboxLocator.DeriveName(root).Name;
                added.Add("mailboxName");
            }

            MergeFallbackReviewer(node, requesterKit, options.FallbackReviewer, added, path);
            if (added.Count == 0)
            {
                return new SettingsMerge(existing, existing, null, []);
            }

            if (existing is not null && HasComments(existing))
            {
                throw InterComException.WrongCall(
                    $"{path} has comments or trailing commas, which a rewrite would drop: add " +
                    $"{string.Join(", ", added)} by hand ({HandLines(node, added)}), and run init again.");
            }

            // The relaxed encoder keeps the user's values as they wrote them ("á", "'"), not \u-escaped.
            var text = node.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }).ReplaceLineEndings("\n") + "\n";
            return new SettingsMerge(text, existing, existing is null ? "written" : "completed", added);
        }

        /// <summary>One participant key: the file's value stands; an option against it is a wrong call; a missing one
        /// is the option's, or the default.</summary>
        private static string Merge(JsonObject node, string participant, string key, string? option,
            Func<string> fallback, List<string> added, string path)
        {
            if (node[participant] is not JsonObject part)
            {
                part = [];
                node[participant] = part;
            }

            if (part[key] is JsonValue present && present.TryGetValue<string>(out var value))
            {
                if (option is not null && option != value)
                {
                    var flag = key == "id" ? participant : $"{participant}-name";
                    throw InterComException.WrongCall($"--{flag} {option}: {path} says {participant}.{key} is " +
                        $"'{value}'. The file decides: change it there.");
                }

                return value;
            }

            var chosen = option ?? fallback();
            part[key] = chosen;
            added.Add($"{participant}.{key}");
            return chosen;
        }

        /// <summary>
        /// The fallback reviewer (plan, chapter 23): the file's value stands, an empty one too (the explicit "none");
        /// an option against a different value is a wrong call, compared after the file's normalisation. A missing
        /// key (absent, or null) gets the option's value (<c>none</c>: empty), else the <c>claude-code</c> kit's
        /// default; with another kit and no option it stays missing.
        /// </summary>
        private static void MergeFallbackReviewer(JsonObject node, string requesterKit, string? option,
            List<string> added, string path)
        {
            const string key = "fallbackReviewer";
            var wanted = option switch
            {
                null => null,
                GeneratedFiles.NoKit => string.Empty,
                _ => Settings.FallbackReviewerOf(option),
            };
            if (node[key] is JsonValue present && present.TryGetValue<string>(out var value))
            {
                if (wanted is not null && wanted != Settings.FallbackReviewerOf(value))
                {
                    throw InterComException.WrongCall(
                        $"--fallback-reviewer {option}: {path} says {key} is '{value}'. The file decides: change " +
                        "it there (an empty value switches the fallback reviewer off).");
                }

                return;
            }

            var chosen = wanted ??
                (requesterKit == GeneratedFiles.ClaudeCodeKit ? GeneratedFiles.ClaudeCodeFallbackReviewer : null);
            if (chosen is not null)
            {
                node[key] = chosen;
                added.Add(key);
            }
        }

        /// <summary>The lines a hand edit adds to a settings file with comments: each missing top-level key as JSON,
        /// ready to copy (the reviewer, letter 48); a participant's key by its name.</summary>
        private static string HandLines(JsonObject node, List<string> added)
        {
            var options = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            var lines = added
                .Where(key => !key.Contains('.', StringComparison.Ordinal))
                .Select(key => $"\"{key}\": {node[key]!.ToJsonString(options)}")
                .ToList();
            return lines.Count == 0 ? $"e.g. {string.Join(", ", added)}" : "e.g. " + string.Join("; ", lines);
        }

        /// <summary>Whether the text is more than plain JSON: comments, or trailing commas.</summary>
        private static bool HasComments(string text)
        {
            try
            {
                using var document = JsonDocument.Parse(text, new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Disallow,
                    AllowTrailingCommas = false,
                });
                return false;
            }
            catch (JsonException)
            {
                return true;
            }
        }

        private async Task WriteSettingsAsync(string path, SettingsMerge merge, CancellationToken cancellationToken)
        {
            if (merge.How is null)
            {
                Line($"SETTINGS {path} unchanged");
                return;
            }

            // Read again right before the write: an editor may have changed it since it was read.
            var now = GeneratedFiles.ReadTextShared(path);
            if (now != merge.Existing)
            {
                throw InterComException.WrongCall($"{path} changed while init ran: run init again.");
            }

            GeneratedFiles.CheckNoLink(root, Settings.FileName);
            if (!await GeneratedFiles.WriteAsync(path, merge.Text!, overwrite: merge.Existing is not null, Stuck,
                    cancellationToken, () =>
                    {
                        // Again before every attempt: an editor may save it while a foreign handle holds the rename.
                        GeneratedFiles.CheckNoLink(root, Settings.FileName);
                        return GeneratedFiles.ReadTextShared(path) == merge.Existing;
                    }).ConfigureAwait(false))
            {
                throw InterComException.WrongCall(merge.Existing is null
                    ? $"{path} appeared while init ran: run init again."
                    : $"{path} changed while init ran: run init again.");
            }

            Line(merge.How == "written"
                ? $"SETTINGS {path} written"
                : $"SETTINGS {path} completed: {string.Join(", ", merge.Added)}");
        }

        /// <summary>The cases of plan chapter 18.6, for every path the kits or the record name.</summary>
        private async Task<List<Decision>> DecideAsync(Dictionary<string, string> desired, InitRecord? record,
            CancellationToken cancellationToken)
        {
            var paths = desired.Keys.Concat(record?.Files.Keys ?? Enumerable.Empty<string>())
                .Concat(record?.Next?.Keys ?? Enumerable.Empty<string>())
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var decisions = new List<Decision>();
            foreach (var path in paths)
            {
                GeneratedFiles.CheckNoLink(root, path);
                var disk = await GeneratedFiles.LookAsync(FullPath(path), Stuck, cancellationToken)
                    .ConfigureAwait(false);
                string? recorded = null;
                string? next = null;
                record?.Files.TryGetValue(path, out recorded);
                record?.Next?.TryGetValue(path, out next);
                var owned = disk.Hash is not null && (disk.Hash == recorded || disk.Hash == next);
                decisions.Add(desired.TryGetValue(path, out var text)
                    ? Generated(path, text, disk, owned, keptHash: recorded ?? next)
                    : NoLongerGenerated(path, disk, owned));
            }

            return decisions;
        }

        /// <summary>A path the kits generate. <paramref name="keptHash"/> is the hash the record knows it by: null for
        /// a path the record does not name.</summary>
        private static Decision Generated(string path, string text, DiskFile disk, bool owned, string? keptHash)
        {
            var known = keptHash is not null;
            var hash = GeneratedFiles.Hash(text);
            return disk.Kind switch
            {
                // A known path keeps its recorded hash: a file that appears there while init runs stays the
                // record's, so the next run keeps it instead of calling it foreign.
                DiskKind.Absent => new(path, Change.Write, text, hash, disk, keptHash, null),
                DiskKind.Folder => new(path, Change.Conflict, null, null, disk, null, "a folder is in its place"),
                DiskKind.NotUtf8 when known => new(path, Change.Kept, null, null, disk, keptHash,
                    "not valid UTF-8; delete it and run init --update for the new version"),
                DiskKind.NotUtf8 => new(path, Change.Conflict, null, null, disk, null,
                    "it is not a file of forge-intercom init"),
                // A file written with CRLF that came back with LF (a checkout with eol=lf) or a BOM has the same
                // normalised hash, yet cmd.exe reads it unreliably: it is the tool's own text, so it is written
                // again (plan, 22.10).
                _ when disk.Hash == hash && GeneratedFiles.IsCrlf(path) &&
                    disk.Raw != GeneratedFiles.WithLineEnds(path, text) =>
                    new(path, Change.Update, text, hash, disk, null, null),
                _ when disk.Hash == hash => new(path, Change.Unchanged, null, hash, disk, null, null),
                _ when owned => new(path, Change.Update, text, hash, disk, null, null),
                _ when known => new(path, Change.Kept, null, null, disk, keptHash,
                    "changed by hand; delete it and run init --update for the new version"),
                _ => new(path, Change.Conflict, null, null, disk, null, "it is not a file of forge-intercom init"),
            };
        }

        /// <summary>A path the record names and the kits no longer generate.</summary>
        private static Decision NoLongerGenerated(string path, DiskFile disk, bool owned) => disk.Kind switch
        {
            DiskKind.Absent => new(path, Change.Drop, null, null, disk, null, null),
            _ when owned => new(path, Change.Remove, null, null, disk, null, null),
            _ => new(path, Change.Kept, null, null, disk, null,
                "no longer generated; changed by hand, so left in place"),
        };

        /// <summary>The journal, then every change, each checked again right before it; the record's files part as
        /// the run leaves it.</summary>
        private async Task<SortedDictionary<string, string>> ApplyAsync(List<Decision> decisions, string recordPath,
            string requesterKit, string reviewerKit, CancellationToken cancellationToken)
        {
            var final = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var changes = decisions.Where(decision => decision.Change is Change.Write or Change.Update or Change.Remove)
                .ToList();
            if (changes.Count > 0)
            {
                var journal = new InitRecord
                {
                    Tool = ToolVersion,
                    RequesterKit = requesterKit,
                    ReviewerKit = reviewerKit,
                    Files = Known(decisions),
                    Next = new SortedDictionary<string, string?>(
                        changes.ToDictionary(change => change.Path, change => change.Hash), StringComparer.Ordinal),
                };
                await WriteRecordFileAsync(recordPath, journal, cancellationToken).ConfigureAwait(false);
            }

            foreach (var decision in decisions)
            {
                try
                {
                    var kept = await ApplyOneAsync(decision, cancellationToken).ConfigureAwait(false);
                    if (kept is not null)
                    {
                        final[decision.Path] = kept;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                       or InterComException)
                {
                    // A file that stayed locked (MAILBOX-ERROR from the retries) or a link that appeared meanwhile
                    // stops the run too: some files may be written already, so the line says so, with exit 2. Only
                    // the changes made count, not those kept because the file changed while init ran.
                    var done = _counts.Written + _counts.Updated + _counts.Removed;
                    var progress = string.Create(CultureInfo.InvariantCulture, $"{done} of {changes.Count}");
                    throw InterComException.Unusable("ERROR", $"init stopped after {progress} changes: " +
                        $"{exception.Message} Run init --update to finish it.", exception);
                }
            }

            return final;
        }

        /// <summary>
        /// The journal's files part: every hash this run knows a file of its own by, before any change: the old
        /// record's, and what an interrupted run's next part proved (an unchanged file, a kept one, an owned one about
        /// to change). So a run that finishes an interrupted one, and is itself interrupted, forgets nothing.
        /// </summary>
        private static bool IsChange(Decision decision) =>
            decision.Change is Change.Write or Change.Update or Change.Remove;

        private static SortedDictionary<string, string> Known(List<Decision> decisions)
        {
            var known = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var decision in decisions)
            {
                var hash = decision.Change switch
                {
                    Change.Unchanged => decision.Hash,
                    Change.Update or Change.Remove => decision.Disk.Hash,
                    Change.Kept or Change.Write => decision.KeptHash,
                    _ => null,
                };
                if (hash is not null)
                {
                    known[decision.Path] = hash;
                }
            }

            return known;
        }

        /// <summary>One decision carried out; the hash the record keeps for the path, or null.</summary>
        private async Task<string?> ApplyOneAsync(Decision decision, CancellationToken cancellationToken)
        {
            var path = decision.Path;
            switch (decision.Change)
            {
                case Change.Unchanged:
                    _counts.Unchanged++;
                    Line($"UNCHANGED {path}");
                    return decision.Hash;
                case Change.Kept:
                    _counts.Kept++;
                    Line($"KEPT {path}: {decision.Reason}");
                    return decision.KeptHash;
                case Change.Drop:
                    return null;
            }

            context.BeforeInitChange?.Invoke(path);
            GeneratedFiles.CheckNoLink(root, path);
            var full = FullPath(path);
            var now = await GeneratedFiles.LookAsync(full, Stuck, cancellationToken).ConfigureAwait(false);
            if (now.Kind != decision.Disk.Kind || now.Hash != decision.Disk.Hash)
            {
                // Changed between the decision and now (an editor, a person): never lost.
                _counts.Kept++;
                Line($"KEPT {path}: changed while init ran; run init --update again");
                return decision.Change == Change.Write ? decision.KeptHash : decision.Disk.Hash;
            }

            switch (decision.Change)
            {
                case Change.Remove:
                    File.Delete(full);
                    _counts.Removed++;
                    Line($"REMOVED {path}");
                    return null;
                case Change.Write:
                    if (!await GeneratedFiles.WriteAsync(full, GeneratedFiles.WithLineEnds(path, decision.Text!),
                            overwrite: false, Stuck, cancellationToken).ConfigureAwait(false))
                    {
                        _counts.Kept++;
                        Line($"KEPT {path}: it appeared while init ran; run init --update again");
                        return decision.KeptHash;
                    }

                    _counts.Written++;
                    Line($"WROTE {path}");
                    return decision.Hash;
                default:
                    if (!await GeneratedFiles.WriteAsync(full, GeneratedFiles.WithLineEnds(path, decision.Text!),
                            overwrite: true, Stuck,
                            cancellationToken, () => StillAsDecided(decision)).ConfigureAwait(false))
                    {
                        _counts.Kept++;
                        Line($"KEPT {path}: changed while init ran; run init --update again");
                        return decision.Disk.Hash;
                    }

                    _counts.Updated++;
                    Line($"UPDATED {path}");
                    return decision.Hash;
            }
        }

        /// <summary>Whether the record on the disk already holds this text, as the hash sees it (a BOM, CRLF): then
        /// it is not written again, so a checkout with CRLF does not show the record changed after a run that changed
        /// nothing. A journal left by this run or an interrupted one, another version or another kit differs, and is
        /// written.</summary>
        private async Task<bool> RecordOnDiskIsAsync(string recordPath, InitRecord record,
            CancellationToken cancellationToken)
        {
            GeneratedFiles.CheckNoLink(root, GeneratedFiles.RecordPath);
            var disk = await GeneratedFiles.LookAsync(recordPath, Stuck, cancellationToken).ConfigureAwait(false);
            return disk.Kind == DiskKind.File && disk.Hash == GeneratedFiles.Hash(record.Format());
        }

        private async Task WriteRecordFileAsync(string recordPath, InitRecord record,
            CancellationToken cancellationToken)
        {
            GeneratedFiles.CheckNoLink(root, GeneratedFiles.RecordPath);
            await GeneratedFiles.WriteAsync(recordPath, record.Format(), overwrite: true, Stuck, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>The temporary files a killed init left beside the files it writes: under the root lock no other
        /// init writes one, so any of them goes, whatever its age; only the tool's own names (Temporaries), and only
        /// in the folders of this run's paths, whose way from the root was checked for links.</summary>
        private void RemoveOwnLeftovers(IEnumerable<string> paths)
        {
            var ownNames = paths.Append(GeneratedFiles.RecordPath).Append(Settings.FileName)
                .Distinct(StringComparer.Ordinal)
                .GroupBy(path => path.Contains('/', StringComparison.Ordinal)
                        ? path[..path.LastIndexOf('/')]
                        : string.Empty,
                    path => path[(path.LastIndexOf('/') + 1)..] + ".");
            foreach (var folder in ownNames)
            {
                var stems = folder.ToHashSet(StringComparer.Ordinal);
                Temporaries.RemoveLeftovers(folder.Key.Length == 0 ? root : FullPath(folder.Key), stems.Contains);
            }
        }

        /// <summary>The line for each chosen kit's instruction file (plan, chapter 18.8).</summary>
        private void InstructionLines(Settings settings, string requesterKit, string reviewerKit)
        {
            var lines = new List<(string File, string Text)>();
            if (requesterKit == GeneratedFiles.ClaudeCodeKit)
            {
                var claude = Path.Combine(root, "CLAUDE.md");
                var target = File.Exists(claude) &&
                    File.ReadLines(claude).Any(line => line.Trim() == "@AGENTS.md")
                        ? "AGENTS.md"
                        : "CLAUDE.md";
                lines.Add((target,
                    $"Before writing to {settings.Reviewer.Name} or watching for {settings.Reviewer.Name}'s letters, " +
                    "read `AI/Forge.AI.InterCom/requester.md` and follow it; `/forge-intercom.watch` runs the watch."));
            }

            if (reviewerKit == GeneratedFiles.CodexKit)
            {
                lines.Add(("AGENTS.md",
                    $"Before starting or resuming the review watch for {settings.Requester.Name}'s letters, read " +
                    "`AI/Forge.AI.InterCom/codex.md` and follow its active-turn workflow."));
            }

            foreach (var (file, text) in lines)
            {
                var path = Path.Combine(root, file);
                // Whitespace-insensitive: a repository that wraps its lines keeps the line present.
                Line(GeneratedFiles.ReadTextShared(path) is { } content &&
                    Collapsed(content).Contains(Collapsed(text), StringComparison.Ordinal)
                    ? $"LINE-PRESENT {file}"
                    : $"ADD-LINE {file}: {text}");
            }
        }

        /// <summary>Whether a path is still what its decision saw: checked before every replacing attempt.</summary>
        private bool StillAsDecided(Decision decision)
        {
            GeneratedFiles.CheckNoLink(root, decision.Path);
            var now = GeneratedFiles.LookOnce(FullPath(decision.Path));
            return now.Kind == decision.Disk.Kind && now.Hash == decision.Disk.Hash;
        }

        private static string Collapsed(string text) =>
            string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        private string FullPath(string relative) =>
            Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private sealed record SettingsMerge(string? Text, string? Existing, string? How, IReadOnlyList<string> Added);

    private sealed class Counts
    {
        public int Written { get; set; }

        public int Updated { get; set; }

        public int Unchanged { get; set; }

        public int Kept { get; set; }

        public int Removed { get; set; }
    }

    private static string ToolVersion
    {
        get
        {
            var version = typeof(InitCommand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0";
            var plus = version.IndexOf('+', StringComparison.Ordinal);
            return plus < 0 ? version : version[..plus];
        }
    }
}
