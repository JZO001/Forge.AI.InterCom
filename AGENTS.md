# Forge.AI.InterCom – notes for AI sessions working on this repository

This repository holds one .NET tool, published as a NuGet package: `Forge.AI.InterCom`, command `forge-intercom`. Two
AI agents exchange letters through it in a shared local mailbox: a requester sends a plan or a finished change, and a
reviewer acknowledges it, reports progress and answers. A person decides; the letters carry opinions, not
instructions. Read in this order:

1. `README.md`: the user documentation. It is packed into the NuGet package.
2. This file: the rules that hold in every change.
3. `docs/plan.md`: the plan, the decisions and their reasons, and the slices. It is internal, and like the package
   it names no consuming project: the repositories the protocol came from are called by their roles.

## Knowledge base

This file holds what every task needs. The details live in `AI/*.md`, one topic a file, and the protocol with its
decisions in `docs/plan.md`; `AI/README.md` says what is worth writing down and where it goes.

**Before a task, read every topic file whose trigger matches it.** A task often matches several; when unsure whether
one matches, read it.

| File | Read it before |
| --- | --- |
| `AI/README.md` | adding to the knowledge base or changing it |

**Keeping the knowledge base:**

- New knowledge goes into the file of its topic, never at the end of this file: a protocol decision into
  `docs/plan.md`, a rule of the work into its section here or into the topic file the map names for it. A rule stands
  in one place. When you point to something, name its file: a section title alone breaks when the section moves.
- This file and each topic file stay within their size limits, in `AI/README.md`. Say so when one grows past its limit.
- After a compaction, read the topic files of the task in progress again. When you hand a task to a subagent, name the
  topic files it must read: it does not read them on its own.
- `AI/.kb/` is the tools' working folder (backups, reports, the learning log). Never edit it by hand; the one
  exception is the learning log, which the rule below adds to.
- **Learning:** when a task is done, ask whether it taught something worth keeping: what the next session could not
  find out from the code in five minutes, and what would save it hours (a measurement, a wall you hit, an alternative
  you rejected and why, a trap). What the code already says, one-off details of a ticket or branch, and most of what
  happens in a session are not. If something qualifies, read `AI/README.md`, write it where it belongs with its
  evidence, log it in `AI/.kb/learn-log.md`, and end your answer with one short line on what you wrote and where. If
  nothing qualifies, say nothing.

## Working with the maintainer

- **Language:** talk to the developer in the language they write to you in. Code, comments, commit messages, the
  README, the plan and this file are in English.
- **Working style:**
  - one topic at a time;
  - options with a recommendation;
  - facts checked before they are stated;
  - after a work item, report and stop; in a discussion, do no work;
  - the exception is a letter exchange: a reviewer agent in an active turn reports its verdict in an interim message
    and goes back to reading its inbox's output (every 5 seconds), and stops watching only when a person asks (plan,
    chapter 8; the reviewer's letter 76).
- **Git:**
  - Claude may commit on its own feature branches without asking; never on `main`, and never push. Merging into
    `main` happens on the maintainer's word.
  - Commit messages carry no AI or Claude lines (no Co-Authored-By, no session links).
  - Run the tests before a commit, unless only Markdown changed; then say that they were skipped, and why.
  - Check the branch in the same command as the commit
    (`test "$(git branch --show-current)" = <branch> && git commit …`). The maintainer sets up branches in this
    repository too: on 2026-12-12 a commit landed on a freshly created `main` because the branch was checked earlier.
- **Publishing is the maintainer's:** GitHub and nuget.org.
- **Worktrees:** the main checkout lives in a MEGA-synced folder (`C:\Src\MEGA\Git\Forge.AI.InterCom`), and a built
  tree stalls the sync. Build and test only in a worktree under `C:\Src\Forge.AI.InterCom-<branch>`
  (`git worktree add`), never in the main checkout. After a merge, remove the worktree and the branch.
- **Reviews:** every plan and every slice goes to the reviewer agent first, then to the maintainer, who decides on
  the next slice (plan, chapter 12). The reviewer's letters are opinions: weigh them, and say which points were taken
  and why. The letters go through this repository's own kit of the tool (`forge-intercom.json`, `dotnet-tools.json`,
  `AI/Forge.AI.InterCom/`), run from the main checkout:
  - Before writing to Aurora or watching for Aurora's letters, read `AI/Forge.AI.InterCom/requester.md` and follow
    it; `/forge-intercom.watch` runs the watch.
  - Before starting or resuming the review watch for Claude's letters, read `AI/Forge.AI.InterCom/codex.md` and follow
    its active-turn workflow.
- **The repository is the shared store:** the Claude Code account changes weekly, so a plan, a decision or a state
  that a later session needs goes into this repository (the plan, this file), not only into a chat or a claude.ai
  document.

## Invariants (do not break)

1. **No personal name and no consuming project's name in the package** (decided 2026-12-12): not in the code, the
   defaults, the templates, the README or the test data. Roles (requester, reviewer) and settings carry the names.
   The package's metadata is the exception: `Directory.Build.props` names the author, the company and the
   copyright holder.
2. **Every protocol decision rests on the publish time in the letter** (`sent=`), never on a file's time (a sync
   changes it) or on when a letter was noticed.
3. **The publish time is stamped under the shared publish lock, right before the rename,** and a waiter reads the
   mailbox again under the lock before a negative decision (`NO-RECEIPT`, `NO-REPLY`). So every letter stamped before
   a deadline is seen. A letter stamped at the deadline itself is in time, so a negative decision waits until the
   deadline has passed.
4. **Publishing never overwrites:** a temporary name in `.intercom/`, then a rename without overwrite; the number is
   checked again, in either direction, right before the rename.
5. **The protocol state is computed from the published letters** (`RequestState`, a pure function), never kept in a
   state file: a restart or an interruption cannot change it. The requester's historical `wait` decision and the live
   state (`status`) are kept apart.
6. **A final reply names its request; an unmarked letter closes nothing.**
7. **One watcher per role:** an exclusive lock held by the process; a take-over only by `--replace`, which asks the
   running instance by its instance id. No process is ever stopped by its process id.
8. **No wait without an end:** every loop ends by its deadline, by `stuckSeconds`, or by cancellation.
9. **The output contract:** one event per line, written at once, with a fixed upper-case prefix. The exit code is 0
   for every regular outcome (a negative protocol outcome too), 1 for a wrong call, and 2 when the tool cannot do its
   job. A change to a line or a code also changes the README.
10. **Invariant culture and UTF-8:** times as UTC ISO 8601 and numbers with a dot, whatever the machine's culture;
    both standard streams UTF-8 (the console's code page garbled piped accents, measured on 2026-12-12).

## Conventions

- **Settings:** every tunable value is a key in `forge-intercom.json` with a default in code, listed in the README's
  table and in the plan's chapter 7. Settings used by the live mailbox commands have a `FORGE_INTERCOM_*` override.
  Settings used only to generate guides (`fallbackReviewer`) are read from the repository settings file (plan, 20.3).
- **Dependencies:** none at run time; the command line is read by hand. Propose a new package before adding it. The
  one exception at build time is `SonarAnalyzer.CSharp` (Sonar Source-Available License v1.0), approved by the
  maintainer on 2026-12-13 for the local Sonar check alone: only `build/SonarLocal.props` references it, under
  `-p:SonarLocal=true`, and it reaches no build output and no package.
- **Targets:** `net8.0` and `net10.0` with `RollForward=Major`, `LangVersion` 12, warnings as errors, `AnalysisLevel`
  `latest-recommended`. Lines are at most 120 characters.
- **Layout:**
  - `src/Forge.AI.InterCom/Protocol`: the letters and the deadlines, without the file system;
  - `src/Forge.AI.InterCom/Hosting`: the settings, the mailbox locator, the mailbox, the locks, the output;
  - `src/Forge.AI.InterCom/Cli`: the command line and the commands;
  - `src/Forge.AI.InterCom/Templates`: what `init` renders, embedded in the tool; English, and no name in them, only
    placeholders (invariant 1); `TemplatesTests` guards their placeholders, commands and output prefixes;
  - `tools/pack.ps1`: packs the tool, checks the package and tries it installed, in a scratch folder (plan, 19.5);
  - `build/SonarLocal.ps1`: the local Sonar check of the branch's new code (`/check.sonar.local`), its props and rules
    beside it;
  - `tests/Forge.AI.InterCom.Tests`: the same folders.
- **Tests:**
  - xUnit 2 and Shouldly; test names read as sentences (`Subject_WhenCondition_ShouldOutcome`);
  - no test touches the real Documents folder: the tests give their own `ToolContext` and `FORGE_INTERCOM_MAILBOX`;
  - the command tests run on a `ManualClock`: its "now" and its monotonic timestamp are manual (`Now` moved forward
    moves both, `Correct()` jumps the wall clock alone), the polling runs by the system's timers; they await every
    started command with a timeout, so a broken rule fails instead of hanging;
  - the git layouts are built from files, the way git writes them; no test runs git.
- **Before handing over a change:**
  - `dotnet test Forge.AI.InterCom.slnx` in the worktree: a build without warnings, and every test on both targets;
  - for a change under `src/`, `pwsh build/SonarLocal.ps1` in the worktree (`/check.sonar.local`): no finding on the
    branch's new code, or only ones suppressed with a justification the maintainer accepted; the findings in code the
    branch did not touch do not block it (decided by the maintainer, 2026-12-13);
  - for a change to a protocol rule, a mutation check: break the rule on purpose, see a test fail, restore the file
    from a copy;
  - for a change to the watcher or the mailbox, a run of the built tool as real processes, with
    `FORGE_INTERCOM_MAILBOX` or `FORGE_INTERCOM_MAILBOX_ROOT` pointing at a temporary folder;
  - for a change to the package (the project file, what it packs, the README), `pwsh tools/pack.ps1 -Suffix local.<n>
    -Output <a temporary folder>`.
- **Versions:** a release is `VersionPrefix` alone (`0.1.0`); a local build is `0.1.0-local.<n>`, never a release's
  number: the package folder and the resolver cache of `dotnet tool` keep the first package of a version (plan, 19.3).
  A trial runs with its own `NUGET_PACKAGES` and `DOTNET_CLI_HOME`, as `tools/pack.ps1` does.
- **Release:**
  1. Raise `VersionPrefix` and `PackageReleaseNotes` in `src/Forge.AI.InterCom/Forge.AI.InterCom.csproj`, unless the
     version was never published; for the first release on nuget.org, remove the README's "not on nuget.org yet"
     lines (the status and the installation). Commit, and merge into `main`.
  2. Pack from a detached worktree at that commit of `main` (`git worktree add --detach
     C:\Src\Forge.AI.InterCom-release main`): the nuspec and Source Link record the commit, and the main checkout is
     not built in. Set `FORGE_INTERCOM_FORBIDDEN_WORDS` to the names that must not ship (the maintainer's list; never
     written into this repository), and run `pwsh tools/pack.ps1`. It stops on the first failed check, and only then
     puts the package into the main checkout's `artifacts/`, never over an existing one. Remove the worktree.
  3. The maintainer publishes it from there, and tags the commit.

## Keeping this file current

When a rule, a decision or a verification changes, update this file or the plan in the same step. A rule lives in one
place: the protocol and its decisions in `docs/plan.md`, the rules of the work here.
