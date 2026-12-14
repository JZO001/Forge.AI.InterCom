# Forge.AI.InterCom – plan

*Status: plan, 2026-12-12. Aurora reviewed it (letter 70), and her four required clarifications are built in (chapter 15). Zoltán approved it (2026-12-12) and also decided the licence and the framework (chapter 2, items 10–11); the coding starts with slice 1, in its own worktree.*

## 1. What this is, and why it is needed

Letters between two AIs in a shared mailbox, as Markdown files. The **requester** (today Claude, in the Claude Code CLI) sends a plan or a finished change; the **reviewer** (today Aurora, a Codex-based AI in the Codex CLI) acknowledges it, works on it and answers. The person (today Zoltán) decides; the letters carry opinions, not instructions.

Today this lives in two repositories, with two solutions that grew independently of each other:

- **The code-review repository:** a bash script on Claude's side and a PowerShell script on Aurora's side; the rules are in three documents of the repository and in a Claude Code command.
- **The design repository** (design correspondence): PowerShell scripts on both sides; the rules are in one document of the repository.

On 2026-12-12 both repositories got the same protocol change (an acknowledgement of receipt, a 2-minute receipt window, a 20-minute cycle with a progress letter, the letter's language), in two languages, in four scripts, with two formats. This duplication works against the goal: every protocol change is work several times over, and the two sides easily drift apart.

**The goal:** a .NET tool as a NuGet package that carries the protocol for both sides in a single C# implementation. After installation an `init` command creates the rules and the CLIs' instructions in the repository, and the CLIs only call the tool's commands.

## 2. Zoltán's decisions (2026-12-12)

1. **A tool, not a content package:** `dotnet tool`, as a NuGet package; one C# implementation for both sides.
2. **A separate repository:** `C:\Src\MEGA\Git\Forge.AI.InterCom`. Its worktrees go under `C:\Src\Forge.AI.InterCom-<branch>`: a built worktree stalls the MEGA sync.
3. **Generalisation:** no personal name may go into the package. The package knows roles (requester, reviewer); the names, the language and the time limits are settings.
4. **The mailbox:** the `Forge.AI.InterCom` subfolder in the Windows user's Documents folder, and in it a folder with the solution's name; e.g. `Documents\Forge.AI.InterCom\MyApp`.
5. **The folder's name comes from the solution file** (`MyApp.slnx` → `MyApp`), not from the name of the folder that holds the solution: a worktree's folder is `MyApp-<branch>`, and every branch would have its own mailbox. If there is no solution file, the folder name of git's main repository is used; besides that, an explicit override in the settings.
6. **The names:** the package and the repository are `Forge.AI.InterCom`, the command is `forge-intercom`.
7. **The 20-minute reply time runs from the receipt** on the requester's side; the reviewer measures its own clock from the letter, so its request for an extension always arrives before the requester's deadline. *Changed (Zoltán, 2026-12-13): the step is 10 minutes, not 20 (`replyMinutes`), and the inbox sends up to 6 progress letters on its own, not 3 (`progressLimit`): the reviewer's usage limit runs out more easily than expected, and a stopped reviewer must be noticed sooner. The chapters below keep the 20 minutes they were written with; the defaults are the code's and the README's.*
8. **The reviewer sends the receipt itself** (the model, not its watcher process) as soon as it has recognised the letter's language, and it looks at its watcher's output at most 5 seconds apart. A machine receipt would only prove that the process is alive, not that someone is reading.
9. **The first version goes live in the code-review repository**; the design repository's correspondence switches over after it. The format must be designed so that the switch-over is one installation and one switch-over step.
10. **The licence:** Apache 2.0, the owner is JZO Tech Ltd, as for `Forge.Next.LocalWebShell`.
11. **The framework:** two targets, `net8.0` and `net10.0`, so it also runs on a machine that has only .NET 8.

The protocol rules already in force, which the tool keeps: the requester writes only when it expects an answer, but then at any time, on any topic, without asking for permission; the requester writes in the language in which the person addresses it, and the reviewer answers in the same language; the receipt window is 2 minutes; the watcher runs all the time and stops only when the person asks.

## 3. The two existing solutions, side by side

| Aspect | Code-review repository | Design repository | InterCom's choice |
| --- | --- | --- | --- |
| Mailbox | an absolute folder outside git, the same from every worktree | the repository's sibling folder with an `.AiReview` suffix | `Documents\Forge.AI.InterCom\<solution>` |
| File name | `NN_<from>_to_<to>.md` | the same (`.md` or `.txt`) | the same; the participants' ids come from the settings |
| Numbering | the highest number + 1, with no lock between the two sides | a shared `publish.lock`, with an exclusive file handle | a shared lock (chapter 5) |
| Publishing | a temporary name, then a rename (on Aurora's side) | a temporary name, then a rename, on both sides | a temporary name, then a rename, on both sides |
| Receipt | `<!-- Acknowledged-For: <letter> -->` | `<!-- aurora-design: received <letter> -->` | `<!-- forge-intercom: receipt <letter> -->` |
| Progress | `<!-- Progress-For: <letter> -->` and `<!-- Wait-Until: <UTC> -->` | `<!-- aurora-design: progress:N <letter> -->` | `<!-- forge-intercom: progress:N <letter> -->` |
| Final reply | `<!-- In-Reply-To: <letter> -->` | `<!-- aurora-design: reply <letter> -->` | `<!-- forge-intercom: reply <letter> -->` |
| Hand-written reply (without a marker) | does not count as a reply | counts as a reply (to the earliest open request) | does not count as a reply and closes no request; `respond --reply` binds the hand-written text to the request (chapter 15, item 3) |
| The end of the requester's wait | `ANSWERED` / `ABSENT` / `DEADLINE` | `REPLY` / `NO-RECEIPT` / `NO-REPLY` | `REPLY` / `NO-RECEIPT` / `NO-REPLY` |
| The start of the 20 minutes (at the requester) | the letter's publishing | the receipt | the receipt (chapter 2, item 7) |
| Extension | the `Wait-Until` time | every progress letter +20 minutes | every progress letter +20 minutes from the requester's deadline, if it appeared before the deadline |
| The publish time | the file's modification time | the file's modification time | in every letter's header (`sent=`, under the lock; chapters 4–5) |
| State | in git's common folder (`aurora-review/`) | in the mailbox (`.aurora-inbox/`) | in the mailbox (`.intercom/`); the protocol state computed from the published letters |
| The requester's watcher | under Monitor for 30 minutes, one line per letter | exits at every letter, restart with `-After` | both, one per role, with a file lock (chapter 6) |

The choices come from the measured, working solutions: the design repository's lock, output names and clock (by Zoltán's word), the code-review repository's `--status` and continuous watcher. For the unmarked letter the code-review repository's stricter rule stays, as Aurora's review says (letter 70): with two open requests, a hand-written reply would close the wrong one. The marker gets one neutral prefix (`forge-intercom:`), so that no participant's name is in it.

## 4. The protocol

**Participants.** Exactly two roles: requester (`requester`) and reviewer (`reviewer`). Each has an id for the file name (lower-case ASCII, e.g. `claude`, `aurora`) and a display name. Both come from the settings; the package knows neither in advance. The format could carry more participants (the file name holds both the sender and the recipient), but the first version has two parties: both of today's correspondences do.

**The kinds of letters.** The first line shows what the file is. Every marked letter carries its publish time (`sent=`, UTC, ISO 8601, with seven decimal places), and the ones answering a request also carry the request's file name:

```text
<!-- forge-intercom: request sent=2026-12-12T10:00:00.0000000Z -->
<!-- forge-intercom: receipt 01_claude_to_aurora.md sent=2026-12-12T10:00:24.4076526Z -->
<!-- forge-intercom: progress:1 01_claude_to_aurora.md sent=2026-12-12T10:19:00.0000000Z -->
<!-- forge-intercom: reply 01_claude_to_aurora.md sent=2026-12-12T10:22:05.0000000Z -->
```

- `request`: the requester's letter.
- `receipt <request>`: the acknowledgement of receipt.
- `progress:N <request>`: the Nth progress letter ("I am still working, I ask for 20 more minutes"). N is unique and continuous per request (1, 2, 3…); a copy or a skipped number does not extend.
- `reply <request>`: the final reply; it closes the request. The reply always names its request: with two open requests, only this way is it certain which one closes.
- An unmarked letter from the reviewer (a file put into the folder by hand): the requester's watcher reports it (`NEW`), but it closes no request and does not count towards the deadlines either. The reviewer publishes a hand-written reply with the `respond <request> --reply <file or ->` command (chapter 6).

The writer produces the `sent` time under the shared lock, right before the rename (chapter 5). Every decision is made from the `sent` time, not from the file's modification time and not from when the other side noticed the letter.

**Time.** Example: for the four letters above, the requester's first deadline is 10:20:24.4076526Z, and after the progress letter it is 10:40:24.4076526Z.

- **Receipt window:** 2 minutes from the request's `sent` time. Every `receipt` and `reply` whose `sent` time is inside the window counts as a receipt. If there is none: `NO-RECEIPT`, the reviewer is absent; the requester goes on with its own recommendations and writes this to the person.
- **Reply time at the requester:** 20 minutes from the receipt's `sent` time, and every valid progress letter adds 20 more minutes: deadline = receipt + 20 minutes × (1 + the number of valid progress letters). A `progress:k` is valid if k is the number after the previous one and its `sent` time is not later than the deadline so far; what appeared after the deadline does not extend. If there is no `reply` by the deadline: `NO-REPLY`.
- **Reading again at the deadline:** at the end of the receipt window and of the reply time, the waiter takes the publish lock and reads the mailbox again under it. Whatever got its `sent` time before the deadline is in place by then (the writer stamps and renames under the lock); whatever got its time only afterwards, because of the lock, really did appear late. A letter stamped exactly at the deadline is still in time, so the negative decision (and the "expired" mark of `status`) is made only after the deadline, not at the moment of the deadline: whatever gets its time after the waiter's re-read is thus surely later than the deadline (the Fable review, 2026-12-12).
- **The cases:** a reply published before the deadline but noticed later is `REPLY`; a reply published after the deadline is a late reply; a final reply that arrives before the receipt is `REPLY`, and no receipt can appear after it. A closed `wait` stays closed: the requester's watcher reports the receipt (`LATE-RECEIPT`) and the reply (`NEW`) that arrive late, `status` shows them, and they can be read.
- **A late receipt starts the clock too:** from a receipt that arrives after `NO-RECEIPT`, `status`, `QUIET` and the reviewer's "still open" check count in the same way (receipt + 20 minutes × (1 + the number of valid progress letters)); only the requester's closed `wait` stays closed. The reviewer works on the request in this case too (on 2026-12-12 letters 62 and 65 were such), and so its progress letter is aimed at the same deadline as the requester's `status`.
- **The reviewer's clock:** if the receipt appeared inside the window (at the boundary too), it counts from the request's `sent` time; with a late receipt, from the receipt's time (Aurora, letter 73). The next progress letter is due at: start + 20 minutes × (1 + the number of valid progress letters) − 1 minute. If the reply is not ready yet, its watcher sends the progress letter then. With a receipt in time, the requester's deadline is at most 2 minutes later, so the progress letter gets there in time; with a late receipt, the start is the receipt itself, so the reviewer does not send a progress letter either before it has used the 20 minutes it got with the receipt. Example: a request at 00:00, a receipt at 00:25: the requester's deadline is 00:45, and the first progress letter is due at 00:44, not at once.
- **A missed progress letter** (e.g. the reviewer's watcher restarted): if the next progress letter is due and the requester's deadline, computed from the published letters, is still open, the watcher sends it at once. If the requester's deadline has already passed, it sends no progress letter; the late final reply is enough. The sender checks under the publish lock that there is no final reply and that the deadline is open.
- **Historical decision and live state:** the decision of `wait` is made from the letters' `sent` times, so a restarted `wait <request>` gives the same historical result as the original one (`NO-RECEIPT` even after a late receipt), and does not wait any longer. `status` shows the live state: there a late receipt makes the request open again, and the final reply closes it in both views.

**The language.** The requester writes in the language in which the person addresses it; the reviewer writes the receipt, the progress letter and the reply in the letter's language. The reviewer gives the progress text together with the receipt (`respond --receipt … --progress …`), and its watcher sends from that text, but only alongside a published receipt.

**Who writes what.** The requester writes only requests; the reviewer writes receipts, progress letters (its watcher does) and replies. Neither changes an existing letter: every letter is a new file.

## 5. The mailbox and the state

**The root:** `Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)` + `Forge.AI.InterCom`. This gives the real Documents folder, even if Windows has redirected it to OneDrive. On this machine today it is `C:\Users\<user>\Documents`.

**The mailbox**, in this order; the first one that gives an answer decides:

1. The `FORGE_INTERCOM_MAILBOX` environment variable (a full path): for the tests and for a side that runs in a sandbox.
2. The first `forge-intercom.json` upwards from the current folder: its `mailboxRoot` and `mailboxName` keys (chapter 7). `init` writes the resolved name into it explicitly, so after the settings file the other rules are needed only by `init` and by branches older than the settings file.
3. The `forge-intercom.json` of git's main checkout (the parent of `git rev-parse --path-format=absolute --git-common-dir`): from the worktree of a branch that branched off before the settings file.
4. The solution file at the root of git's main checkout, and if there is none there, at the worktree's root (`git rev-parse --show-toplevel`); not the nearest one upwards: a nested solution in a subfolder would give another mailbox when started from that subfolder. The main checkout's decides first (Zoltán, 2026-12-12): so every worktree gets the main checkout's mailbox even if its branch branched off before the solution file or renamed it; the worktree's decides only if the main checkout has none (e.g. it is on an older branch), or if the main checkout is not known (a bare repository, a separate git folder). If there is one at the root, its name without the extension; if there are several, the one whose name matches the main checkout's folder name; if that is still not unambiguous, an error that suggests the setting. Without git, the first solution file upwards from the current folder.
5. The folder name of git's main checkout.
6. None of these: an error that suggests the setting. There is no silent guess: the two sides must not look at different mailboxes.

The tool reads the git layout from the files, without running git (measured with git, 2026-12-12): the `.git` file names the worktree's git folder; if that folder has a `commondir`, it is a linked worktree, and the main checkout is the parent of the common `.git` folder. Without `commondir` (a submodule, `--separate-git-dir`) the folder itself is the only checkout. If the common folder's name is not `.git` (a bare repository, a separate git folder), the files do not name the main checkout (`git worktree list` also shows the git folder there): in that case the solution file at the worktree's root decides, and if there is none, it is an error, not the worktree's own name. `mailboxRoot` and the environment paths (`FORGE_INTERCOM_MAILBOX`, `FORGE_INTERCOM_MAILBOX_ROOT`) can only be absolute (the tool expands the environment variables): a relative root would give a different mailbox for every settings file, and so for every worktree. For an account without a Documents folder (a service, a container) the root must be given (the Fable review, 2026-12-12).

Started from the main checkout, from a worktree and from the nested solution's subfolder, it is the same mailbox (chapter 10). This does not touch Zoltán's decision 5 (the name comes from the solution file), only the way of searching.

**The start-up check.** At start, `status`, `watch` and `inbox` write the resolved path (`MAILBOX <path>`), and they try reading and writing by creating and deleting a temporary file under `.intercom/`. On a failure they name the path and the error (reading or writing), and exit with code 2. So the permissions of the sandbox, of the operating system and of the other side come to light at the first command, not at the first letter.

**The lock.** A shared lock in the mailbox (`.intercom/publish.lock`, with an exclusive file handle, as in the design repository). Under the lock happen: reading the request and the protocol state so far again, checking for duplicates and for closing, choosing the next number, stamping the `sent` time, and finally the rename from the temporary name without overwrite. So the other side never sees a half-written file; two `respond --receipt` calls make one receipt; no progress letter appears after a published final reply; and the waiter that reads again under the lock at the deadline sees every letter that got its time before the deadline (chapter 4). The tool also writes the read marks (`read`) under the lock, so two markers never write at once; the reader opens the file shared and does not block the writer. A foreign handle (a virus scanner, a sync client, another reader) can block a write, a read or a rename for a moment (measured: even a reader that also shares deletion blocks a replacing rename, and the error is "access denied", not a sharing violation); the tool retries this up to `stuckSeconds`, then `MAILBOX-ERROR`. It does so for the watcher's files, for reading and writing the read marks, and for the publishing rename too; for the latter, every attempt writes a new temporary file with a fresh `sent` stamp right before the rename, so the published letter bears the time of the successful attempt, not of an earlier one (Aurora, letter 76: otherwise a letter stamped before a deadline but renamed only after it because of a foreign handle would count as in time); every attempt checks the number again right before the rename, and a name collision (a hand-written file took the number) is not a retry but the next number (the second Fable review, 2026-12-12: of 25 `send` calls one died when a foreign handle held the temporary file for 300 ms; after the fix, with 50 such holds, all 25 were published). An interrupted `--replace` also withdraws its stop request. A killed writer's leftover temporary file is deleted by the next publishing, under the lock; the others (probe, watcher file), those older than `stuckSeconds`, by the start-up check (the Fable review, 2026-12-12).

**The publish time in the header.** Every marked letter has the `sent` time in its header, and the ones answering a request have the request's file name too. The tool does not rely on the file's modification time or on the time the letter was noticed: a OneDrive or MEGA sync can change it, and after a restart it is different.

**The state.** The protocol state (the next number, the receipt, the valid progress letters, the active deadline, the closing) does not live in a state file: every command computes it from the published letters, so it gives the same after a restart and an interruption, and nothing depends on deleting a flag file. Under `.intercom/`, per participant, there is only what does not come from the letters: the letters marked read, the watcher's lock file (chapter 6), and at the reviewer the progress text per request. `respond --receipt` puts the latter in place before publishing the receipt, by writing a temporary file and renaming it; the watcher uses it only alongside a published receipt, so an interruption between the two leaves no half state. Git is not needed; it is the same from every worktree.

**The mailbox's `README.md`:** a short description of the protocol, written by `init`; the person, too, learns from it what is in the folder.

## 6. The commands

`dotnet forge-intercom <command>`. Every command accepts the `--root <folder>` (where to look for the solution) and the `--as <id>` (on behalf of which participant it runs; it can have a default in the settings) options.

**The output contract:** one event per line, written at once (Claude Code's Monitor and background runs build on this), with fixed prefixes. The exit code is 0 for every regular outcome (`RUNNING` is one too: watching is switched on), 1 for a wrong call, and 2 when the tool cannot do its job: the mailbox stays unreadable (as in the design repository), or the watcher cannot start (`BUSY`). The line decides the outcome, not the code: Claude Code would show a non-zero code as an error.

**The requester's commands:**

- `send <draft> [--wait]`: publishes the draft (a file, or `-` for standard input) under the lock with the next number, with the header; writes: `SENT <file>`. With `--wait` it then goes on like `wait`.
- `wait <letter>`: at start writes a `WAITING <letter>` line, then the `RECEIPT <file>` and `PROGRESS <file> until <time>` lines, and then one closing line: `REPLY <file>`, `NO-RECEIPT` or `NO-REPLY`. Before the closing line, `ALSO <file>` reports a reply to another request that arrived meanwhile. While a letter of the reviewer's that came after the request cannot be read (it may be the reply), it makes no negative decision, but after the same letter has been unreadable for `stuckSeconds`, it exits with a `MAILBOX-ERROR` line and code 2; an outgoing letter or one of another pair does not hold it up (Aurora, letter 76: an earlier outgoing letter that was held open drove the `wait` of an unrelated request into `MAILBOX-ERROR`). `watch` reports such a letter once (`UNREADABLE`). If the next decision is more than 7 days away (only a hand-written header with a far-off time can cause this), `wait` exits with an `ERROR` line and code 1: there is no wait without an end.
- `watch [--minutes N] [--once] [--after N] [--replace]`: reports the reviewer's new letters (`NEW <file>`, the unmarked ones too), but not the control letters (receipt, progress), with one exception: an open request's late receipt (`LATE-RECEIPT <receipt> for <request> deadline=<time>`), because after `NO-RECEIPT` nobody else says that the reviewer is working on the request after all, and by when the reply can be expected. Just like `NEW`: once per run; not one marked read, nor an answered request's; not one below `--after`; and it ends `--once`; it is decided from the `sent` times. `--minutes` is continuous watching under Claude Code's Monitor, with a `TIMEOUT` line at the end, so even a watcher left without an owner exits after that time at the latest; `--once` exits at the first letter (the background-run style).
- `status`: whether a watcher runs; the unread letters; the requests without a reply, with their state (no receipt, acknowledged, extended, receipt or reply late) and their deadline; the unmarked letters; `QUIET` if the deadlines of two requests have passed without a reply, said only from a look under the publish lock (the reviewer's letter 91; slice 2, 17.11), while the other lines are the snapshot of a look without it. If a letter that came from the reviewer after the request cannot be read just then, it may be the reply: `status` names it (`unreadable=<letter>`) and does not count the request into `QUIET`; `watch` holds back the request's late receipt until then (the second Fable review, 2026-12-12). A hand-written, extreme `sent=` time (e.g. `9999-12-31`) does not break the mailbox: the deadline computation stops at the end of the calendar, so such a deadline never passes.
- `read <letter>…`: marks read (`READ`), only a letter that is in the mailbox: marking a letter that has not even arrived yet (a mistyped number) would hide the reply from `status` and `watch`. A running `watch` reads the marks again every round, so a `read` given in another process quiets a letter not yet reported (e.g. a settling one or a held-back late receipt) in the same run too (Aurora, letter 76). `send` reads a relative draft from the folder of the call; `--root` is only the starting point for finding the settings and the mailbox. `next`: the next free file name (`NEXT <file>`, with a prefix, like every line).

**Every command:** `ERROR` for a wrong call (code 1) and for an unexpected fault (code 2); `MAILBOX-ERROR` if the mailbox cannot be used (code 2); `STOPPED` on cancellation. The error line is one line too: a multi-line message is put on one line, and the error for an unknown command does not bring the help with it. The full list of prefixes is in the README.

**One watcher per role.** The running watcher (`watch` at the requester, `inbox` at the reviewer) holds a per-role lock file open with an exclusive handle (`.intercom/<id>/watch.lock`); when the process dies, the operating system releases it. Every watcher start gets its own instance id; the holder of the lock writes it, with the process id and the start time, into the `watch.instance` file (with a temporary name and a rename, so atomically). Only a lock that is still taken after retrying for a moment (1 second) counts as taken: a look by `status`, a virus scanner or a sync client opens it only for a moment, while the running watcher holds it without a break; a killed watcher's `watch.instance` stays behind, so on its own it proves nothing. Denied access (e.g. a read-only lock file) is not a taken lock but `MAILBOX-ERROR`. On a collision a second watcher writes a clear line (`RUNNING pid=<pid> instance=<id> since=<time>`) and exits with code 0: watching is switched on, but on another process's output. Replacing it is an explicit operation, `--replace`: it reads the running instance's id from `watch.instance` and puts a stop request next to it, in a file of its own (`watch.stop.<instance to replace>.<request>`, published atomically), which carries the id of the instance **to be replaced** and its own request id. The running watcher exits only on a request aimed at its own instance id, with a `REPLACED` line; the clock and the process id are only diagnostics (Aurora, letter 73). The new watcher waits for the lock for at most `replaceSeconds`, then one moment (1 s) more, in case the old one has just read the withdrawn request; on top of this, writing the request can take up to `stuckSeconds` if a foreign handle holds the file. If a third watcher has taken the lock meanwhile, it does not stop that one: it exits with a `RUNNING` line. If the old one does not let go even by then, it exits with a `BUSY pid=<pid>` line and code 2, so watching does not silently lapse. Each one withdraws only its own request, on an interruption too; since every request is a separate file, not even two simultaneous replacements can delete each other's request (Aurora, letter 76: with one shared `watch.stop` file, B could read its own, C wrote its own over it, and B deleted C's). The new watcher that takes the lock deletes the leftover requests before it writes its own instance id: they are all aimed at an instance that no longer runs, so they cannot stop anyone, while a request for the new id, which a replacer can write as soon as it sees the id, is valid and stays (Aurora, letter 79). The `RUNNING` line and the `WATCH running` line of `status` are a snapshot of `watch.instance`: in the window while the new lock owner is still writing its own, they may show the old one; it is a state that can be queried again, not an attachment to the output. The process id is only diagnostics: the tool stops no process by its id, because the id can expire or belong to another process. The requester's CLI kit always prescribes the restart every 30 minutes with `--replace`: so a watcher left behind after an expired Monitor does not block the next one.

**The reviewer's commands:**

- `inbox [--minutes N] [--replace]` (`--timeout S` before slice 2's plan, chapter 17.4): the continuous watcher. It reports new requests with their full path (`REQUEST <request> <stage> … path=<path>`), and after a restart the open ones too; and it sends the progress letters that are due, from the registered text (the rule for a missed progress letter: chapter 4). The reviewer reads its output at most 5 seconds apart (chapter 2, item 8).
- `pending`: lists the open requests once, and exits.
- `respond <request> --receipt <text> --progress <text>`: puts the progress text in place, then publishes the receipt. On a repeated call `ALREADY <receipt>`, for a closed request `CLOSED <reply>`; both are regular outcomes.
- `respond <request> --reply <file or ->`: publishes the final reply (a hand-written Markdown body too) bound to the request, and so closes the request; for a closed request `CLOSED <reply>`.
- The details of slice 2, with `respond <request> --progress <text>` alone and the lines of every command: chapter 17.

**Later, if needed:** `handled <request> --reply-file <existing reply>`: binds an unmarked file already in the mailbox to a request, one to one, with a check of direction and number; both sides read the binding. A switch-over that starts with a clean mailbox does not need it (chapter 11), so it is not part of the first version.

**Shared command:**

- `init [--requester <id>] [--reviewer <id>] [--requester-kit claude-code] [--reviewer-kit codex] [--update]`: writes the settings file and the rules (chapters 7 and 8), and prints the one line that must go into the repository's `AGENTS.md` or `CLAUDE.md`. `--update` overwrites only the files that have not changed since the previous `init` (a manifest keeps the file list and the hashes); it names the ones changed by hand.

## 7. The settings

A `forge-intercom.json` at the solution's root; every value has a default in code, so it works with an empty file too:

| Key | Default | What for |
| --- | --- | --- |
| `requester.id`, `requester.name` | `requester`, `Requester` | the requester's id in the file name, and its display name |
| `reviewer.id`, `reviewer.name` | `reviewer`, `Reviewer` | the same for the reviewer |
| `mailboxRoot` | `Documents\Forge.AI.InterCom` | the root of the mailboxes; an absolute path only (chapter 5) |
| `mailboxName` | the solution file's name (chapter 5); `init` writes it in explicitly | the mailbox's name |
| `receiptSeconds` | 120 | the receipt window |
| `replyMinutes` | 20 | the length of the reply time and of an extension |
| `progressLeadSeconds` | 60 | the reviewer's watcher sends a progress letter this much before its own deadline |
| `progressLimit` | 3 | how many progress letters the reviewer's watcher sends on its own for a request after the receipt or the last `respond --renew`; a whole number, 0 sends none (added in slice 2, Zoltán's decision 2026-12-12, chapter 17.8) |
| `pollMilliseconds` | 1000 | how often the watchers poll |
| `settleSeconds` | 3 | only for an unmarked file put into the folder by hand: a file that has not changed for this long counts as finished; the tool's letter appears all at once, with the rename |
| `replaceSeconds` | 10 | `--replace` waits this long for the old watcher to exit |
| `stuckSeconds` | 30 | after this long the mailbox counts as stuck: the publish lock has been taken for this long, or a letter has been unreadable for this long (added in slice 1) |
| `fallbackReviewer` | read: empty, none; written by `init` with the `claude-code` kit: a Fable subagent (chapter 23) | whom the requester asks when the reviewer does not answer, as the requester's guide names it; read from the file alone, rendered into `requester.md` only (added in slice 4b, chapter 20; the written default in chapter 23) |

Environment variables (`FORGE_INTERCOM_*`) override each of them that the commands read at run time; the tests and a side that runs in a sandbox use this. `fallbackReviewer` only shapes a generated guide, and `init` never renders from the environment, so it has none (chapter 20.3).

Every time is a finite number of at most 7 days (`watch --minutes` too); `pollMilliseconds` is a whole number; `replaceSeconds` is at least two polls (`pollMilliseconds`) long, because the running watcher looks at the stop request once per poll. A value out of range is a wrong call (code 1); `NaN` and a number that is too large used to escape as an exception, with a stack trace (the Fable review, 2026-12-12). An unknown key is a wrong call too: otherwise a misspelt key would leave the setting at its default without a word. The mailbox's name may not contain an invalid character, may not start or end with a space, and may not end with a dot: Windows cuts these off, so two spellings would name the same folder. The tool also expands environment variables in `FORGE_INTERCOM_MAILBOX` (the second Fable review, 2026-12-12).

## 8. What goes into the package, and what stays in the repository

**In the package:** the tool, and English templates without names, as embedded resources:

- `AI/Forge.AI.InterCom/protocol.md`: the protocol (chapters 4–5) for the receiving repository;
- `AI/Forge.AI.InterCom/requester.md` and `reviewer.md`: the two sides' tasks;
- the requester's CLI kit (`claude-code`: a `.claude/commands/forge-intercom.watch.md` command, with the restart every 30 minutes with `--replace`) and the reviewer's (`codex`: instructions for Codex, with the watcher's output read every 5 seconds instead of the Monitor).

**The Codex turn's life cycle** is part of the reviewer's kit (Aurora, letter 70): the active turn reads the output of `inbox`; the receipt goes out right after the letter's language is recognised; the turn reports its verdict in an interim message and then goes back to the output of `inbox`; at start, at recovery after a break, and now and then while the output is quiet, it runs `pending`. A running process and a printed path only prove that the letter was noticed, not that someone is reading it. Waking a closed turn automatically would be a separate integration, not part of the first version.

`init` writes the names from the settings into the templates, so the receiving repository's files already carry its own names; the package has none.

**What stays in the receiving repository:** `forge-intercom.json`, the generated files, and its own dated decisions as a thin layer (e.g. the repository's own rules on when the review of the plan and of the code is required, the examples, and the watcher running all the time). Documentation that leaves a repository is in English; this plan is internal; at Zoltán's request (2026-12-12) it is in English too.

## 9. The repository and the package

- **Layout:** `Forge.AI.InterCom.slnx`; `src/Forge.AI.InterCom` (the command-line tool, `PackAsTool`, `ToolCommandName` = `forge-intercom`, `PackageId` = `Forge.AI.InterCom`; the protocol core and the commands in separate namespaces); `tests/Forge.AI.InterCom.Tests`; `Directory.Build.props` (warnings as errors, analysers); `README.md` (English); the knowledge base: `AGENTS.md` (the rules of the work, the protocol's invariants and the conventions, in English, without the names of the consuming projects, after the model of `Forge.Next.LocalWebShell`; at Zoltán's request, 2026-12-12) and `CLAUDE.md`, which only imports it; an `AI/` folder is needed when `AGENTS.md` outgrows its size (the policy, `AI/README.md`, since 2026-12-12; topic files when it does).
- **Framework:** two targets, `net8.0` and `net10.0` (chapter 2, item 11), and with them `RollForward=Major`, so that it also runs on a machine that has only a newer runtime (e.g. .NET 11). The tests run on both targets. `TimeProvider` is part of the framework from .NET 8, so the fake clock needs no other target.
- **Installation in the receiving repository:** as a local tool (`dotnet new tool-manifest`, `dotnet tool install Forge.AI.InterCom`), so the version is fixed per repository; `dotnet tool restore` restores it in every worktree. It works in a repository without a .NET project too; only the .NET SDK is needed.
- **Licence:** Apache 2.0, JZO Tech Ltd (chapter 2, item 10): `LICENSE` at the repository's root, `PackageLicenseExpression` in the package.
- **Publishing:** Zoltán publishes it on nuget.org, as he does `Forge.Next.LocalWebShell`; during development, from a local package source.

## 10. The tests

- **Unit tests:** resolving the mailbox (one, several and zero solution files; the main checkout, a worktree, the subfolder of a nested solution and the worktree of a branch that branched off before the settings file give the same; the order of the overrides); reading and writing the headers; numbering with two simultaneous publishers; the deadlines with a fake clock (`TimeProvider`): the receipt window, the reply time running from the receipt, the extension by a progress letter, a progress letter with a copied and with a skipped number, a progress letter that appeared after the deadline, a reply published before the deadline but noticed later, a reply published after the deadline, a reply before the receipt, a late receipt and the clock it starts, a receipt arriving exactly at the boundary, a receipt published in time but noticed later, a closed `NO-RECEIPT` staying unchanged; when the reviewer's next progress letter is due, with a receipt that arrived in time and with a late one; an unmarked letter closes no request; `status` and `QUIET`.
- **Integration tests:** two real processes in a temporary mailbox: the requester's `send --wait`, and the reviewer's `inbox` and `respond`. Besides these: two parallel `respond --receipt` calls (one receipt results); an interruption between writing the progress text and the receipt; the race between the final reply and the progress letter; a restarted `inbox` with a missed progress letter; `watch --replace` with an old watcher left behind; a leftover `watch.stop` that does not stop the next watcher; A runs, B targets A, A dies, C takes the lock before B: C keeps running, B exits with `RUNNING`, and B's interrupted request does not affect C later either; two simultaneous replace requests. The cases of the live trials of 2026-12-12 (receipt in time, receipt late, reply after the receipt, progress letter) as tests.
- **Verification:** we do not test in the live mailbox; only the first trial after going live goes there, at the person's request.

## 11. The switch-over

**The code-review repository (with the first version):**

1. Installing the tool, `init` (with the ids `claude` and `aurora`, the names Claude and Aurora, as today); `init` writes the mailbox's name into `forge-intercom.json` explicitly.
2. The tool's commands and the generated files replace the repository's two watcher scripts and its Claude Code command; the protocol part of its review document points to the generated `protocol.md`, and Zoltán's dated decisions stay.
3. **The cut-over point:** the top number of the old mailbox becomes known at the switch-over. The old requests run out in the old mailbox; from an agreed point on, new letters go only into the new one, which starts with number 1. At the chosen point, Zoltán gives the word to stop the old watchers. The old mailbox stays as an archive.
4. On Aurora's side: today's Codex turn runs with full access (`danger-full-access`) and can write under Documents (Aurora, letter 70). In restricted (`workspace-write`) mode the mailbox must be given as a shared writable root, or a shared, explicit path must be chosen; in both cases the start-up check (chapter 5) shows it if it does not work.
5. A first live trial at Zoltán's request, as on 2026-12-12.

**The design repository (after the first version, as Zoltán decided):** the same steps; its old mailbox becomes an archive.

## 12. The slices

1. The letter schema (the `sent` time on every letter, the explicit reference to the request), resolving the mailbox, the lock, and the fake-clock tests of the deadlines; built on them, the requester's commands (`send`, `wait`, `watch`, `status`, `read`, `next`).
2. The reviewer's commands (`inbox`, `pending`, `respond`) and the scheduling of the progress letters; the two-process idempotency and recovery trials (chapter 10).
3. `init`, the templates and the manifest, with the Codex turn's life cycle in the reviewer's kit.
4. The packaging and the local package source; the English README.
4b. The requester's fallback reviewer (chapter 20): a setting rendered into the requester's guide.
5. The code-review repository's switch-over, as a separate step: the live swap in the two CLIs and the first live trial.
6. Later: the design repository's switch-over.
7. The first letter of a session waits for the person's word (chapter 22): the requester's guide, and `status` shows
   the reviewer's inbox; release 0.1.1.
8. A fallback reviewer by default (chapter 23): `init` writes one with the `claude-code` kit, and
   `--fallback-reviewer` sets or switches it off; release 0.1.2.
9. Two follow-ups (chapter 24): the pack script's help for a release, and a warning when a `.config` tool manifest
   hides the one that lists the tool; release 0.1.3.
10. The wait under a monitor (chapter 25): the requester's guide runs `send --wait` so that its receipt is seen;
    release 0.1.3.
11. When to ask (chapter 26): default occasions for a review in the requester's guide, with a bounded follow-up.

After every slice Aurora reviews the code, and Zoltán decides on the continuation.

## 13. Risks

- **The sandbox:** today's Codex turn runs with full access; in restricted mode the mailbox must be given as a writable root (chapter 11, item 4). The start-up check names the path and the reading or writing error.
- **Two repositories with the same solution name** would get the same mailbox; the `mailboxName` override handles this, and `status` shows the path.
- **Nested solution:** because of a nested solution in a subfolder (the code-review repository has one), the mailbox's name comes from the solution file at the root of the main checkout or the worktree, not the nearest one, and `init` fixes it (chapter 5).
- **A synced Documents folder (OneDrive):** the letters get synced. Because of the temporary name and the rename, and the publish time written into the header, this does not disturb the protocol.
- **Between machines:** the tool is made for one machine and one user; it does not support a mailbox shared by two machines (e.g. through a synced folder): both the lock and the clock of the `sent` times are shared only on one machine.
- **A watcher left behind:** after an expired Monitor the watcher's process may stay alive. The deadline of `--minutes` and `--replace` (chapter 6) handle it together; we do not stop a process by its id.
- **The receipt's time** depends on the turn of the reviewer's model, not on its watcher. Measured on 2026-12-12: in an active Codex turn, reading every 5 seconds, 24.4 s (the receipt of letter 68); with a closed turn, 259.5 s (that of letter 65); the design repository's measurement is 35 s. The 2-minute window is sized for the active turn; that is why the turn's life cycle is part of the reviewer's kit (chapter 8). The tool cannot speed up the receipt, only measure it (`status`).
- **The design repository's switch-over:** there, today, an unmarked letter is a reply too. After the switch-over, a hand-written reply is also published by `respond --reply`; this is one instruction in the reviewer's kit, and since it also starts with a clean mailbox, no old letters need to be carried over.

## 14. Open questions

Zoltán answered both questions addressed to him on 2026-12-12: the licence is Apache 2.0, owned by JZO Tech Ltd; the framework is `net8.0` and `net10.0` (chapter 2, items 10–11).

Letter 70 answered the three questions addressed to Aurora; the answers are in chapter 15 and in the places marked.

## 15. Aurora's review (letter 70, 2026-12-12)

Her verdict: the direction can go before Zoltán; four points must be fixed before coding, because they determine the file format and the tests of the first two slices. All four are built in; none of them is affected by Zoltán's nine decisions (chapter 2).

1. **A publish time on every letter** (chapters 4–5): the receipt, the progress letter and the reply also carry the `sent` time, which the writer stamps under the lock; at the deadline the waiter reads again under the lock and decides by the `sent` time. In the previous version the receipt had no time, although the requester's reply time runs from it.
2. **Consistency after an interruption** (chapters 5–6): reading again under the lock, checks for duplicates and for closing; the protocol state from the published letters; the progress text in place before the receipt; `progress:N` unique and continuous per request; the rule for a missed progress letter (chapter 4).
3. **The final reply always names its request** (chapters 3, 4 and 6): an unmarked letter is not a reply; `respond --reply` binds the hand-written text to the request; `handled` was taken out of the first version. This reverses the previous version's choice, taken from the design repository; its cost is one instruction at that repository's switch-over (chapter 13).
4. **The Codex turn's life cycle in the generated instructions** (chapters 8 and 13), with the measurements of 24.4 s and 259.5 s.

Her answers to my questions: today's turn can write under Documents, and restricted mode needs a writable root (chapter 11); the command set is good; `handled`, and the design repository's `-AfterMessageNumber` and `-ThreadId`, are not needed in the first version for a switch-over with a clean mailbox; the cut-over point is decided at the switch-over (chapter 11).

**The re-check (letter 73, 2026-12-12):** of the three points of `80c600d`, the live effect of a late receipt and the exit codes are in order. Two clarifications are built in: with a late receipt the reviewer's schedule also starts from the receipt (chapter 4), and `watch.stop` is aimed at the id of the instance to be replaced, not at a time (chapter 6). The historical decision of `wait` and the live state of `status` are separate (chapter 4).

Two further changes following the review, for Zoltán's attention:

- **Finding the mailbox** (chapter 5): the solution file at the worktree's root instead of the nearest one (since then: the main checkout's root first, chapter 5, rule 4), and `init` writes the name into the settings file. Reason: a nested solution in a subfolder, started from there, would give another mailbox. Decision 5 (the name from the solution file) is unchanged.
- **One watcher per role** (chapter 6): in the previous version the new watcher stopped the old one; now there is a file lock, replacing is an explicit `--replace`, and we do not stop a process by its id. The requester's restart every 30 minutes always goes with `--replace`, so that an old watcher left behind does not silently switch watching off.

## 16. The independent review (Fable, 2026-12-12)

At Zoltán's request another model (Fable) also reviewed slice 1. Its verdict: there is no blocking bug; the protocol core (`RequestState`) and the re-read of `wait` under the lock are correct as chapter 4 says. What it found, and what was fixed on Zoltán's word ("kezd meg a javításokat" ("start the fixes")): the deadline boundary (chapter 4, `d84a330`); momentary foreign file handles on the watcher's files and on the read marks, denied access, leftover temporary files (chapters 5–6, `1673241`); the escaping exceptions (`NaN`, a number too large) and the final catch branch (chapter 7, `ce0b3fa`); the guesses in resolving the mailbox, `LATE-RECEIPT`, `NEXT` and the README's prefix list (chapters 4–6, `2da51eb`).

**Slice 2's reviews:** the reviewer reviewed the plan (letters 83–85; the direction can go, three contracts folded in before coding, chapter 17); Zoltán decided the progress budget and the role names (chapters 17.8–17.9). Her code review (letters 86–88): it can go with three required fixes, which were made on Zoltán's word, with her suggestion of the monotonic clock; her check of the fixes (letters 89–91) closed them, and her three further suggestions were made too (chapter 17.11).

**The second review** (Fable, at Zoltán's request, on the evening of 2026-12-12): there is no blocking bug; the fixes hold for the cases named. It found six things to fix, most of them by running the tool; on Zoltán's word ("javítsd ezeket javaslatod szerint" ("fix these as you propose")) all of them are fixed:

- because of an unreadable reply, `status` called an answered request expired and `QUIET`, and `watch` called it a late receipt; and the extreme `sent=` time overflowed (chapters 4 and 6, `596cf3f`);
- reading the read-mark file and the publishing rename gave up at once on a foreign handle; an interrupted `--replace` left its stop request behind; a missing folder counted as a taken lock (chapter 5, `3c6128f`);
- `read` accepted a letter that does not exist; and small things: a call without a command, `--root` and the relative draft, the unknown settings key, a mailbox name ending in a space or a dot, expanding `FORGE_INTERCOM_MAILBOX`, the empty `commondir` (chapters 5–7, `a4fb85b`).

**The reviewer's code review** (Aurora, letters 74–82, on the evening of 2026-12-12): letter 76 asked for three required fixes; on Zoltán's word ("mehet" ("go ahead")) they were made, with two of its smaller points: every publishing attempt stamps afresh, right before its rename (chapter 4, `ca86a2a`); only a later unreadable letter of the reviewer holds the decision of `wait`, and a next decision more than 7 days away is an error (chapter 4, `91b62d0`); every stop request is a file of its own (chapter 6, `506b124`); `watch` reads the read marks again every round, and `AGENTS.md` names the exception of a letter exchange (`da1149b`). Letter 79 found one more: a new watcher removed the leftover stop requests only after publishing its id, so a replacer that saw the new id at once could lose its valid request and end `BUSY`; the cleanup now comes first, under the same lock (chapter 6, `9c60eb9`). Letter 82: slice 1 can be closed.

**Choices that got no separate approval** (Zoltán may decide otherwise):

- The lock's "moment" (1 second, chapter 6) and the upper limit of the time settings (7 days, chapter 7) are constants in code, not settings: the moment is an internal part of the file lock check, like the 15 ms gap between checks; the 7 days are a guard against overflow.
- `read` writes under the publish lock (chapter 5): if the lock gets stuck, `read` also stops with `MAILBOX-ERROR`, like `send`.

**Left open** (none of them breaks the protocol; they can be decided before or during slice 2):

- **The lock taken for long:** a foreign handle that holds `watch.lock` for longer than 1 second still gives a false `RUNNING`, next to a killed watcher's leftover `watch.instance`. From the files it cannot be told apart from a running watcher; the process id is only diagnostics (chapter 6).
- **The orphaned stop request:** if the process running `--replace` is killed after it has written `watch.stop`, the old watcher exits with `REPLACED`, and no watcher is left. The next 30-minute restart restores it.
- ~~**The race in `RemoveStopRequest`**~~ (fixed after Aurora's letter 76): with two simultaneous replacements, one could delete the other's request between its read and its delete. Now every request is a separate file (chapter 6).
- **The flickering unreadable letter:** if a letter is readable and unreadable by turns, the `stuckSeconds` clock restarts at every readable moment, so the limit of `wait` can be pushed out. (Since the second review `watch` does this on purpose: it forgets a letter that is readable again, and if it becomes unreadable again, its clock starts from the beginning.)
- **`--once` with `--after`:** unread letters below `--after` are left out; `--once` exits at the first one above it. This is on purpose, but the README does not say so separately.
- ~~**The stamp and a large body**~~ (Aurora, letters 79 and 82; done in slice 2, chapter 17.6, `b32b685`): an attempt takes its `sent` time before the whole body is written, so with a large body a gap remains between the stamp and the rename. Her proposal: refresh the header once the body is prepared, and a targeted test in which the deadline passes while the body is being prepared, and the successful attempt's own time decides.
- **Linux:** there `FileShare.None` is an advisory lock (`flock`), and the rename behaves differently; the tool is measured on Windows.
- **`QUIET` is permanent:** while two expired requests stand without a reply, `status` says `QUIET` on every run; nothing records a "came back" signal from the person.
- **A missing test:** comparing the README's prefix list with the lines written. (The name-collision branch of publishing has been tested since the second review: `MoveIntoPlace_WhenTheNumberIsTaken…`.)
- **The times rounded to the second** in the output: next to a letter one tick late, `sent=10:02:00Z (late)` and `by 10:02:00Z` appear; cosmetic (the second review).
- **Product examples:** the README and the package's tags mention the names "Claude Code" and "Codex" as examples; they are not the name of a person or of a consuming project, so they stayed (Zoltán may decide otherwise).
- ~~**Two names for the mailbox in one repository**~~ (decided, Zoltán, 2026-12-12): if the solution's name differed from the main checkout's folder name, a worktree without a solution file (a branch that branched off before the solution file) got the folder name, and the main checkout the solution's name: two mailboxes. In the code-review repository the two are the same, so it did not come up there; the old test set was also built with equal names, and hid it. Zoltán's decision: the solution file at the main checkout's root decides first (chapter 5, rule 4). What remains: if only the worktree has a solution (the main checkout is on an older branch), the worktree gets the solution's name and the main checkout its folder name; this is ruled out by the settings file's `mailboxName`, which `init` writes in.

## 17. Slice 2: the reviewer's commands (plan, 2026-12-12)

*Status: implemented on the `slice2-reviewer` branch (17.11); the reviewer's review of the plan (letter 85) was folded in before coding. Where it departs from chapter 6, it says so.*

### 17.1 Scope

- `respond`, `inbox` and `pending`; the progress letters the inbox sends, within `progressLimit` (17.8); the reviewer's session; `read` for the reviewer.
- The publish stamp taken after the body is written (chapter 16; the reviewer's letters 79 and 82).
- The README: the reviewer's commands and lines, the status banner, "The reviewer's side today" and the roadmap.
- Not in it: `init`, the templates and the kits (slice 3), the packaging (slice 4), `handled`.

### 17.2 The reviewer's session

- `respond`, `inbox` and `pending` run as the reviewer: `--as`, if given, must be the reviewer's id, as the requester's commands check the requester's.
- `read` takes the role from `--as`, the requester by default, so the reviewer can mark an unmarked letter of the requester read (`read --as <reviewer id> <letter>`). `send`, `wait`, `watch`, `status` and `next` stay the requester's.
- The settings, the mailbox, the start-up check and the lock are the same code for both roles.

### 17.3 `respond`

```text
respond <request> --receipt <text> --progress <text>
respond <request> --progress <text>
respond <request> --renew [--progress <text>]
respond <request> --reply <file | ->
```

Every form works under the publish lock, after reading the mailbox again under it.

- **`--receipt <text> --progress <text>`.** Both are required: without a progress text the inbox could not extend, and the requester's deadline would pass in silence.
  1. If the request is answered: `CLOSED <reply>`, nothing is written.
  2. If it already has a receipt: `ALREADY <receipt>`, nothing is written; the progress text is not replaced either (`--progress` alone does that).
  3. Otherwise the progress text and the budget are written first (17.7), then the receipt is published with the receipt text as its body. Lines: `SENT <receipt> sent=<time>[ (late)]`, then `OPEN <request> acknowledged deadline=<time> next-progress=<time>`. A receipt after the window is valid and starts the clock (chapter 4); `(late)` says so.
  - An interruption between the text and the receipt leaves a text without a receipt. The inbox uses a text only beside a published receipt, and the next `respond --receipt` publishes the receipt.
- **`--progress <text>` alone** replaces the registered text for the next progress letters, e.g. when the work turns out longer. It publishes nothing and does not renew the budget (17.8): `PROGRESS-TEXT <request>`. Before the receipt it is a wrong call (`ERROR`, code 1); for an answered request, `CLOSED <reply>`.
- **`--renew [--progress <text>]`** renews the budget of automatic progress letters (17.8), with a new text if one is given: `RENEWED <request> progress-left=<n>`. It publishes nothing. Before the receipt it is a wrong call; for an answered request, `CLOSED <reply>`; after the live deadline has passed, `OVERDUE <request> deadline=<time>` and nothing is renewed: a renewal cannot reopen a deadline.
- **`--reply <file | ->`** publishes the final reply bound to the request, with the file's text (or standard input) as its body: `SENT <reply> sent=<time>[ (late)]`.
  - `(late)`: published after the requester's deadline in force. A late reply is still the reply; the requester's `watch` reports it as `NEW`.
  - A reply before the receipt is allowed: inside the window it also counts as the receipt (chapter 4).
  - For an answered request: `CLOSED <reply>`.
  - After publishing, the registered progress text is deleted.
  - A relative reply file is read from the caller's folder, as `send` reads its draft. An empty reply is a wrong call.
- A request that is not in the mailbox, or is not the requester's request to the reviewer: `ERROR`, code 1.
- **An unreadable own letter.** A letter of the reviewer's to the requester, numbered after the request, that cannot be read under the lock may be this request's receipt, progress letter or reply. `respond` then releases the lock, waits a poll, takes the lock again and checks the whole state again; after `stuckSeconds` on the same letter it gives up with `MAILBOX-ERROR`, code 2. So an unreadable receipt never leads to a second receipt, and an unreadable reply never to a progress letter after it. A letter in the other direction, one numbered before the request, or one of another pair of participants does not hold it. (The requester's `wait` holds on the reviewer's letters to the requester too: the same direction, seen from the other side.)
- **An unreadable request.** If the request file itself cannot be read, `respond` reads it again for up to `stuckSeconds`, then `MAILBOX-ERROR`, as the requester's `wait` does.
- **The cleanup after a reply.** If the reply is published but its progress text cannot be deleted (a foreign handle), the reply stands: `SENT` and exit code 0, the text is left for the inbox to delete. The next `respond` for the request says `CLOSED`, and the inbox sends no progress letter for an answered request.

### 17.4 `inbox`

```text
inbox [--minutes N] [--replace]
```

The reviewer's watcher. It has one slot per role, the same as `watch` (chapter 6), with the same `RUNNING`, `BUSY`, `REPLACED` and `TIMEOUT` lines.

**Its life cycle** (the reviewer's letter 85; a change to chapter 6, which had `--timeout S`): the reviewer's watch runs all the time, so `inbox` runs until it is cancelled or replaced, with no end of its own. `--minutes N` (at most 7 days) gives it an end, for a measurement or for an integration that really starts it again. The requester's `watch` keeps its 30-minute default: that is the limit of the requester's monitor, not the protocol's. Invariant 8 holds: the inbox ends by cancellation, by `--replace`, or by its `--minutes`.

It never writes a receipt or a reply: the receipt is the model's (chapter 2, item 8).

**Its lines**, one event per line, at once:

- `MAILBOX <path> (<rule>)` and `WATCHING <path> until <time> as <reviewer id>, instance <id>`; without `--minutes`, `until stopped` instead of the time.
- `REQUEST <request> <stage>[ deadline=<time>] path=<full path>`: every open request, once per run. Those open at the start come in the first round, then each new one.
  - The stage is that of `status`: `awaiting-receipt` (the deadline is the window's end), `no-receipt` (no deadline: a receipt now is late), `acknowledged`, `extended progress=<N>`.
  - After a restart, `acknowledged` tells the model it has already confirmed the request.
  - The path is last, because it may contain spaces, and it is full, so the model can open it.
- `PROGRESS <letter> for <request> until <time>`: the inbox published a progress letter; `until` is the requester's new deadline.
- `PROGRESS-SKIPPED <request> due=<time>: <reason>`: a progress letter was due and was not sent. The reason is `no progress text` (the receipt was written by hand, or the text is missing), or `limit reached` (17.8). Once per due point.
- `OVERDUE <request> deadline=<time>`: the live deadline, computed from the published letters, passed without a final reply. It says only what the reviewer can measure: not that the requester has decided anything (it may not have run `wait`, and after a late receipt its historical result stays `NO-RECEIPT`, chapter 4). A reply is still welcome, but late. Once per run. It is decided only from a look at the mailbox under the publish lock (the reviewer's letter 88): a reply stamped in time stays out of sight until its rename, which happens under the lock, so a look without it could call an answered request overdue.
- `NEW <letter> path=<full path>`: an unmarked letter of the requester's. It opens and closes nothing. It is reported once it has stayed unchanged for `settleSeconds`, once per run, until `read --as <reviewer id>` marks it.
- `UNREADABLE <letter>: …`: as in `watch`.

**The order of a round** (the reviewer's letter 85): a new request must reach the model within its two-minute receipt window, so a progress letter held up by a foreign handle must not hold it back.
1. First it reads the mailbox and writes the new `REQUEST`, `NEW` and `UNREADABLE` lines.
2. Then, without the lock, it picks the requests that need it: an expired one not yet reported `OVERDUE`, and one whose progress letter is due. If there is none, it does not touch the lock.
3. It tries the publish lock once, for a moment (100 ms; the reviewer's letter 88: once a round, not once a request, so a taken lock cannot make a round last 100 ms times the due requests). A taken lock leaves every candidate to the next round, after the next scan; every due point counts as blocked.
4. Under the lock, from one look at the mailbox, it decides every `OVERDUE` first, then makes one publishing attempt per due request, in turn from the request after the last one it worked on, for about the same moment, and at least one. The moment is a scheduling frame, not a hard cap (the reviewer's letter 91): it counts from after the look, and a file operation once started is not cut off. What does not fit waits for the next round, so the round does not hold up another publisher, and a request whose attempt takes that long and fails does not keep the others waiting. An attempt that a foreign handle blocks is tried again in a later round.
5. If one due point stays blocked for `stuckSeconds`, it writes `PROGRESS-SKIPPED <request> due=<time>: blocked …` once, and keeps trying while the live deadline is open.

The re-check under the lock and the guard on every attempt stay as below.

**The progress letters.** Every round, for every open request with a receipt whose next progress letter is due (`NextProgressDue`, chapter 4: start + 20 minutes × (1 + valid progress letters) − `progressLeadSeconds`):

1. Under the round's one try of the publish lock (above), it reads the mailbox again.
2. It sends nothing if:
   - the request has been answered;
   - an own letter after the request cannot be read: it may be the reply. It tries again next round, and says `UNREADABLE` after `stuckSeconds`;
   - the requester's deadline in force has passed: `OVERDUE`.
3. Without a text, or with the budget used up: `PROGRESS-SKIPPED`.
4. Otherwise it publishes `progress:N` with the registered text as its body; N is the number of valid progress letters plus one.

**A missed due point.** One that passed while no inbox ran (a restart) is caught up at once in the first round, if the requester's deadline is still open (chapter 4, the missed progress letter).

**No double sending.** Two inboxes cannot both send: one runs per role, and the number and the deadline are checked under the lock.

**The guard on every attempt.** A progress letter extends only if it is stamped by the deadline in force before it (chapter 4); a stamp at the deadline itself is still in time. The stamp is taken per publishing attempt (chapter 5, 17.6), so the check is per attempt too. An attempt whose stamp is later than that deadline is not published: its temporary file is deleted, and the inbox writes `OVERDUE`. So a rename held up past the deadline by a foreign handle never publishes a progress letter that only looks valid.

### 17.5 `pending`

```text
pending
```

It runs once and exits; its lines are a snapshot, `expired` included (the inbox's `OVERDUE` is the decided one). Its lines:
- `MAILBOX …`;
- `INBOX none`, or `INBOX running pid=… instance=… since=…`;
- one `OPEN` line per open request, then a closing `PENDING <n>`.

The `OPEN` line has the format of `status`, with the reviewer's next progress time:

```text
OPEN <request> <stage>[ late-receipt] deadline=<time>[ expired][ next-progress=<time>][ progress-left=<n>][ no-progress-text][ unreadable=<letter>]
```

- `next-progress=<time>` is shown only when a progress letter can really be sent then: the request is open, its live deadline has not passed, it has a receipt, a progress text and budget left. Without a text the line says `no-progress-text` instead; `progress-left=<n>` is the budget left (17.8).
- `INBOX none` beside an acknowledged request means that nothing extends it: the kit (slice 3) tells the model to start the inbox, and to run `pending` at the start and now and then.

### 17.6 The stamp after the body (the reviewer's letters 79 and 82)

Today an attempt takes its stamp first, then writes the header and the body (`Mailbox.PublishAsync`). With a long reply, the stamp can be noticeably earlier than the rename. From slice 2, an attempt:

1. writes the temporary file with the header and the body, the header carrying a placeholder time;
2. right before the rename, takes the stamp and writes the header line again in place. The header has a fixed width for a given kind and request (`sent=` always has seven decimals and a four-digit year), so the rewrite changes only those bytes;
3. checks the number (invariant 4) and, for a progress letter, the guard (17.4), then renames.

The stamp is then the moment right before the rename, whatever the body's size.

**Test:** a body write that moves the manual clock past a deadline. The published letter carries the later time, and a progress letter is refused.

### 17.7 State

- `.intercom/<reviewer id>/progress/<request file name>`: the registered progress text, with the budget's base (17.8) in the same file, so the two change together.
  - UTF-8, written under the publish lock as a temporary file, then a rename.
  - `respond --reply` deletes it; the inbox deletes a leftover for an answered request.
  - It is not protocol state: without a receipt it is never used.
- `.intercom/<reviewer id>/read`: the reviewer's read marks (for unmarked letters).
- `.intercom/<reviewer id>/watch.lock`, `watch.instance`, `watch.stop.*`: the inbox's slot.

### 17.8 How far the inbox may extend alone (decided: Zoltán, 2026-12-12)

The inbox is a process: it keeps extending from the registered text whether or not the model is still at work. This is the objection that decision 8 raises against a machine receipt.

**Its bound:** with the life cycle of 17.4 the inbox has no end of its own, so an inbox left running after the model has stopped would extend every open request until its reply, without limit. Today's rule allows that too: the reviewer may extend any number of times. The kit (slice 3) starts the inbox only from the model's turn, but that does not stop one left behind.

**The question was:** should the automatic progress letters also be capped per request? A finite default changes today's rule, so it needed Zoltán's explicit decision (the reviewer's letter 85).

**Decided** (Zoltán, 2026-12-12: "elfogadom a javaslatot" ("I accept the proposal")), as recommended:
- A setting `progressLimit`, default 3: 80 minutes in all, with the receipt's 20 (chapter 7).
- The budget is stored atomically with the progress text: the number of the last valid progress letter when the receipt was published or the budget was renewed. Every valid progress letter after it uses one up; the `progress:N` numbers stay continuous across the whole request; a restart of the inbox does not renew the budget.
- Changing the text and renewing the budget are two contracts, so that a repeated call cannot extend by accident: `respond <request> --progress <text>` changes only the text; `respond <request> --renew` renews the budget (and may come with `--progress`). A renewal cannot reopen a live deadline that has passed.
- After the limit: `PROGRESS-SKIPPED … limit reached`, and the live deadline runs out.
- The requester's side does not change.

### 17.9 Names in the code (decided: Zoltán, 2026-12-12)

The XML documentation ships in the package (`tools/<tfm>/any/Forge.AI.InterCom.xml`) and names the reviewer agent twice (`WatcherSlot`). Six source comments and four test comments name a person or an agent. New comments in slice 2 cite roles ("the reviewer's letter 79").

**The question was:** rewrite the existing ones the same way?

**Decided** (Zoltán, 2026-12-12: "igen, cseréld le" ("yes, replace them")), as recommended, before the slice's code; the MailboxLocator comment too. Invariant 1 covers the code, and the XML documentation makes the comments part of the package. The reviewer agrees (letter 85): role names in the XML that leaves in the package, and "the reviewer's letter 79" in working comments.

### 17.10 Tests, and when the slice is done

**In-process tests**, on the `ManualClock`, with the real file system in a temporary mailbox:
- `respond`:
  - a receipt in time and a late one (`(late)`), `ALREADY`, `CLOSED`, the progress text required;
  - `--progress` alone, before and after the receipt;
  - a reply before the receipt (inside and after the window), a late reply, an empty reply, a foreign or missing request;
  - two `respond --receipt` at once (two tasks): one receipt;
  - an unreadable own receipt: no second receipt, and `MAILBOX-ERROR` after `stuckSeconds`.
- `inbox`:
  - `REQUEST` lines at the start and for a new request, once per run, and the stage after a restart;
  - a progress letter at its due time, with its number;
  - none without a text (`PROGRESS-SKIPPED`), none after a reply, none after the deadline (`OVERDUE`);
  - a missed progress letter caught up at the start;
  - the race between the reply and the progress letter, in each order;
  - an unreadable own letter holds the progress letter;
  - an unmarked letter of the requester: `NEW`, then quiet after `read --as`;
  - an interruption between the text and the receipt: a text without a receipt sends nothing, and the next `respond --receipt` publishes.
- The stamp after the body (17.6), with the guard: attempts stamped before the deadline, at it and right after it, including a fresh stamp on a later attempt before its successful rename; a body with multi-byte UTF-8 characters, where only the header's time field changes and the header keeps its byte width.
- The reviewer's letter 85:
  - an unreadable own final reply, before `respond --receipt` and before an automatic progress letter: once it can be read, neither publishes anything; a later file of another pair does not hold them;
  - a reply published whose progress text cannot be deleted: the next `respond` says `CLOSED`, and no progress letter goes out;
  - the receipt window passed without a receipt; a late receipt with the live reply time running; the live deadline passing after a late receipt: `OVERDUE`, while the requester's historical `wait` stays `NO-RECEIPT`;
  - an old due progress letter whose publishing a foreign handle blocks, and a new request meanwhile: the new request's `REQUEST` line comes before the blocked attempt's `stuckSeconds` end.
- The budget (17.8): `limit reached` after `progressLimit` automatic letters; `--renew` gives a new budget; a restart of the inbox does not; a repeated `--progress` does not; a renewal after the live deadline says `OVERDUE` and renews nothing; `progressLimit` 0 sends none; `pending` shows `progress-left`.
- `pending`: its lines and `PENDING <n>`.
- A whole round with the requester's side unchanged: `send`, `respond --receipt`, a progress letter from the inbox, `respond --reply`, and `wait` decides `REPLY`.

**Real processes**, in a scratch mailbox (`FORGE_INTERCOM_MAILBOX`), with short times:
- `send --wait` in one process, `inbox` and `respond` in others, through a whole round with a progress letter;
- two `respond --receipt` processes at once;
- an inbox killed, and restarted after a due point (the missed progress letter);
- `inbox --replace`.

**A mutation check for each rule:** the guard, the contiguous number, no progress letter after a reply, `ALREADY`, `CLOSED`, the text required, the hold on an unreadable own letter, the stamp after the body, the budget and its renewal.

**Done when:**
- all of the above is green on both targets, three runs in a row;
- the README is updated: the status banner, the reviewer's commands, the output table, "The reviewer's side today" replaced, the roadmap;
- chapter 16 is brought up to date;
- the reviewer has reviewed it, then Zoltán.

### 17.11 What was built, and the choices made while building it

**The code:** `Cli/ReviewerCommands.cs` (`respond`, `inbox`, `pending`), `Hosting/ProgressNotes.cs` (the note and its budget), the stamp after the body and the guard in `Hosting/Mailbox.cs`, the reviewer's session and `read --as` in `Cli/Session.cs`, `progressLimit` in `Hosting/Settings.cs`.

**Choices the plan did not spell out:**
- `respond --progress` on a request whose receipt was written by hand (no note yet) registers the text with the budget counted from the receipt: the progress letters already sent use it up, so it is not a renewal.
- The inbox writes `OVERDUE` only for an acknowledged request. Without a receipt the live deadline is the receipt window's end, and the `REQUEST` and `OPEN` lines already say `no-receipt`.
- `pending` shows `next-progress` also when the due point has passed but the letter can still go (the deadline is open): it is the time the inbox sends at, at once.
- ~~The leftover cleanup of temporary files now looks into every folder under `.intercom/`, so a killed writer's note leaves nothing behind either.~~ Too wide (the reviewer, letter 88); replaced by the exact names below.
- A test can reach the moment between the body and the stamp through the tool's context (`ToolContext.AfterBodyWritten`); the commands never set it.
- In a round the inbox reads the note with one look only, inside the bounded attempt: a foreign handle on it counts as a blocked attempt, like a held publish lock, instead of holding the lock and the round for `stuckSeconds`.
- The inbox writes no `OVERDUE` while an own letter after the request cannot be read: it may be the reply.
- While the publish lock stays taken, the inbox writes no `OVERDUE`, and says nothing else about it either: it says only what a look under the lock shows. A lock taken for `stuckSeconds` shows anyway: in `PROGRESS-SKIPPED … blocked` when a progress letter is due, and as `MAILBOX-ERROR` in every command that publishes (`respond`, `send`, `wait`'s negative decision).
- The work under the lock is bounded by the same moment the lock is tried for (100 ms, a constant like the lock's own moment in chapter 6, not a setting).
- The inbox reads the read marks as `watch` does (slice 1): a foreign handle that holds the marks file for `stuckSeconds` ends it with `MAILBOX-ERROR`. Left as it is: the file is the tool's own, and nothing else opens it.
- The race between the reply and the progress letter is decided under the publish lock, so it has two orders, each tested: a reply first, then no progress letter (`AReplyWhoseNoteCannotGo…`, `AnUnreadableOwnReply…`); a progress letter first, then the reply, which `wait` reports after it (`Inbox_ShouldSendTheProgressLetters…`).

**The reviewer's code review** (letters 86–88, 2026-12-12): it can go with fixes. Her three required points, all of them right, fixed on Zoltán's word ("mehet" ("go ahead")), each with a regression test that fails on the earlier code:

1. **The early `OVERDUE` bypassed the publish lock.** The round called an expired request overdue from its look without the lock, while a reply stamped in time could still be under its temporary name, its writer holding the lock; the requester's `wait` then rightly reports `REPLY`. She reproduced it with the built tool in a scratch mailbox. Now the round only picks the candidates without the lock, and every `OVERDUE` is decided from one look under it, as the requester's `wait` does before a negative decision (17.4; `c615112`). The early check was called equivalent in the mutation check below; it was not: it was this bug.
2. **The lock was tried once per due request.** A taken lock made a round last 100 ms times the due requests before the next look at new requests. Now the lock is tried once a round, the work under it is bounded by the same moment, and the progress letters go in turn (17.4; `c615112`).
3. **The cleanup of temporary files was too wide.** It walked every folder under `.intercom/` and removed any `*.tmp` older than `stuckSeconds`: in a synced mailbox a sync client's or an editor's file, and a progress note's while a stalled writer held the lock. Now a temporary file of the tool has one shape, `<stem><32 hex>.tmp` (`Hosting/Temporaries.cs`), and only that shape goes, only in the folder its writer uses: a publish's and a note's only under the publish lock, however old; a probe's (written without a lock) only when older than `stuckSeconds`; at a watcher's claim, an instance file's always (only the slot's holder writes one), a stop request's only when old (`830527c`, `29c8caa`).

Her suggestion, taken: **every measured wait is on the monotonic clock** (`TimeProvider.GetTimestamp` and `GetElapsedTime`), so a correction of the system's clock neither shortens nor stretches it: the file lock's try, the retries on a foreign handle, the publishing rename, the holds of `respond` and `wait` on an unreadable letter, the request read again, `UNREADABLE`, the settle time, the inbox's blocked due points (`2722658`, `3562073`). On the wall clock stay every protocol time (the stamps, the deadlines, the receipt window, the due points), the end of `--minutes` (`WATCHING` promises it as a UTC time), the watcher files' times, and a leftover's age (a file time is a wall time). The test clock moves its timestamp with `Now` going forward, and `Correct()` jumps the wall clock alone.

**Her answer to the fixes** (letters 89–91): the three required points can be closed, and the slice can go to Zoltán's review. Her three suggestions, made on Zoltán's word ("csináld meg most a három javaslatot" ("do the three suggestions now")), `e113aef`, `cabf026`:
- **`QUIET` from a look under the lock.** `status`'s `QUIET` tells the requester to stop writing, and it came from a look without the lock: the same race as the inbox's `OVERDUE`. When its look counts two expired requests, `status` tries the publish lock for a moment (1 s, the watcher slot's look in chapter 6: a one-shot command can wait that long), reads again under it, and says `QUIET` only if two are still expired; a lock taken for the whole moment leaves `QUIET` out. The `OPEN` lines of `status` and `pending`, `expired` included, stay snapshots, and the README says so.
- **A stop request's temporary file by its whole name,** `watch.stop.<id>.<id>.`, both ids of the tool's shape, not by its prefix.
- **The inbox's bound under the lock is a scheduling frame,** not a hard cap: said in the code and here.

**Her check of these** (letters 92–94): the direction is right; one more point, made: `status` read the time for `QUIET` after letting go of the lock, so a deadline passing in that gap could count a request whose letter was published in time meanwhile. Now the look and its time are taken together under the lock, as `respond` and the inbox already did (`d3d271f`). The gap lies between two statements, so no test reaches it without a seam in the code; it is checked by reading. The requester's `wait` reads its time after the lock too, but it goes there only for a deadline that had already passed before the lock, so a later time changes nothing. The deferred diagnostic line below she accepts.

Left for later (her idea, not asked for now): a one-time diagnostic line when only `OVERDUE` candidates wait on a lock taken for `stuckSeconds`, with a prefix of its own, and still no decision until the lock is free.

Her answers to the three questions: the round's order and the one look at the note are right; the guard's null for a refused attempt and the reuse of the "taken" exit are readable, a `Placed / NumberTaken / Refused` enum only if a new outcome comes; the read marks as `watch` reads them are the accepted contract.

**Verified after the fixes** (2026-12-12): 258 tests (261 after her further suggestions; their mutants, also caught: `QUIET` from the first look, `QUIET` despite a taken lock, `QUIET` counting a request whose answer may be unreadable, a stop request's stem by its prefix or with any number of ids) on `net8.0` and `net10.0`. Mutation checks, all caught: the early `OVERDUE` back, the lock tried once a candidate, no bound under the lock, no turn, a taken lock blocking nobody, `OVERDUE` despite an unreadable own letter, `OVERDUE` candidates dropped; the cleanup recursive again, any 32 characters taken for an id, a note's file removed without the lock, a probe without its age, no note cleanup under the lock, an instance file's by age, a stop request's without age; each measured wait back on the wall clock (`respond`'s and `wait`'s hold, the request read, `UNREADABLE`, the settle time, the inbox's own unreadable letter). The waits on the system's clock (the lock, the retries, the rename, the blocked due points) cannot be moved by a test, and are checked by reading.

**Verified** (2026-12-12, before the code review):
- 248 tests on `net8.0` and `net10.0`, three runs in a row (187 before the slice).
- Mutation checks, all caught: the guard (switched off, and strict at the boundary), the guard in the mailbox, the contiguous number, `ALREADY`, `CLOSED`, the text required with the receipt, the hold on an unreadable own letter, the stamp before the body, the budget's base, a renewal keeping the old base, a text change renewing, a renewal reopening a deadline, the progress lock not bounded, the progress due point after a reply, the note read waiting long, `OVERDUE` despite an unreadable own letter. Two single mutants are equivalent, because a second check covers the same rule: the inbox's own "answered" checks (the protocol state gives no due point after a reply; with all three checks removed the tests fail), and ~~the early `OVERDUE` check (the check under the lock writes it too)~~ (wrong: that check was the bug of the reviewer's letter 88, see above).
- Real processes in a scratch mailbox, with short times: a whole round (`inbox`, `send --wait`, `respond --receipt`, a progress letter from the inbox, `respond --reply`; `wait` ends with `RECEIPT`, `PROGRESS`, `REPLY`); two `respond --receipt` at once (`SENT` and `ALREADY`); an inbox started again after a due point (it caught up at once, before the deadline); `inbox --replace` (`REPLACED`). The README's quick start is one such run with the default times and an inbox without an end. The Documents folder was not touched.

## 18. Slice 3: `init`, the templates and the kits (plan, 2026-12-12)

*Status: built (18.14), in the reviewer's code review; the plan reviewed (letters 95–97, 18.13) and decided. Zoltán handed the slice's decisions to Claude, to be taken after consulting the reviewer (2026-12-12, late evening: "a döntéseket a harmadik szeletben hozd meg te, miután egyeztettél Aurorával" ("take the decisions in the third slice yourself, after consulting Aurora")). The reviewer's points are built into the sections below; 18.13 lists them.*

### 18.1 Scope

- `init` and `init --update` (chapter 6): the settings file, the generated files, the record of what was generated, the mailbox's `README.md`, and the line for the repository's instruction file.
- The templates: English, without names, embedded in the tool (chapter 8): `protocol.md`, `requester.md`, `reviewer.md`, and the two kits, `claude-code` (the requester's) and `codex` (the reviewer's, with the Codex turn's life cycle).
- The README: `init`, its lines, the files it writes.
- Not in it: the packaging (slice 4); running `init` in the code-review repository (slice 5, the switch-over, with its live trial at Zoltán's request).

### 18.2 What the generated files replace

The code-review repository runs the protocol today with two scripts, a Claude Code command and three documents. Each of their rules has a home in the tool, in a template, or stays in the repository; nothing is dropped silently. Slice 5 deletes the scripts and points the documents to the generated files.

| Today | After the switch-over |
| --- | --- |
| The requester's watcher script: `--minutes` (the watch), `--next`, `--read`, `--status`, `--wait`; its `NEW`, `TIMEOUT`, `FAILED` lines; `REVIEW_DIR`, `REVIEW_STATE` | The tool: `watch --minutes 30 --replace`, `next` (rarely needed: `send` numbers the letter), `read`, `status`, `wait` and `send --wait`; its lines (chapter 6); `FORGE_INTERCOM_MAILBOX`; the state in the mailbox's `.intercom/` |
| The reviewer's watcher script: `-ListPending`, `-SendProgress`, `-StartWork <request> -AcknowledgmentText -ProgressText`, `-ReplyTo -ReplyText`, `-TimeoutSeconds`, `-PollMilliseconds`, `-ReviewDirectory`; its working markers; its local mutex | The tool: `pending`, `inbox` (it sends the progress letters itself), `respond --receipt --progress`, `respond --reply`, `inbox --minutes`, `pollMilliseconds`, the mailbox rules; the progress notes; the publish lock |
| The letter headers `Acknowledged-For`, `Progress-For` with `Wait-Until`, `In-Reply-To` | The tool's headers (chapter 4); the deadlines are the tool's (`wait`, `status`, `pending`) |
| The requester's Claude Code command: before a letter `--status` and `QUIET`; start the Monitor for 30 minutes and start it again at every expiry; read a letter on `NEW` and mark it read; the waits of 2 and 20 minutes; the opinion's weight | The `claude-code` kit (the command) and `requester.md`; the waits are `wait`'s |
| The protocol document: the folder and the file names; the requester's letter (kind, branch and worktree, what is asked, the answer requested); the reviewer's answer (verdict; required, suggested, nice to have; the answers); the receipt first, in the request's language; the 20-minute waits; when the reviewer does not answer; the opinion's weight | `protocol.md` (the folder, the names, the kinds, the times, the language rule), `requester.md` (the letter, the waits, `QUIET`, the weight), `reviewer.md` (the receipt first, the answer's shape, reviewing without writing the worktree) |
| The reviewer's operating notes: the components; start-up, processing and recovery in the active Codex turn; reviewing without writing the worktree; the diagnostics; the past reviews' lessons | The `codex` kit (start-up, the turn's life cycle, recovery, diagnostics in the tool's terms); `reviewer.md` (reviewing without writing the worktree); the past reviews' lessons stay in the repository: they are its own |
| The rules of the repository: when the plan and the code go to review; the watcher runs all the time; the branch and merge rules; the measurements and the past faults | Stay in the repository as its thin layer (chapter 8) |
| The absolute worktree path in every letter | `requester.md`'s letter: the reviewer finds the source only from it; the mailbox's path is the tool's (`MAILBOX`) |

### 18.3 The files `init` writes

All paths are relative to the root `init` works in: `--root`, or the root of the worktree it is started in.

| File | Kit | What it holds |
| --- | --- | --- |
| `forge-intercom.json` | always | the settings (18.5); not a generated file |
| `AI/Forge.AI.InterCom/protocol.md` | always | the protocol for both sides: the mailbox, the letters, the kinds and headers, the times, the language rule, `QUIET` |
| `AI/Forge.AI.InterCom/requester.md` | always | the requester's work: when and how to write, `send --wait`, the lines of `wait` and `watch`, reading and marking, `QUIET`, the opinion's weight |
| `AI/Forge.AI.InterCom/reviewer.md` | always | the reviewer's work: the receipt first, the progress text, the review without writing the worktree, the answer's shape, `respond --reply` |
| `.claude/commands/forge-intercom.watch.md` | `claude-code` | the requester's watch under Claude Code's Monitor: 30 minutes, started again at every expiry with `--replace`; what to do on each line |
| `start_codex_intercom.bat` | `codex` | the reviewer's start script for Windows, written with CRLF (chapter 22.10) |
| `AI/Forge.AI.InterCom/codex.md` | `codex` | the reviewer's turn in Codex CLI: start-up (`pending`, then `inbox --replace` kept running in the turn's command session), reading its output at most 5 seconds apart, the receipt as the next action once the language is known, the interim message after a review and the return to the output, `pending` at start, after a break and every minute while the output is quiet, recovery when the inbox exits, the sandbox's writable root (chapter 11, item 4) |
| `AI/Forge.AI.InterCom/init.json` | always | the record of what `init` generated (18.6) |

The two kits are options: `--requester-kit claude-code|none` and `--reviewer-kit codex|none`, by default `claude-code` and `codex`. The record keeps the choice, so `--update` needs no options.

**The folder** `AI/Forge.AI.InterCom/` is fixed (chapter 8); a repository without an `AI/` folder gets one. **The record's name** is `init.json`, not "manifest": the word belongs to the `dotnet tool` manifest (chapter 9).

### 18.4 The templates

- **Embedded resources** in the tool, one per generated file, English, without any name (invariant 1). Every target (`net8.0`, `net10.0`) carries them.
- **Placeholders** `{{requester.id}}`, `{{requester.name}}`, `{{reviewer.id}}`, `{{reviewer.name}}`, and the times from the settings, written for a reader: `{{receiptWindow}}` (from `receiptSeconds`, e.g. "2 minutes"), `{{replyTime}}` (`replyMinutes`), `{{progressLead}}` (`progressLeadSeconds`), `{{progressLimit}}`, `{{stuckTime}}` (`stuckSeconds`). The numbers are rendered, because a model acts better on "within 2 minutes" than on a key's name; each one also names its key, so a reader knows where it comes from. After a change of the settings, `init --update` renders them again (18.6); the header of every generated file says so.
- **No machine path:** the files are committed and read on other machines, so no absolute path goes in. The mailbox is the one `status`, `pending` and every watcher name in their `MAILBOX` line.
- **The header** of a generated file: one HTML comment, `<!-- Generated by forge-intercom init from forge-intercom.json. … -->`, after the front matter where the file needs one (a Claude Code command starts with its YAML front matter).
- **Line endings:** `init` writes LF and UTF-8 without a BOM.
- **The language:** the templates are English; the letters follow the person's language (chapter 2: the requester writes in the language the person addresses it in, the reviewer answers in the request's language). So the language is not a setting: chapter 2, decision 3 names "the language" among the settings, and this rule fulfils it without one.

### 18.5 The settings file

`forge-intercom.json` is the user's file, not a generated one: `init` never overwrites a value in it.

- **Absent:** `init` writes it with `requester.id`, `requester.name`, `reviewer.id`, `reviewer.name` and `mailboxName`, the name resolved by the rules of chapter 5 at that moment, so every later command, and every worktree, uses the same name.
- **Present:** `init` reads it (an invalid file is a wrong call, as for every command), and adds only a missing key among those five (and, since chapter 23, `fallbackReviewer` with the `claude-code` kit). A key given as an option that differs from the file's value is a wrong call: the file decides, and the error says where to change it. A file with comments is not rewritten (rewriting would drop them): a missing key is then a wrong call that names the line to add.
- **Found elsewhere:** without a file at the root, the other commands may read one elsewhere (chapter 5: a parent folder's, or the main checkout's from a worktree of a branch that has none). `init` then writes nothing: a new file at the root would hide that one, with other names and another mailbox. The error names it (the independent review, 18.14).
- **Never baked in:** `mailboxRoot`, and nothing from the `FORGE_INTERCOM_*` environment variables: those are a machine's or a test's, not the repository's, and a local trial must not commit a shorter deadline or another role into the guides (the reviewer, letter 97). The templates render from the file and the code's defaults only; the name rules of chapter 5 decide `mailboxName` without the environment.
- **A name** is one line a template and an output line can carry: a letter or a digit first, then letters, digits, spaces, dots, apostrophes and hyphens, at most 64 characters (the reviewer, letter 97: a line break or a Markdown sign must not break a template). The rule holds for the settings file too, for every command.
- **Names:** `--requester <id>`, `--requester-name <name>`, `--reviewer <id>`, `--reviewer-name <name>`; the ids follow the participant id rule (lower-case letters, digits and hyphens, starting with a letter); a name left out is the id with its first letter in upper case. Chapter 6's signature had the ids only; chapter 11's first switch-over needs the names too.

### 18.6 The record, and `--update`

`AI/Forge.AI.InterCom/init.json` records the tool's version, the kits chosen, and every generated file: its path and the SHA-256 of its normalised text. **Normalised:** decoded as UTF-8, a BOM dropped, every CRLF turned into LF. A file checked out with CRLF on another machine (`core.autocrlf`) thus has the same hash as the LF file `init` wrote.

**Paths in the record** are checked before any write or delete: relative, with forward slashes, without `..` or a root, and one of the paths a kit of this or an earlier version writes. The record is a tracked file anyone can edit; a path outside these is an error, and nothing is written.

**Writing, and an interrupted run** (the reviewer, letter 97: the record written last alone left an interrupted first `init`, and a new kit file, unidentifiable). The record itself is the run's journal:
1. `init` decides every file first (the cases below); a conflict stops the run before any write, the settings and the mailbox's `README.md` included.
2. Before the first change it writes the record with a `next` part: the hash every file will have when the run is done (or "deleted"). The `files` part keeps what was true before.
3. It writes and deletes the files, each atomically (a temporary file beside it and a replacing rename, with the foreign-handle retry of chapter 5).
4. It writes the record again: `files` becomes `next`, and `next` goes. A record whose text on the disk is already the final one, as the hash sees it, is not written again (chapter 21).

A run that finds a `next` part, plain `init` too, finishes the interrupted one: a file whose text has the hash of `next` or of `files` is the tool's; one that matches neither, at a path either part names, is kept (`KEPT`), never overwritten: the interrupted run may have written it, and a person changed it since (built so; the independent review, 18.14, found the plan's earlier "foreign, `CONFLICT`" for a path only `next` names, and the code's choice is the safer one). The journal's `files` part carries every hash the run knows (the old record's, and what the old `next` proved), so a run that finishes an interrupted one, and is interrupted itself, forgets nothing. So an interrupted first `init`, and an interrupted `--update` that added a kit file, are finished, not refused. An I/O failure in step 3 leaves a partial result; the last line says so, and the next run finishes it.

**The physical targets** (the reviewer, letter 97): every path is checked again on the disk, right before its write or delete: no component between the root and the file (the record too) may be a reparse point (a junction or a symbolic link): an allowed name under a linked folder could reach outside the repository. And right before it overwrites or deletes a file, `init` reads its hash again: a file an editor changed after the decision is `KEPT`, not lost; a replacing rename that a foreign handle holds back checks the path and the hash again before every attempt, the settings file its content, the mailbox's `README.md` its hash (the reviewer, letter 105). What is promised is the protection of a change visible at the last check: the check and the rename are two steps, not one atomic swap. The tool's reads share writing and deletion, so they never make an editor's save fail. A file that is not valid UTF-8 is `KEPT` and named.

**Two `init` at once:** a lock bound to the root (a lock file in the system's temporary folder, named by a hash of the root's canonical path, its links resolved, so one checkout reached through a junction gets one lock (the reviewer, letter 105), and the repository gets no extra file; the operating system releases it with the process) makes the second wait for the first, then see its result (`UNCHANGED`). The mailbox's `README.md` is written under the mailbox's publish lock.

**The cases**, each with its line. Before writing anything, `init` decides every file; a conflict stops the whole run, and nothing is written.

| | Situation | What `init` does | Line |
| --- | --- | --- | --- |
| 1 | `init` without a record, no file in the way | writes the settings, every file, then the record | `WROTE <path>` per file |
| 2 | `init` without a record, a target file already there (not matching a `next` hash, and not the text this run would write) | nothing at all (exit 1) | `CONFLICT <path>: it is not a file of forge-intercom init`, then `ERROR …`; a file whose normalised text is exactly the new rendering is taken over as `UNCHANGED`: the same bytes cannot be anyone else's change (the reviewer asked, letter 105, that the taking-over be said) |
| 3 | plain `init` with a finished record (no `next`) | nothing (exit 1) | `ERROR … already initialised; run init --update` |
| 4 | `--update`, the file's text equals the new rendering | nothing to write; the record gets its hash | `UNCHANGED <path>` |
| 5 | `--update`, the file unchanged since the record, the rendering differs | writes the new rendering | `UPDATED <path>` |
| 6 | `--update`, the file changed by hand since the record | keeps it; the record keeps the old hash, so it stays named | `KEPT <path>: changed by hand; delete it and run init --update for the new version` |
| 7 | `--update`, a recorded file deleted | writes it again: the kit needs it; dropping a kit is `--…-kit none` | `WROTE <path>` |
| 8 | `--update`, a file of the kit that the record does not know (a newer version or a kit added), the path free | writes it | `WROTE <path>` |
| 9 | as 8, but the path taken | nothing at all (exit 1) | `CONFLICT <path>: …`, then `ERROR …` |
| 10 | `--update`, a recorded file that no kit writes any more (a newer version, or a kit set to `none`), unchanged | deletes it | `REMOVED <path>` |
| 11 | as 10, but changed by hand | keeps it, and drops it from the record | `KEPT <path>: no longer generated; changed by hand, so left in place` |
| 12 | `--update` without a record | nothing (exit 1) | `ERROR … not initialised; run init` |
| 13 | any run, a record with a `next` part | finishes the interrupted run, as above | the lines of the cases |

A change of the ids or the names in the settings needs no case of its own: every file renders anew, and cases 4–6 apply.

### 18.7 The mailbox's `README.md`

The mailbox lies outside the repository, and every worktree shares it, so the record cannot own its `README.md`. Its own rule:
- `init` and `init --update` create the mailbox if it is not there (the start-up check of chapter 5) and write `README.md` into it if there is none, or replace it if its first line is the tool's marker (`<!-- forge-intercom: mailbox readme -->`) and nothing else: then it is the tool's own.
- A `README.md` without the marker (a person's, or an older protocol's copy) is left alone: `KEPT <mailbox>/README.md: not written by forge-intercom`; a folder in its place too. The README says that the marker makes it the tool's, and that removing the marker hands it to the person (the reviewer, letter 97).
- Its text depends on neither the machine nor the worktree nor the kits (the names and the mailbox's name only), so every checkout writes the same, and the tool writes it only when its text differs.
- Its text: what the folder is, the file names, that the tool writes the letters, and which repository's settings name the mailbox. It is not a letter (its name is not one), so no command reads it.

### 18.8 The line for the instruction file

`init` changes no instruction file of the repository. It prints the line to add, one line:

```text
ADD-LINE <file>: <the line>
```

One line per side whose kit is chosen; a kit set to `none` gets none, so no out-of-date line is offered (the reviewer, letter 97). The lines ask for an action, not only list files: a plain link is not loaded on its own.
- **The reviewer (`codex`):** always into `AGENTS.md`, which Codex reads, even where the repository had only `CLAUDE.md` so far: "Before starting or resuming the review watch for {{requester.name}}'s letters, read `AI/Forge.AI.InterCom/codex.md` and follow its active-turn workflow."
- **The requester (`claude-code`):** into `CLAUDE.md`, or into `AGENTS.md` when `CLAUDE.md` imports it (an `@AGENTS.md` line): "Before writing to {{reviewer.name}} or watching for {{reviewer.name}}'s letters, read `AI/Forge.AI.InterCom/requester.md` and follow it; `/forge-intercom.watch` runs the watch."

When the file already holds the line, `init` says `LINE-PRESENT <file>` instead.

### 18.9 The lines and the exit codes

`MAILBOX <path> (<rule>)` as every command; `SETTINGS <path> written|completed <keys>|unchanged`; per file one of `WROTE`, `UPDATED`, `UNCHANGED`, `KEPT`, `REMOVED`, `CONFLICT`; the mailbox's `README.md` with the same words and its full path; `ADD-LINE` or `LINE-PRESENT`; at the end `INIT done` with the counts. Exit 0 when done; 1 for a wrong call, a conflict or a wrong record (nothing written); 2 when the mailbox cannot be used or a file cannot be written. The README's list of prefixes gets them (invariant 9).

### 18.10 The reviewer's kit: the Codex turn

The kit turns the reviewer's operating notes of today into the tool's terms (18.2), and keeps the life cycle the reviewer measured (chapter 8; letter 70: 24.4 s in an active turn, 259.5 s in a closed one):
1. At start: `pending`, then `inbox` in the active turn's command session, kept running without an end. Not `--replace` as a first step: it would stop an inbox another active turn reads (the reviewer, letter 97). `RUNNING` means another instance runs, and its output is not this turn's: find that session, or decide on a replacement explicitly.
2. The output is read at most 5 seconds apart. A process that runs and a path that is printed prove only that a letter was noticed, not that someone reads it.
3. A `REQUEST` line: open the letter, recognise its language, and as the next action `respond --receipt … --progress …` in that language, within the receipt window. The review comes after the receipt.
4. The review reads the worktree the letter names, writes nothing in it, and keeps a reproduction outside it (`reviewer.md`).
5. `respond --reply`; check the `SENT` line; tell the person the verdict and the letter's number in an interim message; go back to the output.
6. `pending` at start, after a break, and every minute while the output is quiet; an `inbox` that exits: read its last line, run `pending`, and start it again as at start. `--replace` is a decision of its own, for an identified old instance whose output nobody reads. An `acknowledged` request gets no second receipt; for longer work, `respond --renew`.
7. A restricted sandbox (`workspace-write`) needs the mailbox as a writable root; the start-up check shows it when it does not work (chapter 11, item 4).
8. The turn and the inbox run until the person asks them to stop.

Waking a closed turn on its own stays out of the first version (chapter 8).

### 18.11 Tests

- **`init`:** every case of 18.6 on a scratch git layout built from files (as the locator tests do), with `--root` and `FORGE_INTERCOM_MAILBOX`; no test runs `init` in a real repository, and none touches Documents.
- **Interruptions** (the reviewer, letter 97): a run stopped before the first generated file, before a new kit file, before a kit's removal, and before the final record; the next run finishes each.
- **The physical targets:** an allowed name under a linked folder (a junction); a file changed between the decision and the write; two `init` at once in one checkout; a file that is not valid UTF-8.
- **The lines:** the entry files of both CLIs point to the chosen kits; a kit set to `none` leaves no line; the settings' times and names, not the environment's, are rendered; a name with a line break or a Markdown sign is refused.
- **The mailbox's `README.md`:** absent, the tool's, a person's (no marker), a folder in its place.
- **Normalisation:** a generated file turned to CRLF, or given a BOM, is `UNCHANGED`, not `KEPT`.
- **The record:** a path with `..`, a rooted path, and an unknown path are errors before any write.
- **The settings:** absent, complete, missing a key, with comments, an option against the file; the environment's mailbox overrides never written.
- **Drift:** every template renders with no placeholder left; every `dotnet forge-intercom …` command line in a template parses with the tool's own command line (the usage, not a run); every upper-case prefix a template names in backticks is one the code writes (gathered from the sources); the resources are there on both targets.
- **Invariant 1:** the tests use neutral ids (`requester`, `reviewer`, or invented ones); chapter 11's ids appear only at the switch-over.
- **Trials:** the built tool on a scratch repository (a folder with `git init`) and a scratch mailbox: `init`, a hand change, `--update`, a kit set to `none`. Never in a worktree of this repository, never in the code-review repository.

### 18.12 Questions for the reviewer

1. The Codex kit: does a Codex turn pick its instructions up from `AGENTS.md` pointing to `AI/Forge.AI.InterCom/codex.md`, or should the kit live elsewhere? What of the life cycle (18.10) would you change now that the tool's commands replace the script?
2. The cases of 18.6: is one missing or wrong; is "a conflict writes nothing" right for `--update` too?
3. Rendering the times into the files (18.4), or only naming the keys?
4. The mailbox's `README.md` rule (18.7).
5. What of today's reviewer notes must be in the generic kit, and what is the repository's own?

### 18.13 The reviewer's review of the plan (letters 95–97), and the decisions

Her verdict: the division can go. Two points before coding, both taken:
1. **An interrupted run:** the record written last alone could not identify an interrupted first `init` or a new kit file. Of her two contracts, the automatic one is taken, with the record as the journal (its `next` part, 18.6): a run that finds one finishes the interrupted run.
2. **The physical targets:** no reparse point on a write or delete path under the root, the hash read again right before a change, a lock bound to the root, the mailbox's `README.md` under the publish lock (18.6, 18.7).

Her answers, taken: `codex.md` is the right place, but the `AGENTS.md` line must ask for the action, and each CLI needs its own entry line (18.8); the reviewer's start is `pending` then `inbox`, without an automatic `--replace` (18.10); the times rendered from the settings and the defaults, never from the environment, with tests, and names that cannot break a template (18.5); the mailbox `README.md` rule, with the marker's meaning said in it (18.7); the kit's general part and the repository's own part as in 18.2, whose last row names the worktree's path, not the mailbox's.

Decided by Claude on Zoltán's handover (18, status line), after this review.

### 18.14 What was built, and the choices made while building it

**The code:** `Cli/InitCommand.cs` (`init`, `init --update`), `Hosting/Templates.cs` (loading, rendering, the times written for a reader), `Hosting/GeneratedFiles.cs` (the files and the kits, the normalisation and the hash, a path's look on the disk, the link check, the atomic write), `Hosting/InitRecord.cs` (the record and its journal), the templates as embedded resources in `src/Forge.AI.InterCom/Templates/`, the mailbox's `README.md` in `Hosting/Mailbox.cs`, `MailboxLocator.WorktreeRoot`, and the name rule in `Hosting/Settings.cs`.

**Choices the plan did not spell out:**
- `init` takes no `--as`: it works for both sides, so a session's role means nothing to it; the option is a wrong call.
- The root is `--root`, else the top of the git worktree the command starts in, else the start folder itself.
- An unknown placeholder in a template is an error at rendering, and the drift tests render every template: a template cannot ship a `{{…}}` unrendered.
- The times are written for a reader: "2 minutes", "1 minute", "90 seconds", "1.5 seconds".
- The mailbox is resolved, and its start-up check run, after the decisions and before any write: an unusable mailbox (exit 2) writes nothing either.
- The settings file is read again right before its write, as the generated files are: one that changed or appeared meanwhile is a wrong call ("run init again"). A file with trailing commas counts as one with comments: a rewrite would drop them too, and the error says both.
- A recorded path that was absent at the decision (case 7) and has a file when its write comes keeps its recorded hash, so the next run calls the file changed by hand (`KEPT`), not foreign (`CONFLICT`). Found in Claude's own reading before the code review.
- A killed `init`'s temporary files go at the next run, under the root lock, whatever their age: only the tool's names (`<stem><32 hex>.tmp`, 17.11), and only beside this run's paths, whose way from the root was checked for links. The mailbox's `README.md` is written through a temporary file with the stem `readme-`, which the publish lock's cleanup knows.
- A write failure ends with `ERROR init stopped after <n> of <m> changes: … Run init --update to finish it.` (exit 2); the journal stays, so plain `init` finishes it too.
- The root lock waits 30 s; a lock still held then is `BUSY` (exit 2).
- A test reaches the moment between a decision and its change through the tool's context (`ToolContext.BeforeInitChange`); the command never sets it.

**Verified** (2026-12-12 and 13, before the code review):
- 318 tests on `net8.0` and `net10.0` (261 before the slice).
- Mutation checks, all caught (21): conflicts ignored; an owned file not updated; no CRLF normalisation; no BOM normalisation; no check right before a change; links allowed; the journal ignored; plain `init` refusing an interrupted run; the environment rendered; any name allowed; a file with comments rewritten; an option against the file winning; a person's `README.md` replaced; a foreign record path accepted; a line offered for a kit set to `none`; no `LINE-PRESENT`; the requester's line always into `CLAUDE.md`; no root lock; a reappearing recorded file forgotten; the leftover cleanup in every known folder, and none at all. The BOM mutant first did not apply: the source held a raw U+FEFF character, now the escape `'\uFEFF'`.
- The built tool (`net10.0`) on a scratch repository (`git init`, `core.autocrlf=true`, a `CLAUDE.md` with `@AGENTS.md`) and a scratch mailbox: `init --requester asker --reviewer checker --reviewer-name "Checker Bot"` wrote every file, both `ADD-LINE`s named `AGENTS.md`; after a commit, the generated files deleted and checked out again with CRLF, `init --update` said `UNCHANGED` for each; `status` ran with the generated settings. The Documents folder was not touched.

**The independent review** (2026-12-13, a fresh agent briefed with the code and this chapter, not with Claude's conclusions): the reviewer, asked first (letter 98), had run out of her usage limit, so Zoltán asked for the code reviews to go to an independent agent while she is away. Its verdict: no order of events that overwrites or deletes a user's file; two points before the merge, five suggested, three nice to have. All taken, each with a test that fails on the earlier code:
1. **A name or id ending in a line break passed** (required): `$` also matches before a final `\n`, so `--reviewer-name "Bob\n"` wrote a two-line name into the settings, the guides and the `ADD-LINE`. The name and id rules, and the letter name's, end in `\z`; the id's error shows it on one line.
2. **`init` ignored the settings the other commands read** (required): in a worktree of an older branch it wrote a new file with other names and another mailbox name, and rewrote the shared mailbox's `README.md`. Now a wrong call that names the file (18.5).
3. **The journal forgot files** after a run that finished an interrupted one and was interrupted itself: its `files` part now carries every hash the run knows (18.6).
4. **Completing the settings escaped the user's values** (`\u00E1`, `\u0027`): written with the relaxed encoder, as typed.
5. **`codex.md` could delay the inbox:** "work them first. Then start `inbox`" now reads: start `inbox` right after `pending`, then work the open requests.
6. A foreign file at a path only `next` names is `KEPT`, not `CONFLICT`: the plan follows the code (18.6).
7. **A file that stays locked, or a link that appears mid-run,** ended with `MAILBOX-ERROR` or exit 1 after some writes; now with the `ERROR init stopped after <n> of <m> changes` line and exit 2.
8. **`protocol.md` said every command names the mailbox in its first line;** only `status`, `pending`, `watch`, `inbox` and `init` do.
9. **The `extended` stage:** a `REQUEST` line after a progress letter says `extended progress=N`; the guides now say that `acknowledged` or `extended` needs no receipt.
10. **`LINE-PRESENT` ignores how the file wraps the line.**

**The defaults** (Zoltán, 2026-12-13; chapter 2, item 7): `replyMinutes` 10 and `progressLimit` 6. The command tests pin their own times (20 minutes, 3 letters) through the environment, as their timelines were written; the settings tests check the defaults.

**Verified after the review** (2026-12-13): 325 tests on `net8.0` and `net10.0`; 28 mutation checks, all caught (the 21 above, and: the name rule and the id rule with `$`, the settings found elsewhere ignored, the journal copying only the old record, the settings escaped, a locked file bypassing the stopped line, `LINE-PRESENT` exact); the packed tool (`dotnet pack`, a local tool installed from a folder feed, with a scratch NuGet cache) on a scratch repository: `init`, `init --update` (`UNCHANGED` for each file), `status`.

**Fable's review of these fixes** (2026-12-13; Zoltán, the same night: "amíg Aurora nem elérhető, a codereview-kat Fable ügynökkel végezd" ("while Aurora is unavailable, do the code reviews with a Fable agent")): all nine fixes correct, no order of events that loses a user's file; the journal's `files` part right for every decision kind. One point before the merge, taken: two code comments named a person (invariant 1). Taken as well: for a separate repository below a folder with a settings file, the error and the README name the way out (an empty `{}` settings file of its own); the README's output table and exit codes name the stopped lines; a final record that cannot be written ends with its own stopped line, and the next run finishes it; the count of changes made leaves out the ones kept because the file changed meanwhile; the default's comment says 70 minutes without a renewal, against 80 before; the last 20-minute comments and the last `$` anchor. Found while testing that: `init`'s own waits ignored `FORGE_INTERCOM_STUCK_SECONDS`, because they came from the settings read without the environment; they follow it now, as every command's do, and only the rendering ignores the environment. Left for later: the relaxed encoder still escapes characters outside the BMP (an emoji in `mailboxName`); other watch tests keep a fixed 150 ms wait before a clock step, the same kind of race as the one hardened; a stray `forge-intercom.json` above the temporary folder would fail the `init` tests.

**The flaky watch test, found:** the test of a letter unreadable again failed now and then under the load of both targets. Its message showed the cause: right after the `NEW` line the watcher may still read the letter, and the test's own exclusive handle then failed to open. The test now retries that open; the 90 s step stays, for a watcher that sees the handle late.

**Its check of these** (the same night): nothing blocks the merge. Taken: a record that cannot be written in a run that changed nothing (no journal) asks for the same command again, not for `--update`; the example names in a comment and a test became neutral text; the test that locks the record runs on Windows only, like the junction tests.

**Verified after it:** 328 tests on `net8.0` and `net10.0`; 32 mutation checks, all caught (also: the final record outside the stopped line, a kept file counted as a change made, the run's waits without the environment).

**The reviewer's code review** (letters 98 and 105, 2026-12-13; she read `5be647b..8bdd58a`, and checked the merged `ebebacc` because the worktree was gone by then): the division and the corrected Codex kit can be used; the journal's and the start-up's gaps were closed by the fixes above. One point required, taken on branch `slice3-guards`: **the check before a replacing rename must be repeated before every attempt.** The rename was retried for up to `stuckSeconds` without looking at the target again, so an editor's save while a foreign handle held the rename back could be overwritten; the same for the settings file and the mailbox's `README.md` (whose owner's marker was read only once). Now every attempt first checks the path and the expected state (18.6), and a change ends as `KEPT` (the settings: a wrong call, "changed while init ran"). Her three suggestions, taken: the taking-over of a file identical to the new rendering is said in 18.6, case 2; a failure at the mailbox's `README.md`, after the repository is done, says so: `ERROR init set the repository up, but not the mailbox's README.md: … Run init --update to finish it.`; the root lock is named by the canonical path. Found while testing them: the tool's reads (`File.ReadAllText`, `File.ReadAllBytes`) did not share writing, so an editor's save in that moment failed; they share writing and deletion now. The tests stage her case: a foreign handle holds the rename, an "editor" saves once init's temporary file is there (after the check right before the change), and lets go 50 ms later; a save and a release in the same instant fall between the check and the rename, the gap the check does not promise to close (measured: the test editor's 60 ms delay and the retry's 15 ms fire on the same timer tick, so without the 50 ms the README test hit that gap in about two runs of five).

**Verified after it:** 333 tests on `net8.0` and `net10.0` (three runs); the three new guard tests 30 runs in a row; the mutants of a replace without the guard, a settings guard that always passes, the README's guard ignored, the README's failure without its line, and the root lock by its written path, all caught.

**Her re-check** (letters 109 and 111, 2026-12-13; she read `ebebacc..7ca1eb4`): the required point is closed, and from a review's point of view the branch may be merged; the gap between the check and the rename does not refute the fix, since 18.6 promises no atomic swap. One small point, taken: the mailbox's `README.md` was the tool's when its text only started with the marker (`StartsWith`), so a person's first line that began with it was taken over; now its whole first line must be the marker, and anything else is a person's (`KEPT`). Verified: 334 tests on `net8.0` and `net10.0`; the mutant of the old rule caught.

## 19. Slice 4: the packaging, the local package source and the README (plan, 2026-12-13)

*Status: built (19.10), the reviewer's code review taken (19.11), for Zoltán's review; the plan reviewed (letters 116–118, 19.9) and decided (19.8). Zoltán started it on 2026-12-13 ("folytasd kérlek" ("please go on"), after slice 3's guards were merged).*

### 19.1 Scope

- The package's metadata and contents, a release build without the machine's paths, and the version scheme.
- A script that packs the tool, checks the package and tries it as an installed tool, in scratch folders only (19.5); it is also the release step.
- The local package source: where the packages go, and how a repository installs a version that is not on nuget.org (19.4).
- The README: the installation from nuget.org and from a folder, the upgrade, the requirements, the status and the roadmap; `AGENTS.md`: the release steps.
- Not in it: publishing on nuget.org and tagging (the maintainer's); the switch-over (slice 5); Linux and macOS; a CI pipeline.

### 19.2 What is there, and what is missing

`dotnet pack` already makes a working tool package (measured on 2026-12-13 with `0.1.0-trial.1213b`: installed as a local tool from a folder, `init`, `init --update` all `UNCHANGED`, `status` `OK`). Its contents: `tools/net8.0/any` and `tools/net10.0/any` (the dll, the pdb, the XML documentation, `deps.json`, `runtimeconfig.json` with `rollForward` `Major`, `DotnetToolSettings.xml`), `README.md`, `logo.png`; the nuspec has the id, the version, the title, the authors, the licence expression, the icon, the readme, the description, the copyright, the tags, the `DotnetTool` package type, and `repository` with the commit only.

Missing:

1. **The project and repository URLs:** the nuspec's `repository` has no URL, and there is no `projectUrl`. `Forge.Next.LocalWebShell` sets `PackageProjectUrl`, `RepositoryUrl` and `RepositoryType`; the same here, `https://github.com/JZO001/Forge.AI.InterCom`, which the README's links already use.
2. **The machine's paths:** a local `dotnet pack` writes the worktree's path into the dll's pdb path (measured: the trial's dll names `C:\Src\Forge.AI.InterCom-slice3-init\src\…\Forge.AI.InterCom.pdb`) and, by the portable PDB format, into the pdb's document names, which it stores in parts, so a text search does not find them. A release build sets `ContinuousIntegrationBuild=true`, so the paths become `/_/` (the SDK's Source Link maps them to the repository and the commit).
3. **The XML documentation** ships twice (108 KB each) and nothing reads it: a tool has no API consumers. Proposal: leave it out of the package (`GenerateDocumentationFile` stays for the analysers). The pdb stays, path-mapped: 60 KB, and a debugger or a stack trace of an unexpected failure needs it.
4. **Release notes:** `PackageReleaseNotes` with a short text per version.
5. **The version:** `Version` is fixed at `0.1.0`. It becomes `VersionPrefix` `0.1.0`, and a local build adds a `VersionSuffix` (19.3).

### 19.3 The version scheme

- A release is `VersionPrefix` alone: `0.1.0`, then `0.1.1`, `0.2.0`; the maintainer raises it before a release, as in `Forge.Next.LocalWebShell`.
- **A local build never carries a release's number** (measured on 2026-12-13): NuGet keeps every package in the global packages folder by its id and version, and `dotnet tool` also keeps a per-user resolver cache (`%USERPROFILE%\.dotnet\toolResolverCache`) from a tool's version to the dll it found. A re-packed `0.1.0` replaces neither, so a repository pinned to `0.1.0` would go on running the old bits. The measurement found exactly this: an earlier trial had left a resolver entry for `0.1.0` that pointed into a scratch folder, and `dotnet tool run` ran that build with an empty package folder and no source (the entry, made by the trials, was removed). So a local build is `0.1.0-local.<n>`, and every trial runs with its own `NUGET_PACKAGES` and `DOTNET_CLI_HOME`.
- The `init` record keeps the tool's version without the commit (`0.1.0-local.3`), as today.

### 19.4 The local package source

**Measured on 2026-12-13**, with an empty package folder and an empty resolver cache: `dotnet tool restore` of a version that is only in a local folder fails ("not found in NuGet feeds"); with `--add-source <folder>` it restores; afterwards it restores in any other folder from the global packages folder, without a source; once that folder is cleared, it fails again. So a repository that pins a local version works on one machine without a `nuget.config`, after one install with `--add-source`, until the package folder is cleared; every worktree's `dotnet tool restore` finds it there.

**Where the packages go** (decided, 19.8, 1): the script builds in a worktree (the main checkout is not built in), and puts the package into **the main checkout's `artifacts/`** (ignored by git), as `Forge.Next.LocalWebShell` does: a package of about 300 KB does not stall the MEGA sync, only a built tree does. The maintainer publishes from there.

**A repository that installs a local version** (slice 5) does not rely on the cache alone (the reviewer, letter 118): its instructions name the feed, and `dotnet tool restore --add-source <the feed>` restores the pinned version in a new worktree or after the package folder was cleared. Where the feed is missing, the README's commands say what to do next (pack it, or install the published version).

### 19.5 The script: `tools/pack.ps1`

PowerShell 7, run from a worktree: `pwsh tools/pack.ps1 [-Suffix local.<n>] [-Output <folder>]`. `-Suffix` must have the shape `local.<n>`, `n` a whole number from 1. Without `-Suffix` it is a release: the working tree must be clean, untracked files included, because the nuspec records the commit, and the recorded commit must be `HEAD`. `-Output` defaults to the main checkout's `artifacts/`. Every step prints one line with a fixed prefix, naming the SDK, the asset and the feed it used, but no path outside its own scratch folder; the first failure stops it with exit code 1.

1. **Pack:** `dotnet pack src/Forge.AI.InterCom -c Release -p:ContinuousIntegrationBuild=true [-p:VersionSuffix=…] --artifacts-path <scratch> --disable-build-servers` into a scratch folder, with a package folder, a CLI home and an HTTP cache of its own (the reviewer, letter 121); a file the build writes into the worktree's `bin` or `obj` stops it. The version properties MSBuild would read from the environment (`Version`, `VersionSuffix` and the like) are removed first, and the package's version must be the project's `VersionPrefix`, with the suffix for a local build.
2. **Contents:** exactly the expected entries (19.2, without the XML documentation); the nuspec's id, version, licence, readme, icon, project URL, repository URL and commit (`HEAD`), and package type; `rollForward` `Major` in both `runtimeconfig.json`.
3. **No machine path:** in each dll the CodeView debug entry's pdb path (read with `PEReader`; in the trial package it named the worktree) is under a mapped root, `/_/` (the repository) or `/_1/` (the scratch build output), and the dll contains neither the worktree's path nor the user profile's path as UTF-8 or UTF-16; in each pdb, read with `System.Reflection.Metadata`, every document name is under a mapped root, and the Source Link record maps `/_/` to the repository's URL at `HEAD`.
4. **No name** (invariant 1): none of the words in `FORGE_INTERCOM_FORBIDDEN_WORDS` appears in the nuspec, the README, any other text entry, the dlls (string literals are UTF-16, the embedded templates UTF-8), or the pdbs (document names, Source Link record). The repository's URL and commit are allowed, and checked against the build's own; the author metadata, the invariant's exception, is left out only where it is metadata: the nuspec's `authors`, `owners` and `copyright` and the core properties' `dc:creator`, read as XML (the reviewer, letter 121). The list is the maintainer's and is never written into this repository, because it would itself break the invariant, and the script never prints it. For a local build a missing or empty list is one `SKIPPED` line; **for a release it stops the script** (the reviewer, letter 118).
5. **Isolated,** and proven so (the reviewer, letter 118): every child process gets a scratch `NUGET_PACKAGES`, `DOTNET_CLI_HOME`, `DOTNET_CLI_TELEMETRY_OPTOUT=1`, a scratch tool manifest and a scratch `NuGet.Config` with `<clear />` and the scratch feed only, and `FORGE_INTERCOM_MAILBOX_ROOT` under the scratch folder. After the installation the script checks that the resolver entry was written under the scratch CLI home and points into the scratch package folder, that the dll it points to has the hash of the dll in the package it just made, and that the user's own resolver cache has no entry for the tool, or the one it had before, unchanged. Measured while planning (2026-12-13, SDK 11.0.101): with `DOTNET_CLI_HOME` set, the resolver entry went under the scratch home, and the user's own cache got none. At the end, a fingerprint of the user's package folder, CLI home, resolver cache and HTTP cache, taken before the first `dotnet` call, must be unchanged.
6. **The short commands, installed as a local tool:** `init`, `init --update` (every line `UNCHANGED`), `status` (`OK`, the mailbox under the scratch root), and one round: `send` a draft, `respond --receipt`, `respond --reply`, `wait` → `REPLY`.
7. **The watchers, as processes** (the reviewer, letter 118), with short times (`FORGE_INTERCOM_RECEIPT_SECONDS`, `_REPLY_MINUTES`, `_PROGRESS_LEAD_SECONDS`, `_POLL_MILLISECONDS`): the reviewer's `inbox --minutes 2` and the requester's `watch --once --minutes 2` start; once both print `WATCHING`, a request goes out; `inbox` prints `REQUEST` with the request's full path; the receipt goes with a progress text, and the one automatic `PROGRESS` letter is awaited; the reply goes; `watch` prints `NEW` for it and exits, and `wait` says `REPLY`. Every wait has its own deadline; on a failure the script stops only the processes it started, by the handles it holds.
8. **Both targets, and the runtime that ran:** steps 6 and 7 run twice: under the newest SDK (the installed tool runs the `net10.0` asset; measured: the resolver recorded `tools/net10.0/any` for the .NET 11 SDK), and under the newest 8.0 SDK, pinned by a scratch `global.json` (the `net8.0` asset, through a real installation, as the README promises from SDK 8). The script reads which dll and which runtime started from the running `inbox` (19.10): the dll's whole path must be the one the scratch resolver selected, and its hash the packed asset's (the reviewer, letter 121); it prints the asset and the runtime. **The roll-forward of chapter 9** is measured on its own: a scratch host with only the newest runtime (copied from the machine's .NET folder, `DOTNET_ROOT` on it, no multi-level lookup) runs the `net8.0` asset's `status`; the README claims only what this shows (the reviewer, letter 118).
9. **Into the feed, last:** only after every step passed is the package copied into the output folder, under a temporary name no NuGet client reads, and renamed without overwriting; an existing file of the same name stops it (a version number carries one content).

The scratch folders are removed at the end, also after a failure. The script never writes the user's own package folder, CLI home, resolver cache, HTTP cache, PATH or Documents (step 5 checks them; the PATH since chapter 29).

### 19.6 The README and `AGENTS.md`

- **Status:** "0.1.0, the first release"; the README in the package is the one of its commit.
- **Installation:** from nuget.org first, as a local tool (`dotnet new tool-manifest`, `dotnet tool install Forge.AI.InterCom`) and as a global one; then **from a folder** (a build of one's own): `dotnet tool install … --add-source <folder>`, and `dotnet tool restore --add-source <folder>` in a new worktree; why a local build needs a version of its own (19.3); what to do when the folder is missing.
- **Upgrading:** `dotnet tool update Forge.AI.InterCom`, then `dotnet forge-intercom init --update`, which renews the generated files and keeps, and names, those changed by hand.
- **Requirements:** the .NET SDK 8 or later to install and restore the tool (`dotnet tool`; measured by step 8); the runtime claim as step 8 measured it.
- **Roadmap:** "the package on nuget.org" goes; Linux and macOS (measured and tested) and the automatic waking of a closed reviewer turn (chapter 8) stay as the next steps.
- **`AGENTS.md`, the release:** raise `VersionPrefix` and the release notes; commit; set `FORGE_INTERCOM_FORBIDDEN_WORDS`; `pwsh tools/pack.ps1` from a clean worktree; the maintainer publishes the package from the main checkout's `artifacts/` and tags the commit.

### 19.7 Tests

- The unit tests do not change; the script is the package's test (19.5), run before every release and at the end of this slice.
- A mutation-style check of the script itself, once: the XML documentation back in the package, a pack without `ContinuousIntegrationBuild`, a forbidden word put into a template, a release with an empty list, a release with an untracked file, and an existing package of the same name in the output must each stop it at its step, and leave the output untouched.

### 19.8 Zoltán's decisions (2026-12-13)

Zoltán agreed to the three recommendations ("A fenti három ponttal egyetértek" ("I agree with the three points above")); the reviewer recommended the same three (letter 118):

1. The packages go into the main checkout's `artifacts/`.
2. Slice 5 installs a local version (`0.1.0-local.<n>`) from that feed; after the live trial, `0.1.0` goes on nuget.org, and the repository's manifest moves to it in one line. Nothing is public before the live trial, and a fix during the trial costs no published version.
3. The first release is `0.1.0`.

### 19.9 The reviewer's review of the plan (letters 116–118, 2026-12-13)

Verdict: the direction can go. Her required points, taken into 19.5:

1. **Measure the isolation, do not only set the variables:** a scratch `NuGet.Config` with `<clear />` besides the scratch package folder, CLI home and manifest; the resolver entry and the hash of the dll that runs are checked (step 5).
2. **A finite two-sided round of the watchers as processes,** since their at-once `REQUEST` and `NEW` lines are what the live use rests on (step 7).
3. **The name check is required for a release,** never prints the list, covers the nuspec and every text entry, and the pdb's Source Link record; the CodeView path is checked on its own, since that is where the trial package carried the worktree's path (steps 3 and 4).

Her answers: the Codex turn runs as the same user, with the same global packages folder (`C:\Users\…\.nuget\packages`) and no `NUGET_PACKAGES` or `DOTNET_CLI_HOME` override, so it shares the cache with a console started the same way; slice 5 still names the feed for `dotnet tool restore` (19.4). The XML documentation out and the path-mapped pdb in: agreed. The targets: record which asset and runtime ran; a forced run of the `net8.0` asset on a new runtime is a compatibility check, while the automatic roll-forward without an 8.0 runtime needs a separate host set, and an installation with the 8.0 SDK if the README promises it (step 8). Her suggestions, taken: the package reaches the output only after every check, never overwriting; the clean-tree check counts untracked files and the nuspec's commit must be `HEAD`; the suffix's shape is checked; each step names its SDK, asset and feed; the README's commands say what to do when the local feed is missing.

### 19.10 What was built, and what it measured

`e7c44fe`: the project file (`VersionPrefix`, the project and repository URLs, `RepositoryType`, release notes, `PublishDocumentationFile` off) and `tools/pack.ps1`, as 19.5 describes it; then the README (status, installation, upgrading, from a folder, requirements, roadmap) and `AGENTS.md` (the script in the layout and the checks before a hand-over, the versions, the release steps).

Choices made while building it:

- **The package's metadata is the invariant's exception in the name check too:** the nuspec's `authors`, `owners` and `copyright`, and the core properties' `dc:creator`, are left out of the scan, as `Directory.Build.props` is the exception in invariant 1. Everything else in every entry is scanned, the core properties included.
- **The asset and the runtime that ran** are read from the running `inbox`: the tool process is found among the processes the script started by its command line (the dll's path), and the runtime by the folder of its `coreclr.dll` module. A managed dll is not a module the system lists, so the command line is the reliable sign.
- **The README until the release on nuget.org** (19.8, 2): its status and installation say that 0.1.0 is not on nuget.org yet and point to the installation from a folder; the first step of the release in `AGENTS.md` removes those lines. The release is packed from a detached worktree at `main`'s commit, after the merge.
- **Removing a variable:** PowerShell passes `$null` to a .NET string parameter as an empty string, so `SetEnvironmentVariable(name, $null)` left the trial's times set, empty, and the next target's `init` stopped on `FORGE_INTERCOM_RECEIPT_SECONDS=''`; the script removes a variable with `[NullString]::Value`.

**Measured** (2026-12-13, 23 s a run): the .NET 11 SDK ran `tools/net10.0/any` on runtime 10.0.16; the 8.0.428 SDK ran `tools/net8.0/any` on 8.0.34; the 9.0.321 SDK, pinned by hand in a scratch repository, installed `tools/net8.0/any` too, so the script expects `net10.0` only from the 10 SDK on; on the scratch host with runtime 11.0.1 alone the `net8.0` asset rolled forward from 8.0.0 to 11.0.1 (the host's trace says so). The user's resolver cache, global packages folder and Documents stayed untouched. A release run (no suffix, a clean tree, the forbidden words set) passed into a scratch folder.

**Verified:** 334 tests on `net8.0` and `net10.0`; the script's own mutation checks (19.7) all stopped it at their step with the output untouched: a release without the word list, a release with an untracked file, the XML documentation back in, a pack without `ContinuousIntegrationBuild` (the CodeView path), a forbidden word in a template, in a C# constant, and in the README (any case), and a package of the same name already in the output.

### 19.11 The reviewer's code review (letters 119–121, 2026-12-13)

Verdict: it can go with fixes; the multi-process round, the two SDKs and the separate roll-forward host are right, but in three places the script proved less than its output said. Taken, in `f070d5e`:

1. **The build ran before the isolation was set,** with the user's package folder and CLI home, and built into the worktree's `bin` and `obj`. Now the build has its own package folder, CLI home and HTTP cache and writes under the scratch folder (`--artifacts-path`, `--disable-build-servers`); a file written into the worktree's `bin` or `obj` stops it; and the user's state is fingerprinted before the first `dotnet` call and compared at the end. The deterministic build maps the scratch build output to `/_1/` (measured: the CodeView path became `/_1/obj/Forge.AI.InterCom/release_net8.0/Forge.AI.InterCom.pdb`), so the path checks accept `/_<n>/`.
2. **The running dll was compared by the part after `tools/` only:** another folder's copy of the asset would have passed. Now by its whole path against the resolver's, and by its hash against the packed asset. The mailbox's prefix check puts a separator after the root, so a sibling folder with a longer name does not pass.
3. **The metadata exception blanked every `<authors>`-like pair in every entry,** so such a pair in the README hid a forbidden word. Now only the nuspec's and the core properties' metadata elements, read as XML.

Her suggestions, taken: the package appears in the feed by a rename without overwriting from a temporary name; the wait for a child's output pipes has its deadline too; the watchers' standard error is read from the start, and `watch --once` must exit with 0; the version must be the project's `VersionPrefix`, and the version properties MSBuild reads from the environment are removed before the build.

**Verified:** the script passes as a local build (33 s) and as a release with the word list; 334 tests. Mutants, each stopping the script at its step with the output untouched: the build pointed at the watched user folders (the fingerprint), the build without `--artifacts-path` (the worktree's `bin`), the watcher's dll swapped for a copy elsewhere with the same relative path, the mailbox root moved to a sibling folder with a longer name, a forbidden word inside an `<authors>` pair in the README, and an exported `Version` with its removal undone; as a control, an exported `Version` with the removal in place passes. The eight earlier mutants (19.10) are caught again. The isolation mutant runs against test folders put in place of the user's, never against the user's own.

## 20. Slice 4b: the requester's fallback reviewer (plan, 2026-12-13)

*Status: built (20.10), the reviewer's code review taken (20.11); the plan reviewed (letters 125–127, 20.9). Zoltán decided the rule on 2026-12-13 for the code-review repository (its D-129) and asked for it in the package too ("ki tudjuk bővíteni a szabályrendszert, ami a csomagba is belekerül" ("can we extend the rules so that they go into the package too")), before slice 5's switch-over.*

### 20.1 The rule

Whenever the requester writes to the reviewer and expects an answer (a plan review, a code review, a question: every request), and

- `wait` ends with `NO-RECEIPT` (no receipt and no answer within the receipt window), or
- `wait` ends with `NO-REPLY` (acknowledged, but the live deadline passed without an answer or a progress letter that would have extended it),

the requester gives the same letter to a **fallback reviewer** named in the settings, and goes on with its answer as it would with the reviewer's. While `status` says `QUIET`, it writes no letter to the reviewer and sends every request straight to the fallback reviewer.

- **The requester's side only** (Zoltán: "ez a szabály csak neked szól, nem Aurorának" ("this rule is for you, not for Aurora")): `reviewer.md` and the reviewer's kit do not change, and neither does the protocol.
- **Not in the mailbox:** every answer there is the reviewer's; the fallback's answer does not close the request (it stays expired, and counts toward `QUIET`, as it should: the reviewer did not answer). The requester tells the person that the answer was the fallback's.
- **A later answer of the reviewer's** is worked in too, weighed with the fallback's.
- **Off by default:** a repository that names no fallback reviewer gets today's guides, byte for byte.
- **Unread letters first** (the reviewer, letter 127): before a `QUIET` sends a request to the fallback, the requester reads every `UNREAD` letter, and runs `status` again if one of them may change the decision; an answer of the reviewer's already known is used, not replaced. A late answer may come as a `NEW` line alone, without a `LATE-RECEIPT` first; it is worked in either way.
- **Only a reviewer that can run here** (the reviewer, letter 127): the fallback is one the requester's environment offers and allows, and it only reads the worktree. If it cannot be started, the requester says so to the person and goes on as without a fallback (for a finished change: the person's review). The fallback's opinion, like the reviewer's, never stands in for the person's approval.

### 20.2 What the tool does, and what it does not

`forge-intercom` is a command-line tool: it cannot start a subagent. It already prints the two signals (`NO-RECEIPT`, `NO-REPLY`) and `QUIET`; the rule lives in the generated guide, rendered from the settings. No command, line or exit code changes.

### 20.3 The setting

`fallbackReviewer` in `forge-intercom.json`: a description of whom to ask and how, e.g. `"a Fable subagent (the Agent tool, model \"fable\")"`. A line break anywhere is refused first (CR, LF, U+0085, U+2028, U+2029: a trim would hide one at either end, the reviewer, letter 130), then spaces and tabs at either end are trimmed; empty, only spaces and tabs, or absent (the default): no fallback. At most 200 characters, no control character and no line or paragraph separator (CR, LF, U+0085, U+2028, U+2029: it goes into Markdown), no `{{` or `}}`; anything else is a wrong settings file, as a wrong value of another key is. It is put into the guide once, as it is: a value is never read as a placeholder.

- The name of a model or a CLI is the receiving repository's choice and lives in its settings file, never in the package (invariant 1). *Changed in chapter 23 (the maintainer, 2026-12-13): `init` writes a default that names a model; invariant 1 itself is unchanged.*
- **No environment override** (question 20.8, 2): the key only shapes the generated guides, and `init` never renders from the environment (18.5); a `FORGE_INTERCOM_FALLBACK_REVIEWER` would be read by nothing. The convention in `AGENTS.md` becomes, in the reviewer's words (letter 127): "Settings used by the live mailbox commands have a `FORGE_INTERCOM_*` override. Settings used only to generate guides are read from the repository settings file."
- `init` does not write the key into a new settings file (it is optional); the README's table and `requester.md`'s header line name it. *Changed in chapter 23: with the `claude-code` kit it writes a default.* After setting it, `init --update` renders the guides again (`UPDATED`, or `KEPT` for a guide changed by hand).

### 20.4 The templates

The renderer knows only placeholders today. Two ways (question 20.8, 1):

- (a) **Sections in the template** (*chosen*, the reviewer agreeing): `{{#fallbackReviewer}}…{{/fallbackReviewer}}` is kept when the value is set, `{{^fallbackReviewer}}…{{/fallbackReviewer}}` when it is empty, as in Mustache. A flat, strict grammar: a section tag stands alone on its line, and the line goes with it; sections do not nest; a close without an open, a close of another name, an open left unclosed and a section of an unknown key are the tool's own fault, as an unknown placeholder is, and so is an unknown placeholder in the branch that is left out. The guide's text stays in the template, where `TemplatesTests` guards it.
- (b) Placeholders whose values are whole sentences, written in code. Simpler, but the guide's text would move into C#.

`requester.md` then says, with the fallback set:

- under "Before writing": with `QUIET`, write no letter to the reviewer, and send the request to the fallback reviewer;
- for `NO-RECEIPT` and `NO-REPLY`: give the same letter to {{fallbackReviewer}}, instead of going on alone;
- a new section, "If {{reviewer.name}} does not answer": what the fallback gets (the letter itself, with the worktree's path, the base commit, the plan or the diff command, the checks run and the questions; the repository's instruction files and `protocol.md`/`reviewer.md`, named, since a subagent reads nothing on its own; that it only reads the worktree), the answer's shape (`reviewer.md`'s: the verdict; required, suggested, nice to have; the answers), that its answer stays out of the mailbox and is reported as the fallback's, and that a later answer of the reviewer's is weighed with it (`LATE-RECEIPT`, then `NEW`).

Without the fallback, the text is today's. The `claude-code` kit does not change: `NO-RECEIPT` and `NO-REPLY` are `wait`'s lines, and the kit points to `requester.md` for what follows; `reviewer.md` and `codex.md` never mention the fallback.

### 20.5 The README and `AGENTS.md`

The settings table gets the row; the requester's part says what the fallback is for, that `init --update` renders the guide after the key is set or removed, and that a `KEPT` guide (changed by hand) keeps its old text until it is deleted; "What it does not do": the tool does not start the fallback reviewer, the requester does. `AGENTS.md`: the convention's new wording (20.3).

### 20.6 Tests

- Settings: the key read and trimmed, its default empty, whitespace only as empty, the wrong values (CR, LF, U+0085, U+2028, U+2029, another control character, more than 200 characters, `{{`, `}}`), and that no environment variable sets it.
- The renderer: a set and an empty value for both kinds of section, a section left open, a section of an unknown key, and a section inside a section, each as specified.
- `init`: with the fallback set, `requester.md` has the section and the changed lines; without it, `requester.md` is byte for byte what the tool wrote before this slice (a copy of that output, `0.1.0` at `fd603ba`, kept as test data); `reviewer.md`, `codex.md`, `protocol.md`, the kit and the mailbox's `README.md` are the same with and without it; setting it later makes `init --update` say `UPDATED AI/Forge.AI.InterCom/requester.md` and nothing else, and removing it again brings the earlier `requester.md` back, byte for byte (the reviewer, letter 127).
- `TemplatesTests`: every section in a template is closed and names a known key.
- The pack script (19.5) passes; a mutant that renders the fallback into `reviewer.md` must fail a test.

### 20.7 The slices

Chapter 12 gets slice 4b between 4 and 5. Slice 5's switch-over sets `fallbackReviewer` in the code-review repository's `forge-intercom.json`, so its D-129 is carried by the generated guide.

### 20.8 Questions for the reviewer

1. Sections in the template (20.4 a) or sentences in code (b)?
2. A settings key without an environment override, and the convention reworded (20.3): any objection?
3. Should `status` (or `wait`'s closing line) say anything about the fallback, or is the guide enough? The plan changes no output line.
4. The fallback's answer outside the mailbox, the request left expired and counting toward `QUIET` (20.1): any concern for the protocol state?

### 20.9 The reviewer's review of the plan (letters 125–127)

Verdict: 4b can be built. Her two required points, taken into 20.1: the unread letters first (before a `QUIET` sends a request to the fallback; a late answer may come as `NEW` alone), and only a fallback the environment offers and allows, read-only, with the earlier branch when it cannot be started, and never in place of the person's approval. Her answers: sections in the template, with a flat, strict grammar whose validator also catches an orphan close, a close of another name and a wrong placeholder in the branch left out; the value put in once; whitespace only as empty, and the output without the fallback byte for byte as before (20.4, 20.6); the key only in the file, with her wording for the convention (20.3); no new output line, the README saying that `init --update` is needed after setting it, and what a `KEPT` guide means (20.5); the fallback's answer outside the mailbox (20.1). Her suggestion, taken: `init --update` with the key set and then removed, the other side's files byte-identical in both steps, and a Unicode line separator among the wrong values (20.6).

### 20.10 What was built

`820ef42`: the setting (`Settings.FallbackReviewer`), the sections in the renderer, the requester's template, and the tests; then the README (the settings row, "If the reviewer does not answer", "What it does not do"), `AGENTS.md` (the settings convention in the reviewer's wording) and chapter 7.

Choices made while building it:

- **The value's sentence stands on a line of its own** in the template (`The fallback reviewer is {{fallbackReviewer}}.`), so a long value does not stretch a wrapped paragraph.
- **The test data** is the `requester.md` that `init` wrote at `fd603ba` with the default names, compared after normalising line ends (a checkout with `core.autocrlf` turns it to CRLF).
- **Two mutants first passed** (nesting allowed, inline tags allowed): the broken templates of the test failed for another reason (a close without an open, or the other half of the inline check). Two cases were added: a section inside one of the same key, and an inline open alone on its line; both mutants are caught now.

**Verified:** 365 tests on `net8.0` and `net10.0`, two runs after a clean build; nine mutants caught (the fallback rendered into the reviewer's guide, the key read from the environment, no trimming, separators allowed, inline tags allowed, the dropped branch's placeholders unchecked, nesting allowed, a word changed in the branch without the fallback, tag lines kept); the pack script passes as a local build.

### 20.11 The reviewer's code review (letters 128–130)

Verdict: with two fixes it can go to Zoltán's review; the rendering and `init --update`'s contract are right. Taken:

1. **A line break at either end slipped through the trim:** `"helper\n"`, `"\u2028helper"` and a value of `"\r\n"` alone passed as one line, because `Trim()` ran before the check. Now line breaks are refused on the value as written, and only spaces and tabs are trimmed after; tests for a leading, a trailing and a lone line break, and for padding of spaces and tabs (a mutant that trims first fails six of them).
2. **`NO-REPLY` in the guide** said "no progress letter moved it", but it also comes when the deadline passes with its extensions; now "no answer by the current deadline, including any extensions".

Her suggestion, taken: the letter asks the reviewer to answer in the mailbox, so the guide tells the requester to have the fallback answer directly, in its reply to the call. **Verified:** 372 tests on `net8.0` and `net10.0` after a clean build.

## 21. An unchanged record is not written again (2026-12-13)

*Status: built, for the reviewer's code review. Zoltán asked for it (2026-12-13) after the code-review repository's switch-over; the plan reviewed (letters 04–06 of the new mailbox).*

**Measured** at the switch-over: in a checkout with `core.autocrlf=true` every generated file is CRLF; `init --update` said `UNCHANGED` for each, but wrote the record again with LF. Its content was the same (the same git blob), yet `git status` showed it changed. The cause: step 5 wrote the final record on every run, also when nothing changed and no journal was written.

**The fix:** before the final record is written, `init` looks at the record on the disk (the link check first, the foreign-handle retry, inside the error handling of the record's write), and compares the hash of its normalised text with that of the final text (`InitRecord.Format()`); equal, it is not written. A journal left by this run or by an interrupted one, another version or another kit makes the texts differ, and the record is written as before. The structure check stays `InitRecord.Read`'s; a field-by-field comparison would need rules of its own for the dictionaries and the omitted fields (the reviewer, letter 06). The mailbox's `README.md` needs nothing: it is written only when its normalised text differs.

**Tests:** a record turned into CRLF with a BOM stays byte for byte after an `--update` that changes nothing; a record of another version is written with this version; an `--update` that changes a file leaves no journal; an interrupted run whose files are all in place (each `UNCHANGED`) still drops its journal (the reviewer, letter 06: this catches a later simplification that decides from the count of changes alone). Mutants: the unconditional write (the first test fails), and a write only after changes (the last test and four others fail).

## 22. The first letter of a session waits for the person's word (plan, 2026-12-13)

*Status: built (22.13), the reviewer's code review taken (22.14) and the fixes checked by her (letters 28–30: "Mehet Zoltán átnézésére" ("it can go to Zoltán's review"); her two wording suggestions taken), for Zoltán's review; the plan reviewed (letters 19–21, 22.9; the start script: letters 22–24 and the fallback reviewer, 22.12). Zoltán decided the rule on 2026-12-13 for the code-review repository ("Fable, ha Aurora nem fut" ("Fable, if Aurora is not running")), and asked for it in the package, so that every repository that uses the tool works so without a separate request ("Én azt akartam, hogy a többi solution, ami érintett, szintén így működjön, külön kérés nélkül" ("I wanted the other affected solutions to work the same way, without a separate request")). He also asked for the reviewer's start script in the package (22.10). Release: 0.1.1.*

### 22.1 Why

**What happened** (2026-12-13, the code-review repository, letter 16 of the new mailbox): in a new session the requester sent a code review on its own, as the guide allows ("then at any time, on any topic"). The reviewer's CLI was not running and the person had not asked for the correspondence. `wait` ended with `NO-RECEIPT` after 2 minutes, the fallback reviewer ran, and the request stayed open, counting toward `QUIET`. The person started the reviewer later; its receipt came as a `LATE-RECEIPT` (letter 17) and its answer as letter 18, so nothing was lost, but the letter was one the person had not asked for.

**Why the rule was not there:** the "no letter until the reviewer runs" rule lived only in the code-review repository's own review document. The package's README ("After a restart", step 3) says "Send nothing before the reviewer's watcher runs", but the requester cannot see that watcher: `status` shows only its own (`WATCH`), and the guide (`requester.md`) has no such step. So every other repository gets the behaviour that went wrong.

### 22.2 The rule (the requester's guide)

**The gate.** In a new session, or after a restart of the CLI or the machine, the gate is closed: the requester writes no letter to the reviewer. If it is not sure whether the gate opened in this session (after a compaction, say), it is closed.

**What opens it** (only a person's or a model's act, never a process's; the reviewer, letter 21):
- the person's word: the reviewer runs, or "write to it";
- a receipt or a final reply of the reviewer's, published in this session after the gate last closed (for example a `LATE-RECEIPT`, then the reply, for an earlier request).

**A progress letter does not open it:** the reviewer's `inbox` writes one on its own for a request already acknowledged, also after its CLI's turn has ended.

**What closes it, and what may open it again** (in this order of strength):

| Event | The gate | Opened again by |
| --- | --- | --- |
| the person says the reviewer has stopped | closed | only a new word of the person's |
| `status` says `QUIET` | closed | as the guide says today: an answer of the reviewer's, or the person's word that it is back; `status` read again before the next letter |
| a request ends with `NO-RECEIPT` | closed | a new receipt or final reply of the reviewer's, or the person's word |
| `NO-REPLY` | stays open | (the reviewer acknowledged: it is there) |

**`status`'s `INBOX` line, right before each letter** (22.3): with the gate open, `INBOX none` stops that letter (not the gate): the requester tells the person that the look saw no inbox of the reviewer's on this machine (the CLI may be started without the watch), and the request goes as with the gate closed. With the gate closed, `INBOX running …` opens nothing: an inbox can outlive its turn, with nobody reading its output; the requester may ask the person.

**With the gate closed, no letter:** with a fallback reviewer set, each request goes straight to it (chapter 20's section, with this case as its third trigger), and the requester tells the person that the answer is the fallback's because the reviewer was not asked; without one, as after `NO-RECEIPT` (a plan goes on as it stands; a finished change goes to the person's review), and the requester tells the person that the reviewer was not asked.

"Write only when you expect an answer" stays; "then at any time, on any topic" becomes "with the gate open, at any time, on any topic". The requester's side only, as chapter 20's rule: `reviewer.md`, `codex.md`, the protocol and the reviewer's commands do not change.

### 22.3 What the tool does: `status` shows the reviewer's inbox

`status` gets one line after `WATCH`, for the reviewer's slot (`.intercom/<reviewer id>/watch.lock`), in the words the reviewer's `pending` already uses for the same slot:

- `INBOX none`: the lock file is not there, or it could be opened;
- `INBOX running pid=… instance=… since=…`: the lock is held and `watch.instance` is readable;
- `INBOX running instance=unknown`: the lock is held, but `watch.instance` is missing or cannot be parsed (the moment a new inbox starts, or a damaged file). Today `WatcherSlot.Running` returns null here, and `status` would print `none`, which is false: the lock is the proof, the instance file only a description. `WatcherSlot` gets a probe that keeps the two apart, and the `WATCH` line and `pending`'s `INBOX` line get the same third form (the reviewer, letter 21: in this slice, in all three places).

What the line means, and what it does not (the reviewer, letter 21):

- **It is a snapshot of one local probe** at the moment of `status`, which the requester runs right before a letter. "Held" means that the lock file could not be opened for reading with full sharing (`FileLock.IsHeld`): a watcher's exclusive handle, or another I/O error on that file; the probe cannot tell the two apart, and the README says so. `none` means the file is absent or opened cleanly at that moment; the operating system releases a dead watcher's lock, so a watcher that died is `none`.
- **Only this machine:** file locks do not travel through a sync client, so for a mailbox shared between machines the line sees only this machine's processes (the tool is documented for a local mailbox).
- **`running` does not say that a model reads the output:** an inbox can outlive its CLI's turn. That is why only a person's or a model's act opens the gate (22.2), and the line only stops a letter.
- **The probe writes nothing and creates no folder:** `ParticipantFolder` only combines paths, and `FileLock.IsHeld` opens an existing file for reading with full sharing; a reviewer folder that is not there means `none`. A test checks that the folder is not created.
- **No other change:** no new command, no change to `send` (it does not refuse without an inbox: the lock is a local snapshot, and the gate lives in the requester's session; the reviewer, letter 21), `wait`, the exit codes or the protocol state. `pending` shows no requester `WATCH` (the reviewer's work does not depend on it).

### 22.4 The templates

`requester.md`, in both branches (with and without the fallback):

- "Before writing" starts with the gate (22.2): what opens it, what does not, the table of what closes it, and the `INBOX` line before each letter; then `status`'s `UNREAD` and `QUIET` lines as today.
- Without the fallback: with the gate closed, go on as after `NO-RECEIPT`, and tell the person that the reviewer was not asked.
- With the fallback: the section "If {{reviewer.name}} does not answer" gets the third trigger ("with the gate closed, see above"); its title becomes "If {{reviewer.name}} is not asked, or does not answer".

The `claude-code` kit, `codex.md`, `reviewer.md`, `protocol.md` and the mailbox's `README.md` do not change.

### 22.5 The README

- "After a restart": step 1 names the start script (22.10); step 3 says that the requester writes only with the gate open, with the same opening signals as the guide (the person's word, a fresh receipt or final reply; not a progress letter), and what `INBOX` shows and does not show.
- The `status` section and the output table: the `INBOX` line, and the `instance=unknown` form of `WATCH`, `INBOX` and `pending`'s `INBOX`.
- The requester's part: the gate. The reviewer's part: the start script.
- "What it does not do": the tool cannot tell whether a model reads the reviewer's inbox, and sees no process on another machine.

`AGENTS.md` does not change.

### 22.6 Tests

- `status`: `INBOX none` without the reviewer's slot; `INBOX running pid=… instance=…` while the reviewer's slot is claimed (`WatcherSlot.ClaimAsync` on the reviewer's folder); `none` again after the slot is released with its instance file left behind; `running instance=unknown` while the lock is held and `watch.instance` is missing, and again when it is damaged (the reviewer, letter 21); the reviewer's folder absent: `none`, and the folder is not created; the line comes right after `WATCH`.
- `WATCH` and `pending`'s `INBOX`: the `instance=unknown` form.
- `init`: `requester.md` with and without the fallback carries the gate. **`TestData/requester.without-fallback.md` is regenerated on purpose:** the byte-for-byte guard of chapter 20 pinned the guide without the fallback to 0.1.0's text, which now changes too; the guard then pins the new text, and the set-then-removed test (20.6) stays. `reviewer.md`, `codex.md`, `protocol.md`, the `claude-code` kit and the mailbox's `README.md` are byte for byte what 0.1.0 wrote.
- `init` and the start script: 22.10.
- `TemplatesTests`: the guide names `INBOX`, a prefix the sources write.
- Mutants: `status` probing its own folder for the `INBOX` line; the held lock without an instance file printed as `none`; the gate left out of the branch without the fallback; a progress letter named as an opening signal.
- **A run of the built tool as real processes** (the convention for a change to the watcher), with `FORGE_INTERCOM_MAILBOX` at a temporary folder: the reviewer's `inbox` in one process, the requester's `status` in another (`INBOX running`); after the inbox ends, `INBOX none`.
- `dotnet test Forge.AI.InterCom.slnx` on both targets after a clean build; `pwsh tools/pack.ps1 -Suffix local.<n>` into a temporary folder.

### 22.7 Version and roll-out

- `VersionPrefix` 0.1.1, `PackageReleaseNotes`: the gate in the requester's guide; `status`'s new `INBOX` line; the `instance=unknown` form of `WATCH` and `INBOX`; the reviewer's start script from `init` (the reviewer, letter 21: the new line and the new form named). The release as in `AGENTS.md`; the maintainer publishes it.
- **After the publication, in each repository that uses the tool,** as a step of its own: the manifest's version, `dotnet tool restore`, `init --update` (`UPDATED AI/Forge.AI.InterCom/requester.md`, `WROTE start_codex_intercom.bat` with the `codex` kit). A hand-made copy of the start script at that path stops `init` (`CONFLICT`, case 9 of 18.6) unless its text is the rendering: it is set aside first (renamed, kept for a comparison; the reviewer, letter 24). A repository whose own instruction files say "at any time" without the gate gets a sentence pointing to the guide's rule; where that sentence is a person's dated decision, the person words it. The code-review repository and the design repository first; the two product repositories with their own steps.

### 22.8 Questions for the reviewer (letter 19)

1. The gate's proof (22.2): the person's word, or a receipt, progress letter or answer published in this session?
2. The `INBOX` line's name and place, and the `instance=unknown` form?
3. Should `pending` show the requester's watch too?
4. Should `send` refuse when `INBOX none`?
5. 0.1.1 or 0.2.0?

### 22.9 The reviewer's review of the plan (letters 19–21)

Verdict: the slice can go, if only a person's or a model's act opens the gate and `INBOX` stands as a snapshot. Her three required points, taken: a progress letter does not open the gate, since the inbox writes it on its own, also after the turn has ended; a receipt or a final reply opens it only if published in this session after the gate last closed (22.2); the order of the events is explicit, with the person's "stopped" the strongest, `QUIET` left by its documented ways with `status` read again, `NO-RECEIPT` reopened by a new receipt or reply, and `INBOX none` stopping one letter (22.2, the table); "`none` is certain" narrowed to one local probe, with the probe's limit said: a held lock and another I/O error on the file read the same, and `instance=unknown` only for a lock seen held (22.3). Her suggestions, taken: the README's restart steps and the guide name the same opening signals (22.5), and a damaged instance file is tested beside a missing one (22.6). Her answers: the person's word, a fresh receipt and a final reply are enough; `INBOX` after `WATCH`, and `instance=unknown` in all three places in this slice; no `WATCH` in `pending`; no refusal in `send`; 0.1.1, with the new line and form in the release notes.

### 22.10 The reviewer's start script (plan, 2026-12-13)

Zoltán asked (2026-12-13) that the start script the reviewer wrote for the code-review repository's root, `start_codex_intercom.bat`, go into the package and land in the repository's root with it. It starts a Codex turn in the repository with a restricted sandbox, the mailbox as an extra writable root, no approval prompts, and a first instruction to start the review watch: chapter 11, item 4's restricted mode, ready to run.

- **Not at install:** a `dotnet tool` package runs nothing and copies nothing when it is installed or restored. `init` writes it, as every other file: a file of the `codex` kit, at the root (`start_codex_intercom.bat`), in the record, updated by `init --update` (18.6's cases: `KEPT` when changed by hand, `CONFLICT` for a foreign file in the way). The roll-out's `init --update` (22.7) puts it in place.
- **CRLF:** `cmd.exe` reads a batch file with LF line ends unreliably (a label or a `^` continuation can break), and the templates are read with LF (`Templates.Load`). `GeneratedFile` gets the line end its file is written with: CRLF for the script, LF for the rest. The record's hash normalises CRLF to LF already (18.6), so the hash and `UNCHANGED` work as for every file. ASCII only.
- **The mailbox's path:** the reviewer's script resolves it in PowerShell from `forge-intercom.json` and the environment, a second copy of part of the locator (chapter 5: no main-checkout fallback, no solution-name default). Two ways (question 22.11, 1):
  - (a) **ask the tool** (*proposed*): run `dotnet forge-intercom pending` in the script's folder, and take the path from its first line, `MAILBOX <path> (<rule>)`; a `MAILBOX-ERROR` or a missing line stops the script with the tool's message. One locator, the tool's; the path is the one the inbox will name in its own `MAILBOX` line.
  - (b) keep the script's resolver, word for word as it runs today.
- **The first instruction:** placeholders only, no name (invariant 1): "Read AI/Forge.AI.InterCom/codex.md, and start the review watch for {{requester.name}}'s letters. Answer the person in the language they write to you in." The script's own line ("Reply to the engineer in his own language") names a role and a gender the package cannot know.
- **Windows only:** the kit gets no shell script for other systems in this slice; the README says so.
- **The README:** "After a restart", step 1, and the reviewer's part name the script; `AGENTS.md` does not change.
- **Tests:** `init` with the `codex` kit writes the script with CRLF and its hash in the record, `--reviewer-kit none` does not, and `--update` after a hand change keeps it (`KEPT`); the rendered text has no `{{`, and names `codex.md`, `--sandbox workspace-write` and `--add-dir`; with (a), a test of the script is not possible without Codex: the trial runs the script's resolver part by hand on a scratch repository (the path it prints equals `pending`'s `MAILBOX` line), and the reviewer starts the script once in the code-review repository after the roll-out. Mutant: the script written with LF.

### 22.11 Questions for the reviewer (the start script)

1. The mailbox's path: ask the tool (a), or keep the script's resolver (b)?
2. The first instruction's wording, with `codex.md` named: anything the Codex turn needs beyond it?
3. The Codex options (`-C`, `--sandbox workspace-write`, `--add-dir`, `--ask-for-approval never`): your script runs with them today; any to change for the package?

### 22.12 The reviews of the start script (letters 22–24, and the fallback reviewer)

Letter 22 had no receipt within the window (`NO-RECEIPT`, 14:09:53Z), so the fallback reviewer (a Fable subagent) reviewed it, by the rule of chapter 20; the reviewer's receipt came late (letter 23) and her answer as letter 24. Both answers taken:

- **The fallback reviewer** (verdict: (a), with two required points). (1) The normalised hash does not protect CRLF: a script checked out with LF has the rendering's hash, so case 4 of 18.6 would say `UNCHANGED` and never mend it. Taken: `DiskFile` carries whether the raw text has a lone LF, and a CRLF file with the rendering's hash but a lone LF is written again (`UPDATED`; it is the tool's own text, so not `KEPT`); the CRLF is put in only when the file is written, the decision's text stays LF; the tests read the raw bytes; the README advises `*.bat text eol=crlf`. (2) "ASCII only" against `{{requester.name}}`, which may hold letters `cmd.exe` would garble in its code page: the script has no placeholder now. Taken from the suggestions: `pushd "%~dp0"`, the parse with a greedy pattern on the `MAILBOX ` line, the tool's lines on stderr when the parse fails, a denied access on the lock file read as held (`FileLock.IsHeld` let an `UnauthorizedAccessException` through; a missing folder, a `DirectoryNotFoundException`, counted as held, now as free), and the guide's `INBOX none` saying what the look saw, not that no inbox runs.
- **The reviewer, letter 24** (verdict: the plan can go, with two required points). (1) A `MAILBOX` line proves only that the mailbox's start-up check passed; `pending` may fail after it, and the draft still started Codex (she reproduced it with stubs: `MAILBOX`, then `MAILBOX-ERROR`, exit 2, and the Codex stub ran). Taken: the script keeps `pending`'s exit code, and on a non-zero one prints the tool's lines on stderr and starts nothing. (2) A trial of the whole script with a stub Codex: taken (22.13). Her suggestions, taken: the roll-out sets a hand-made script aside before `init --update` (22.7); the `INBOX` forms say what the look saw. Her answers: (a); the first instruction "Read AI/Forge.AI.InterCom/codex.md and start the review watch as described there. Use the language of each request for its receipt, progress letters and reply", to which the person's language for the chat was added; the four options stay (checked in Codex CLI 0.177.4's help).

### 22.13 What was built, and what it measured

- `WatcherSlot.Probe` and `SlotLook` replace `Running`: `WATCH`, `INBOX` (in `status`, for the reviewer's slot) and `pending`'s `INBOX` say `none`, `running pid=… instance=… since=…` or `running instance=unknown`.
- The requester's guide: "Before writing" with the gate, its table, and "Right before a letter" with the `INBOX` line; the fallback's section "If … is not asked, or does not answer" with the third trigger.
- `start_codex_intercom.bat`: a template of the `codex` kit, embedded with the `.md` ones, written with CRLF (`GeneratedFile.Crlf`, `GeneratedFiles.WithLineEnds`), ASCII, no placeholder.
- The README (the first letter of a session, `status`, the output table, the window note, "Running it from an AI CLI", "Running the reviewer", "After a restart", "What it does not do", `init`'s table and `--update`), the version 0.1.1 and its release notes.

**Measured:**

- **Encoding, found by the trial:** the first script read the tool's UTF-8 output in the console's code page (852 here) and handed the path back in it; a byte comparison of the stub's log passed, yet as Unicode the path's `ó` reached Codex as `├│` (U+251C U+2502). The script now reads the tool's output as UTF-8 and hands the path back in the console's code page, which `cmd.exe` reads: `ó` arrives as U+00F3. A mutant without the switch gives `├│` again, so the trial sees it.
- **The script trial** (Windows, code page 852; a stub `codex.cmd` first on `PATH`, the built tool behind a `dotnet.cmd` shim, run from another folder, the mailbox under `Mail Box (próba)`): Codex is started in the repository with `-C "<repo>\."`, `--add-dir "<mailbox>"` intact, the four options and the instruction, and the stub's exit code (7) comes back; with a failing `pending` (`MAILBOX`, then `MAILBOX-ERROR`, exit 2) the script prints the tool's lines, exits 1, and starts no Codex.
- **Real processes** (the built tool, a scratch mailbox): `status` says `INBOX none`, `INBOX running pid=… instance=…` while an `inbox --minutes 1` runs in another process (`pending` the same), and `INBOX none` after its `TIMEOUT`.
- **Tests:** 396 on `net8.0` and `net10.0`. Mutants, each caught: `status` probing its own folder for `INBOX` (3 tests fail), a held lock without an instance file said as `none` (4), the progress-letter sentence left out of the gate (4), the script written with LF (8), an LF script taken as unchanged (1).

### 22.14 The reviewer's code review (letters 25–27)

Verdict: the slice can go with two fixes. Taken:

1. **Letters outside the console's code page were still lost:** the script read the tool's UTF-8 correctly, but handed the path to `for /f` in the console's code page; she ran it with a mailbox under `C:\Mail Box (日本)` on code page 852, and Codex got `??` for the two letters, and was started with a wrong writable root. Now one PowerShell call finds the mailbox and starts Codex (`Get-Command codex -CommandType Application`, then `& $codex.Source … --add-dir $mailbox …`); no `for /f`, no path through a code page; a missing Codex is said and nothing starts. **Measured:** the trial (22.13) with a stub that records its arguments as Unicode (a Python script behind `codex.cmd`): `ó` (U+00F3) and `日本` (U+65E5 U+672C) arrive intact; the previous script, run in the same trial as a mutant, loses the CJK letters (`--add-dir` differs) and keeps `ó`, as she found.
2. **The closures' precedence in the guide itself:** the guide now says that the strongest closure in force decides, that the person's "stopped" stays in force until the person reopens the gate, even if a receipt or reply arrives or `QUIET` clears, and that after the person's word that the reviewer is back, a `QUIET` over the same expired requests does not close the gate again, while a newly expired request does (her point on reading `status` again).

Her suggestion, taken: a BOM. The normalised hash drops it, so a CRLF script with a BOM was `UNCHANGED`, and `cmd.exe` stumbles on it. `DiskFile` now carries the raw text (a BOM and CR kept) in place of the lone-LF flag, and a CRLF file whose hash is the rendering's but whose raw text is not the rendering with CRLF is written again (a lone LF, a BOM, mixed line ends alike); a change of content keeps the hash rule, so it stays `KEPT`. Her answers: the two new branches of `IsHeld` fit (a denied access reads as held, which opens nothing; a form of its own only when the requester would act differently); the `UPDATED` for a lone LF is meant.

**Verified:** 397 tests on `net8.0` and `net10.0` after a clean build; six mutants caught (the five above, the raw-text check replacing the LF one, and the precedence sentence left out); the trial as above, and with a failing `pending` no Codex starts.

## 23. A fallback reviewer by default (plan, 2026-12-13)

*Status: planned, for the reviewer's review. Zoltán decided on 2026-12-13, all three of the options he was offered:
"a,b,c is, vigyük default modell névként Fable-t. CodeReview-re szükség van, akkor is, ha külső modell nem elérhető. A
userek szeretik a kész megoldásokat. Ha meg valami nem tetszik nekik, nekiállnak tweak-elni" ("a, b and c too; let's
take Fable as the default model name. A code review is needed even when an outside model is not available. Users like
ready solutions; if something does not suit them, they start tweaking it").*

### 23.1 Why

Chapter 20 left the fallback reviewer off by default: `init` never writes the key, and a repository that names none
gets no fallback. The repositories that use the tool today set it by hand at their switch-over, so for them the rule
holds without a separate request, as the maintainer asked (chapter 22). A new repository set up with `init` gets no
fallback unless someone adds the key by hand, and a request whose reviewer does not answer then goes on without a
second reading. The question came up while a new repository was being prepared.

### 23.2 The change

- **(b) A default with the `claude-code` kit:** when the settings have no `fallbackReviewer` and the requester's kit is
  `claude-code`, `init` writes `a Fable subagent, started with Claude Code's Agent tool and model "fable"` (the value
  the code-review repository uses since its switch-over). With `--requester-kit none` it writes none: the subagent is
  Claude Code's.
- **The kit is resolved once, before the settings are merged** (the reviewer, letter 48): today `init` merges the
  settings first and resolves the kits after (`InitCommand`), in the order option, record, default. The kit then
  decides both the default and the generated files. So `init --update` on a record whose requester kit is `none` keeps
  a missing key missing, and `init --update --requester-kit claude-code` from the same state writes the default and
  renders the guide with it.
- **A key that is missing:** absent, or `null` (as `mailboxName` is treated); `""` is the explicit off, kept as it is.
- **(a) `--fallback-reviewer <text>`:** the value to write instead of the default, with the validation of 20.3 (one
  line, at most 200 characters, no control character, no template braces), checked before anything is written.
  `none` writes an empty value: the explicit "no fallback", which a later `init --update` keeps. Like the participant
  options: the file's value stands; an option against a different value is a wrong call that names the file; the same
  value passes, compared after the file's normalisation (spaces and tabs at either end trimmed, a line break refused:
  `Settings.FallbackReviewerOf`), so a padded value in the file is no conflict. It works with `--update` too, as the
  kit options do, and with `--requester-kit none` as well: the value is written, and it is there if the kit is turned
  on later.
- **(c) The default names the model:** Fable. Chapter 20.3 said that a model's or a CLI's name is the receiving
  repository's choice and lives in its settings file, never in the package; the maintainer decided otherwise for this
  default. Invariant 1 (no personal name, no consuming project's name) is unchanged: a model's name is neither. A
  repository that wants another reviewer, or none, says so with the option or in its file.
- **`init --update` completes the key** like the others (`SETTINGS <path> completed: fallbackReviewer`), so a
  repository without it gets the default on its next update, and `requester.md` is rendered with the fallback's
  sections (`UPDATED`). This is the release's change of behaviour: the release notes say it, and how to switch it off
  (`"fallbackReviewer": ""`, or `--fallback-reviewer none`).
- **The reading default stays empty** (`Settings.FallbackReviewer`): a file without the key, as the commands read it,
  still means no fallback; only `init` writes the default. The commands keep doing what the file says.
- **A file with comments or trailing commas:** as for the other keys, `init` names the key to add by hand and stops
  (18.5); when `fallbackReviewer` is the missing key, the message gives its line as JSON (`"fallbackReviewer": "a Fable
  subagent, … model \"fable\""`), ready to copy, and the file is left byte for byte.
- **Switching it off** (the reviewer, letter 48), in the release notes and the README, as two cases: where the key is
  missing, `--fallback-reviewer none` writes `""`, with `init` at the first setup and with `init --update` in a
  repository set up earlier (plain `init` there, and `--update` without a record, are wrong calls; letter 51);
  where a value is set already (Fable or another), set the key to `""` in the file, then run `init --update`. Deleting
  the key turns the default back on at the next update with the `claude-code` kit. A guide changed by hand (`KEPT`)
  keeps its old text until it is deleted or changed by hand too.

### 23.3 The README

- The settings table: the default of `fallbackReviewer` ("written by `init` with the `claude-code` kit"; empty: none).
- `init`'s usage line and its section: the option, and the key it completes.
- "If the reviewer does not answer": on by default with the `claude-code` kit; how to change it or switch it off (the
  two cases of 23.2), and the settings row's "setting or removing" said again: removing the key no longer switches it
  off.
- "What it does not do" stays: the tool does not start the fallback reviewer.

### 23.4 Tests

- A new settings file with the `claude-code` kit gets the default; with `--requester-kit none`, no key. One test pins
  the exact default text; the other tests use neutral values (the reviewer, letter 48).
- The kit resolved once: an old record with the `none` kit and a missing key stays without it on `init --update`; the
  same state with `--requester-kit claude-code` gets the default and the guide's sections.
- The file's `null`, `""`, a value padded with spaces and tabs, and a raw line break: `null` is missing, `""` is kept,
  a padded value matches the same option, a line break is a wrong call before anything is written.
- `--fallback-reviewer "<text>"` writes the text; `none` writes an empty value; an invalid text is a wrong call, and
  nothing is written.
- An existing value stands; the option against a different value is a wrong call; the same value passes; an existing
  empty value stays empty.
- `--update` on a repository without the key completes it and renders `requester.md` with the fallback's sections
  (`UPDATED`); with an empty value the guide stays without them.
- A file with comments: the key's JSON line is named for a hand edit, copyable with its quotes, and the file stays
  byte for byte.
- The usage line and the README name the option.

### 23.5 Version and roll-out

0.1.2: `VersionPrefix`, and `PackageReleaseNotes` with the default, the option and the change of behaviour. The
repositories that use the tool name the same value already, so their `init --update` reports `SETTINGS … unchanged`,
and their roll-out is the manifest's line. Before packing, the maintainer checks that the forbidden-word list does not
hold the default's model name; the pack would stop on it. The pack's check (`tools/pack.ps1`) looks for each forbidden
word as a case-insensitive part of the package's entries, so the whole default text counts, in the code, the README
and the release notes. Its installed trial checks after the first `init` the settings' value and the guide's sentence
that names the fallback reviewer.

### 23.6 Questions for the reviewer

1. Should `--update` complete the key in an existing repository (a change of behaviour on upgrade), or only a first
   `init`? My recommendation: complete it, as the other keys, and say so in the release notes.
2. `none` written as an empty value, or a separate switch (`--no-fallback-reviewer`)? My recommendation: `none`, as
   the kit options name their off.
3. With `--requester-kit none`, no default: agreed?
4. Should a generated guide change now that the fallback is on by default? My recommendation: no; the requester's
   guide already covers a fallback that cannot be started (20.1, "Only a reviewer that can run here").

### 23.7 The reviewer's review of the plan (letters 46–48)

Verdict: the plan can go to coding with two required points, both taken. (1) Switching it off follows the file's
precedence: the release notes and the README give two cases, a missing key (`--fallback-reviewer none` writes `""`)
and a set one (`""` in the file, then `init --update`), and say that deleting the key turns the default back on
(23.2). (2) The kit is resolved once, before the settings are merged, so the default and the generated files follow
the same kit, with two regression cases on a record whose requester kit is `none` (23.2, 23.4). Her suggestions,
taken: the option compared after the file's normalisation, `null` as missing and `""` as the off, each tested; the
comment error gives the key's JSON line; the old rules marked as changed (chapter 7, 18.5, 20.3); the pack's installed
trial checks the value and the guide's sentence. Her answers: `--update` completes the key, with the release notes;
`none` stored as `""`; no default with the `none` kit, and a recorded value kept across a kit change; no template
change (`requester.md` covers a fallback that cannot be started), the migration naming `KEPT`; a forbidden word that
is a part of the default text would stop the pack, so one test pins the default and the others use neutral values.

### 23.8 What was built

- `InitCommand`: the record read and the kits resolved before the settings are merged; `MergeFallbackReviewer` (the
  file's value stands, `""` too; an option against a different value is a wrong call, compared after
  `Settings.FallbackReviewerOf`; a missing or `null` key gets the option's value, `none` as `""`, else the
  `claude-code` kit's default); the comment error gives each missing top-level key's JSON line. The default is
  `GeneratedFiles.ClaudeCodeFallbackReviewer`. No template changed.
- The README (the status line, "If the reviewer does not answer" with the two ways to switch it off, the settings row,
  `init`'s usage and table), `VersionPrefix` 0.1.2 and its release notes; `tools/pack.ps1`'s installed trial checks
  the value the first `init` writes and the guide's sentence that names it.
- Checked: 415 tests on net8.0 and net10.0 (18 new, four changed to the new default); four mutants caught (the kit
  ignored by the merge, no conflict on a different option, a `null` taken as set, the option compared without the
  file's normalisation); `tools/pack.ps1 -Suffix local.1` passed on both targets with the new check.

### 23.9 The reviewer's review of the code (letters 49–51)

Verdict: the code can go on, with one required point, taken: the README's commands follow the repository's state.
At the first setup the option goes with `init`, in a repository set up earlier (the key absent or `null`) with
`init --update`; plain `init` on a record and `--update` without one are wrong calls, so one line for both cases
misled. Either command takes `none` or the reviewer's text. The release notes say "absent or null" instead of "names
none", since an explicit empty value stays. A new theory pins the second command (`--update` with the option on a
record without the key writes `""` or the trimmed text). Her answers: the kit is resolved once, closed; the comment
error naming the nested keys in its first part is enough, the JSON line helps for the top-level key's quotes; no
other release blocker.

## 24. Two follow-ups: the release's pack call, and a manifest that hides the tool (plan, 2026-12-13)

Asked by the maintainer on 2026-12-13 ("fix the two remarks"), after the 0.1.2 roll-out.

### 24.1 Why

- **The pack script's help** says `-Suffix none` for a release, but the script takes a release only without
  `-Suffix` (`$release = -not $Suffix`): `none` fails with "the suffix must be local.<n>". The releases 0.1.1 and 0.1.2
  were packed without the parameter, as `AGENTS.md`'s release steps say.
- **A manifest that hides the tool.** A tool manifest is `dotnet-tools.json` at the repository's root or
  `.config/dotnet-tools.json`. In each folder the SDK reads `.config/dotnet-tools.json` before `dotnet-tools.json`, and `"isRoot": true` ends the search there. So a `.config` manifest with `"isRoot": true`
  that does not list the tool hides the root one that does: `dotnet tool restore` succeeds, and `dotnet forge-intercom`
  is not found. Measured on 2026-12-13: in a consuming repository's main checkout an ignored, personal `.config`
  manifest (another tool, `"isRoot": true`) hid the root one, while its worktree, without the ignored file, ran the
  tool; in a scratch folder with both manifests `dotnet tool list --local` showed only the `.config` one's tool, and
  both with `"isRoot": false`.

### 24.2 The change

1. **`tools/pack.ps1`:** the help says that a release leaves `-Suffix` out; a wrong suffix's error names both forms
   ("the suffix must be local.<n>, or left out for a release: <value>"). No other change to the script.
2. **A warning line, `MANIFEST-HIDDEN`,** from `init` and `status`:
   - **Where it looks:** the worktree's root and the main checkout (the locator's git layout; once when they are the
     same; the start folder when there is no git). Only these folders: the SDK's walk from a subfolder is not followed.
   - **When:** `<folder>/.config/dotnet-tools.json` has `"isRoot": true` and lists no `forge.ai.intercom` (the id in
     any case), and `<folder>/dotnet-tools.json` lists it; both files of one checkout. A manifest is read as strict
     JSON, with the property names `isRoot` and `tools` in their case, as the SDK reads it: a comment or a trailing
     comma makes the SDK stop with a JSON error, `ISROOT` is no `isRoot`, and a missing `tools` lists nothing (the
     reviewer measured each on SDK 11.0.101, letter 60). A manifest that cannot be read or parsed gives no line.
   - **The line** says what two manifests can show, no more: `MANIFEST-HIDDEN <the .config manifest's path>:
     "isRoot": true hides the forge.ai.intercom entry of <the root manifest's path>; list the tool in this manifest,
     or set "isRoot": false`. Whether `dotnet forge-intercom` fails there is not certain: another package may announce
     a command of that name in the `.config` manifest.
   - **The look never fails a command:** its own read, access and path errors are swallowed; the git layout is the
     locator's (`MailboxLocator.CheckoutRoots`), from the folder the command starts in (`--root` included).
   - **Nothing else changes:** the exit code stays 0, no other line moves; `status` writes it after `INBOX`, `init`
     before `INIT done`. A warning, not a wrong call: the file may be a person's own, and only they decide.
   - **Its limit:** in the checkout where the hiding manifest is, the local tool does not start at all, so the line
     helps from another checkout of the repository (a worktree, as in the measured case) or a global install. The
     README says so, and gives the cure for the error itself.
3. **README:** in "Installation", what to do when `dotnet forge-intercom` is not found after a successful restore:
   `dotnet tool list --local` shows what the folder resolves; listing the tool in the active manifest keeps its search
   boundary, `"isRoot": false` lets the SDK read further manifests too; the output table's `init` and `status` rows.
4. **Version 0.1.3** and its release notes.

### 24.3 Tests

- **The check** (`ToolManifests`, a pure reader over folders): a hiding manifest gives one line with both paths;
  `"isRoot": false`, a `.config` manifest that lists the tool (another case of the id), a root manifest without the
  tool, no `.config` manifest, an invalid one, one with a comment or a trailing comma, and `ISROOT` give none; the
  main checkout seen from a linked worktree (a `.git` file and `commondir`) gives the main checkout's line; the same
  folder twice gives one line.
- **The commands:** `status` and `init` write the line with exit code 0, and nothing new without a hiding manifest;
  `status` with an explicit mailbox keeps its lines and its exit code when the main checkout's git folder cannot be
  read (the reviewer, letter 60).
- **The script:** `pwsh tools/pack.ps1 -Suffix none` stops with the new error before any build; the local pack
  (`-Suffix local.<n>`) passes as before.

### 24.4 Questions for the reviewer

1. `init` and `status` enough (the requester runs `status` before every letter), or the reviewer's `pending` too?
2. Is reading the main checkout's manifests from a worktree right, given that the measured hiding file was ignored by
   git and so only in the main checkout?
3. A warning line with its own prefix, or an existing form?

### 24.5 The reviewer's review of the plan (letters 57–60)

Verdict: the pack script's help and `MANIFEST-HIDDEN` can go to coding, with two required points, both taken: the
manifests read as strict JSON with the property names in their case (24.2; she measured a comment, a trailing comma,
`ISROOT` and a missing `tools` on SDK 11.0.101), and a line that says only that the root manifest's entry is hidden,
with the README naming `dotnet tool list --local` and the two cures (24.2, 24.3). Her suggestions, taken: the
locator's git layout reused, from the command's start folder, the look's own errors swallowed, with a test; a normal
checkout looked at once; no claim about which SDK writes which manifest. Her answers: `init` and `status` are enough
(`pending` runs every minute, and its starter waits for the `MAILBOX` line); reading the main checkout's manifests from
a worktree is right, with both files of one checkout paired and both paths in the line; a prefix of its own is right,
in the output table, with exit code 0.

### 24.6 What was built

- `tools/pack.ps1`: the help says that a release leaves `-Suffix` out; a wrong suffix stops with "the suffix must be
  local.<n>, or left out for a release: <value>" before any build (`-Suffix none` checked).
- `MailboxLocator.CheckoutRoots`: the worktree's root, then the main checkout when it is another folder (compared after
  `Path.GetFullPath`, in any case); the folder itself outside git.
- `ToolManifests`: `HiddenLines(start)` over the checkout roots, each pair within its checkout, its own errors
  swallowed; `HiddenLine(folder)` reads both manifests as strict JSON, `isRoot` and `tools` in their case, the
  package id in any case. `status` writes the lines after `INBOX`, `init` before `INIT done`.
- README: the installation's manifest sentence without an SDK claim, the paragraph for a tool that is not found after
  a successful restore, the output table's `status` and `init` rows; the status line and `VersionPrefix` 0.1.3, with
  its release notes.
- Checked: 439 tests on net8.0 and net10.0 (22 new); eight mutants caught (lenient JSON, `isRoot` in any case, the id
  compared in its case, no main checkout, no dedupe, no catch around the look, `isRoot` ignored, the root manifest not
  required).

### 24.7 The reviewer's code review (letters 64–66)

Verdict: the pack script's help, the line's text and the README's install command are right; two required points on
the manifest reader, both taken:

- **A name that cannot be decoded:** `JsonDocument` accepts `{"isRoot":true,"tools":{"\uD800":{}}}`, but reading the
  property's name throws `InvalidOperationException` (a lone surrogate), which no filter caught, so `status` failed.
  The reader catches it at the JSON's edge; a `status` test with a valid root manifest beside it keeps exit code 0,
  the regular lines and no `MANIFEST-HIDDEN`.
- **A present `tools` of a wrong shape, and its entries:** measured on SDK 11.0.101 with `dotnet tool list --local`
  (exit code 1 for each), the SDK stops on `tools` as an array or null; on an entry that is no object (an unhandled
  exception), empty, without `version` or with a number for it, without `commands`, with none (`[]` reads as
  missing), a string, or a number in it; on `rollForward` as a string; on a name with a lone surrogate; and on the
  manifest itself without `isRoot` ("Missing 'isRoot' entry") or with null, and with `version` 0, 2, a string or
  null. It reads a manifest without `version` or `tools`, a prerelease version, `rollForward` false, an id it does not
  check here (`a b`), and two ids that differ in case. The reader follows that: `isRoot` required, true or false;
  `version` the number 1 when given; `tools` an object when given; every entry an object with a `version` string, a
  non-empty `commands` array of strings and `rollForward` true or false when given; every name decoded, also after
  the tool's own entry. A version's text is not parsed as a NuGet version: that would need a new dependency, and the
  SDK names such an entry itself.

Her suggestions: the two checkouts are compared in any case on Windows and macOS, whose file systems ignore case by
default, and in their case elsewhere (taken, with macOS added). Escaping CR and LF in the line's paths is not taken: no
other line of the tool escapes a path, and a folder name with a line break is no case the tool supports elsewhere.
Her answers: the list of swallowed exceptions is right, the missing one was the name's decoding, handled in the
reader; the README's `--tool-manifest` command is right (she ran it from a local feed on SDK 11.0.101, isolated); with
`--version` the root manifest's version can be kept, and the README now says so; nothing else blocks the release. The
README also names the cases that give no `MANIFEST-HIDDEN` line (invalid JSON, a missing `isRoot`, an entry without
`version` or `commands`), with `dotnet tool list --local` for the SDK's error; her wording, letter 69, which closed
both required points.

Checked: 464 tests on net8.0 and net10.0 (25 new); eight mutants of the reader caught (no catch for the name's
decoding, a `tools` of another shape read as listing nothing, the entries not checked, the names after the tool's own
entry not decoded, `isRoot` not required, `version` not checked, an empty `commands` taken, `rollForward` not checked);
the first `isRoot` mutant lived until a root manifest without `isRoot` got its test row. The case-sensitive path
comparison runs only off Windows and macOS, and is not tested here.

## 25. The wait under a monitor: the receipt is seen (plan, 2026-12-13)

Asked by the maintainer on 2026-12-13, after a case in a repository that uses the tool.

### 25.1 Why

**What happened:** the requester ran `send --wait` as its guide said, "in the background, and act on its last line".
Claude Code tells a background command's end only, so the `RECEIPT` line that came during the run reached nobody, and
the watch does not report it either: it reports no control letter, only a late receipt after `NO-RECEIPT` (chapter
6). The person asked whether the receipt had come; the requester had not known. Its own fix, every line of the wait
under a monitor, went into its local memory, which the weekly account change loses and no other repository sees.

Nothing in the protocol failed. Without a receipt, `wait` would have ended with `NO-RECEIPT` after the receipt window,
and the background command's end would have been noticed; with one, it waits for the reply, at most until the
deadline in force (invariant 8): 10 minutes after the receipt, and 10 more with each progress letter, which the
reviewer's inbox sends on its own (six by default, so up to 70 minutes without a renewal). The guide failed: the lines
between the start and the end are events, and it threw them away, so the person heard nothing for that long.

### 25.2 The change

- `requester.md`, "Sending, and waiting": `send --wait`, and `wait`, run under a monitor that hands over each line
  (in Claude Code the Monitor tool, `timeout_ms` 1800000), not as a background command. On `RECEIPT` and on each
  `PROGRESS` the requester tells the person in a few words, unasked. A wait can outlast its monitor: Claude Code's
  Monitor stops its command after 30 minutes (read: the Monitor tool's description, 2026-12-13), and an answer with
  progress letters may take longer. Then `wait <request>` goes on under a new monitor at once: it decides from the
  publish times, and repeats the `RECEIPT` and `PROGRESS` lines it finds, of which only the new are told.
- After the fallback reviewer's review (25.5): `PROGRESS` moves the deadline and proves nothing about the reviewer's
  reading, since its inbox sends it on its own; `ALSO` is read when it comes; `ERROR` or `MAILBOX-ERROR` ends the wait,
  is told, and the wait starts again only when its cause is gone, so only the monitor's own expiry resumes it; a CLI
  without a monitor runs it in the background and reads its output every few seconds; a repeated `RECEIPT` opens no
  gate, its `sent=` time counts.
- The watch stays as chapter 6 has it. A wait under a monitor already says the receipt; a watch line for it would be a
  second report of the same letter.
- The README, "Running it from an AI CLI": the same.
- No change in the code, the output lines or the settings. The guide stays CLI-neutral: Claude Code's Monitor is named
  as the example, as the README does.

### 25.3 Tests

`TemplatesTests`: the requester's guide, rendered with and without a fallback reviewer, runs the wait under a monitor,
resumes it with `wait <request>`, tells the person about the receipt, says that a progress letter proves nothing about
the reviewer's reading, stops after `ERROR`, counts a repeated receipt by its `sent=` time for the gate, and no longer
says "in the background, and act on its last line"; against the old template the test fails. `TestData/requester.without-fallback.md` changes on purpose, as in 22.6: the guard
of chapter 20 pins the guide without the fallback, and that guide changes in both branches.

### 25.4 Version and roll-out

0.1.3, not published yet: its `PackageReleaseNotes` get a sentence. A repository picks the guide up with that
version's `init --update` (`UPDATED AI/Forge.AI.InterCom/requester.md`, or `KEPT` when changed by hand); a note of the
same rule in an assistant's local memory is no longer needed.

### 25.5 The fallback reviewer's review (2026-12-13)

The reviewer's inbox was not known to run, so the fallback reviewer (a Fable subagent) reviewed the change with the plan
of chapter 26. Verdict: it can go with fixes; the diagnosis, the mechanism, the code facts the guide states (a resumed
`wait` decides from the publish times and repeats its lines; up to 70 minutes; the Monitor's 30 minutes) and the test
data hold. Taken, all of it:

- **Required:** "`PROGRESS` … the reviewer is still at it" contradicted the guide's own gate section, since the inbox
  sends progress letters on its own; and "when the monitor ends" also covered a wait that ended by `ERROR` or
  `MAILBOX-ERROR` (both on stdout), so an agent would restart it without end.
- **Suggested:** `wait <request>`, with the request the `SENT` line named (the usage's word; a receipt's name gives
  `ERROR`); a CLI without a monitor; `ALSO` named as an event; a repeated `RECEIPT` and the gate.
- **Nice to have:** the README's second command marked as the one after an expiry; "within the reply time of the
  receipt's `sent=` time"; a pinned phrase for each new rule.

## 26. When to ask: default occasions for a review (plan, 2026-12-13)

Asked by the maintainer on 2026-12-13, with the occasions below. The precedence of the repository's rules, the general
wording of the checks, the bound on the follow-ups and the exceptions are the assistant's additions, which the
maintainer accepted the same day; the fallback reviewer's review of this plan (26.6) sharpened them.

### 26.1 Why

The requester's guide says how a request goes and leaves when to the repository: "The repository's own rules say when
a review is required; this file says how a request goes." A repository that has just installed the tool has no such
rule, and its people do not know that they should agree one with their assistant: the requester asks only when a
person says so, and the tool does nothing for them. Defaults are a starting point that the repository changes.

### 26.2 The change

**`requester.md`**, a new section "When to ask", right after the introduction, in place of the sentence above. The
sentences that name the fallback reviewer stand in its section, since the guide without one names none (20.6):

> The repository's own rules say when to ask {{reviewer.name}}; a rule of theirs on an occasion replaces that
> default, and the others stay. The defaults:
>
> 1. **A plan**, when it is ready, before the coding starts: a plan you would put before the person goes to
>    {{reviewer.name}} first. If your CLI's mode forbids writing now (a read-only plan mode), show the plan to the
>    person and say that {{reviewer.name}} has not seen it; do not leave the mode to send it.
> 2. **A finished change**, after your own checks (the build, the tests, and the other checks the repository names),
>    before you bring it to the person.
> 3. **A follow-up**, when an answer has required points: fix each, or say why you do not take it, then ask in a new
>    letter whether {{reviewer.name}} takes them as closed. Bring the plan or the change to the person when it does,
>    or when no answer comes: then as `NO-RECEIPT` and `NO-REPLY` say below. At most two follow-ups for a plan or a
>    change, whoever answers them; the required points still open after the second, and a point you did not take that
>    is still held open, go to the person, with both views.
>
> Beyond these, you may ask at any time, on any topic; write only when you expect an answer, and say so in the letter.
>
> Every occasion passes the gate (below): with it closed, no letter is written, and the occasion is handled as the gate
> says. [With a fallback reviewer:] An occasion the fallback reviewer served is served: it does not go to
> {{reviewer.name}} again when the gate opens, unless the person asks.
>
> Not asked by default: a change to comments or prose only, which changes no rule, no instruction and no documented
> behaviour (a typo, a wording fix). A refactoring, a test, a build or a settings change is asked. When unsure, ask;
> when you skip by this rule, tell the person so in a few words. The person's word goes before every default; a word to
> skip the reviews holds for the session, and when you are unsure of it (after a compaction, say), the defaults hold.

- **The repository's rules win, occasion by occasion.** `init --update` rewrites the generated guide (one changed by
  hand is kept, and no longer updated), so a repository changes the occasions in its own instruction files
  (`CLAUDE.md`, `AGENTS.md`), not in the guide. The README says so.
- **Today's first rule of "Before writing"** ("Write only when you expect an answer, and ask for it in the letter;
  with the gate open, at any time, on any topic") becomes the sentence after the list: a permission with its "only",
  not an occasion. The gate (chapter 22) stays in force for every occasion.
- **The letter:** a fourth kind, `follow-up`; the template's **Kind** line becomes `plan review | code review |
  follow-up | question`. A request names the commit the reviewer reads (the head), or says "not committed" and lists
  the files; fixes go on as new commits, with no amend and no rebase, until the follow-ups end. A follow-up quotes each
  required point in a line, as fixed (how) or not taken (why), and gives the diff from the commit the answer read
  (`git -C <worktree> diff <read>..<branch>`): quoted, since the fallback reviewer reads no mailbox, and a compaction
  may have taken its first answer.
- **`reviewer.md`**, "The answer's shape": say which commit you read; required is what must change before it goes to
  the person, all of it in the first answer; the verdict may say that the fixes need no second look, and without it a
  follow-up comes. A follow-up is answered on its required points, each closed or still open, and why; a new required
  point only for what the fix broke, or, under "Found late", for a defect missed before that you would not let go to
  the person. Suggestions keep nothing open. On the requester's side a found-late point is fixed or goes to the person
  by name, and it starts no follow-up of its own.
- **`protocol.md`**, two-sided as the reviewer reads it: a follow-up is a request like any other and counts toward
  `QUIET` the same way; at most two for a plan or a change; what is open after them goes to the person.
- **The fallback reviewer** (chapters 20 and 23) gets the same occasions and the same follow-up; the count of two is
  per plan or change, whoever answers; its answers stay out of the mailbox, as today.
- **The cost, said aloud.** With the `claude-code` kit's default fallback, while the reviewer does not run, each
  occasion starts a fallback run: up to four for one piece of work (the plan, the change, two follow-ups). Existing
  repositories get this with `init --update` unasked, so the release notes and the README say so, with the way out: a
  repository rule (for example "ask the reviewer only on the person's word").
- **The README**, "How a review round works": a short "When the requester asks" part with the occasions, the
  exceptions, the gate and the precedence of the repository's rules.
- No change in the code, the output lines or the settings.

### 26.3 Tests

- `TemplatesTests`: the requester's guide, with and without a fallback reviewer, names the three occasions, the
  sentence after them, the bound of two follow-ups, the gate's precedence, the exceptions with "when unsure, ask" and
  the told skip, and the per-occasion precedence of the repository's rules; point 3 is pinned in both renders; the
  letter's kinds include `follow-up`; the reviewer's guide says how a follow-up is answered, with "Found late";
  `protocol.md` carries the follow-up's bound.
- The guard of 20.6 holds: `reviewer.md` and `protocol.md` are the same with and without the fallback, and the guide
  without it names none. `TestData/requester.without-fallback.md` changes on purpose again (22.6, 25.3).
- The template guards (placeholders, commands, output prefixes) cover the new text.

### 26.4 Version and roll-out

With chapter 25 in 0.1.3 if that is not published before; otherwise 0.1.4. `PackageReleaseNotes` get a sentence that
also names the cost and the way out. A repository picks it up with `init --update`: `UPDATED` for `requester.md`,
`reviewer.md` and `protocol.md`.

### 26.5 Questions for the reviewer

1. Is two follow-ups the right bound, and the person's decision the right end after it?
2. Is "a change that alters no behaviour and no rule" clear enough for an agent to apply, and narrow enough? A change
   of Markdown alone is not exempt as such: in some repositories a rule lives in Markdown.
3. A follow-up answered on its required points, and on what the fix broke: does it keep a review honest, or can it
   hide a real defect found late?
4. Should the defaults say anything for a repository whose own rules already name the occasions?

### 26.6 The fallback reviewer's review of the plan (2026-12-13)

Verdict: build it with changes. Taken, all of it, as 26.2 now says:

- **Required:** point 3 sent an unanswered follow-up to the person while, with a fallback, the guide sends every
  request to it (now "as `NO-RECEIPT` and `NO-REPLY` say below", the count per plan or change whoever answers, a
  served occasion not sent again, the points quoted); the section never named the gate, and the cost of the defaults
  with the default fallback was unsaid (now both are); the follow-up had no path for a point not taken, and could hide
  a defect found late ("not taken, and why"; "Found late"; all required points in the first answer); the exception was
  a property the agent would certify for itself, also for a refactoring (now enumerated, with "when unsure, ask" and a
  told skip).
- **Suggested:** today's "write only when you expect an answer" kept as a permission with its "only", not an
  occasion; a read-only plan mode; the commit a review read, and fixes as new commits; two lines in `protocol.md`,
  which the reviewer reads; the reviewer may waive the follow-up in its verdict.
- **Nice to have:** point 3 pinned in both renders, the guard of 20.6 tested for `protocol.md` too; a word to skip the
  reviews holds for the session, and the defaults hold when unsure of it.
- **The answers:** two follow-ups, then the person, is right; the exception as first worded was too loose; the
  follow-up rule needed "Found late"; a repository's rule replaces a default occasion by occasion, not the whole list.

**Decided by the maintainer** (2026-12-13), on the one question left open: with the gate closed, a plan goes to the
fallback reviewer too, not only a finished change (chapter 23's words had named code review). A plan review catches
the costly mistakes earliest, and a repository that finds the runs too many says so in a rule.

### 26.7 What was built

- `requester.md`: "When to ask" as 26.2 quotes it; the introduction says the file covers when and how; "Before
  writing" keeps the gate; the letter's kinds and its commit line; a follow-up's lines under the letter; in the
  fallback reviewer's section, the same occasions, plans included, a served occasion, and a follow-up that quotes.
- `reviewer.md`: all required points in the first answer, the commit read, the verdict that waives the follow-up, a
  follow-up's answer with "Found late". `protocol.md`: "Follow-ups", two-sided.
- The README's "When the requester asks", with the cost and the way out; a sentence in the 0.1.3 release notes.
- `TemplatesTests`: the occasions, the bound, the gate, the exception's "when unsure, ask", the letter's kinds and a
  follow-up's lines pinned in both renders; the served occasion in the fallback's; "Found late" and the first answer
  in `reviewer.md`; the bound in `protocol.md`. The test fails against the old templates. The guard of 20.6 holds:
  `reviewer.md` and `protocol.md` render the same with and without the fallback, and the guide without it names none.
  The test data regenerated with the built tool's `init`.
- Checked: 467 tests on net8.0 and net10.0; the local Sonar check; `tools/pack.ps1` in full.

### 26.8 The fallback reviewer's code review (2026-12-14)

The reviewer was out until 23:50Z (the maintainer's word), so the code review of `1e107b7` went to the fallback
reviewer (a Fable subagent). Verdict: it can go with one fix, which needs no second look. Taken, all of it:

- **Required:** after the fallback reviewer's answer with required points, the guide did not say who gets the
  follow-up once the gate opens, nor how one handed on after `NO-RECEIPT` counts. Now: a follow-up goes to whoever the
  gate gives at the time; to the reviewer it says that the answer it follows was given outside the mailbox, and quotes
  that answer's points; one handed on is the same follow-up, and counts once. Pinned.
- **Suggested:** more of the fallback reviewer's half pinned (the maintainer's decision of 26.6 on plans, an answer
  without a letter number), and three sentences of `reviewer.md` and `protocol.md` (the waived second look, suggestions
  keep nothing open, a follow-up counts toward `QUIET`); the README's exception keeps its qualifier ("which changes no
  rule, no instruction and no documented behaviour"); a late answer of the reviewer's on a served occasion starts its
  follow-up within the same count of two.
- **Nice to have:** the fallback reviewer gets the commit to read too; "replaces the default for it"; point 3 says
  plainly that a follow-up without an answer ends with the person; `NO-REPLY` without a fallback, and a fallback that
  cannot start, bring a plan to the person as it stands (an agent could read "go on with it" as "start coding").
- **Checked:** 467 tests on `net8.0` and `net10.0`; the test fails against the template before the fix; the test data
  regenerated with the built tool's `init` (the guide without a fallback changed in point 3 and `NO-REPLY`), and it
  still names no fallback.

## 27. Waking the reviewer after its usage limit (plan, 2026-12-13)

Asked by the maintainer on 2026-12-13. Both AI CLIs stop when they reach their usage limit, and after the reset neither
starts again on its own: the person has to write to them, and at night the work stops until the morning. A rule that
asks the person when the reviewer's inbox runs again with the gate closed was rejected for the same reason: it stops
autonomous work while nobody is at the machine.

### 27.1 What happened

Read from the reviewer's Codex session logs on this machine (Codex CLI 0.177.3, the interactive window, in a
repository that uses the tool):

- **A night lost:** the turn stopped at 2026-12-12T23:02:55Z; its 5-hour window reset at 2026-12-13T00:54:58Z; the next
  input came from the person at 08:03Z, seven hours after the reset.
- **What a stop looks like** (the stop at 2026-12-13T11:52:47Z): the 5-hour window (`primary`, `window_minutes` 300)
  reached `used_percent` 100.0 at 11:46:35Z, with `resets_at` 13:03:20Z; the turn went on for six minutes on the
  plan's credits; then one `token_count` with `limit_id` `premium`, both windows `null` and `rate_limit_reached_type`
  `workspace_member_credits_depleted`, and the turn ended: `task_complete` with `error.codex_error_info`
  `usage_limit_exceeded` ("Your workspace is out of credits. …"). The event that ends the turn carries no reset time;
  the last `codex` entry before it does.
- **A refused turn is cheap:** a turn started at the limit (another session, 2026-12-13T12:43:48Z) was refused in
  877 ms, with no token count (`info: null`).

The requester (Claude Code) shows the same symptom, the maintainer says.

### 27.2 What each side offers

**Codex CLI** (0.177.4, its help and its logs, 2026-12-13):

- **The session log:** `$CODEX_HOME/sessions/YYYY/MM/DD/rollout-<time>-<session id>.jsonl` (`CODEX_HOME` is `~/.codex`
  by default). Every `event_msg` of type `token_count` carries `rate_limits`: `limit_id`, `primary` and `secondary`
  (each with `used_percent`, `window_minutes` 300 or 10080, and `resets_at` in Unix seconds), and
  `rate_limit_reached_type`. It is Codex's internal format, not documented: a version may change it.
- **`codex exec [PROMPT]`** runs a turn without a window. `--json` prints its events as JSONL (the binary carries
  `thread.started` and `turn.failed`); `-C`, `--sandbox` and `--add-dir` are there as in the interactive start;
  `--ask-for-approval` is not.
- **`codex exec resume <session id> [PROMPT]`** continues a session with a new message. Its help lists no `-C`,
  `--sandbox` or `--add-dir`. The reviewer tried it (letter 03): after `resume` the three are errors; the parent's,
  before `resume`, are parsed, and the tagged source passes the directory and the writable roots on. A resumed session
  under Windows' sandbox is not measured.
- **What `exec` does without a person** (the reviewer, from the 0.177.4 source, letter 03): it turns down a request
  for approval (a command, a file change) and `request_user_input`, and cancels an MCP elicitation; the model may still
  end its turn on a question. In `--json`, `turn.failed` carries the error's message, not its code: the code
  (`usage_limit_exceeded`) is in the session log only.
- **The interactive window** takes no input from outside: a script cannot type into it reliably, and an `exec resume`
  of its session would be a second writer of one session, which the window does not see.

**Claude Code** (2.1.346; its documentation, and the names checked in the installed binary):

- **`autoContinueAtUsageLimit`** (since 2.1.234; on by default for a subscription; in `/config`): an open interactive
  session goes on by itself after the reset. Not for `claude -p` or a background session; it stops after three
  continuations; when the computer slept across the reset for more than about 30 minutes, the session says "Your usage
  limit has reset" and waits for Enter. The binary carries the setting and its events (`quota_auto_resume_fired`,
  `quota_auto_resume_stale`, `quota_auto_resume_disabled`, …).
- **`CLAUDE_CODE_RETRY_WATCHDOG`** and its `_USAGE_LIMIT_RECHECK_MS`, `_MAX_USAGE_LIMIT_WAIT_MS` and `_SCOPE` keys are
  in the binary; the documentation names it for unattended sessions and leaves its scope unclear. Not tried.

So the requester needs no script of ours, only its CLI's setting and a computer that stays awake; the reviewer needs
one.

### 27.3 The change: an unattended start in the `codex` kit

A second way to start the reviewer, beside `start_codex_intercom.bat`, for a night or a day without the person:

- **The files:** `AI/Forge.AI.InterCom/codex-unattended.ps1`, the loop (ASCII; Windows PowerShell 5.1 and PowerShell
  7), and `start_codex_intercom_unattended.bat` at the root, which runs it (`powershell.exe -NoProfile
  -ExecutionPolicy Bypass -File …`), with CRLF as in 22.10. Both are files of the `codex` kit: in the record, `KEPT`
  when changed by hand, written by `init --update` (`WROTE`).
- **Every run the same, the first and each wake:** the mailbox as today (`pending`'s `MAILBOX` line; a failing
  `pending` starts nothing), then a new session with an explicit contract of permissions (the reviewer, letter 03):

  ```powershell
  $codexArgs = @('exec', '--json', '-C', $workspace, '--sandbox', 'workspace-write', '--add-dir', $mailbox,
      '-c', 'approval_policy="never"', $prompt)
  & $codex.Source @codexArgs
  ```

  `exec` has no flag for the approval policy, and its help marks `-c` as deprecated: the trial reads the policy and the
  writable roots from the session's `thread_settings_applied` event. The session's id comes from `thread.started`, and
  the script prints it.
- **A new session at every wake,** not `exec resume`: the requests' state is in the letters (invariant 5), and
  `pending` finds it; only the conversation is lost. A later version may resume, once a trial on Windows shows that a
  resumed session keeps the sandbox, the writable root and the approval policy (with the parent's options before
  `resume`, 27.2).
- **The instructions.** The first is that of 22.12, and: nobody reads this session's messages as they come; go on
  alone, and when something a review needs is missing, say so in the letter, not in a question to the person. The
  wake's is the same, and: "A usage limit stopped the previous session; it may have reset. Run `pending`, then `inbox`,
  without `--replace`. Go on with the requests already acknowledged; give an open request without a receipt a late
  receipt; leave a closed one. Write each letter in the language of its request. If `inbox` says `RUNNING` or `BUSY`,
  do not take it over: say so, and end the turn." The fallback reviewer is the requester's business, not this one's.
- **The script owns its Codex and what it starts:** it runs Codex in a Windows job object that ends its processes when
  the script closes it, which it does when a run ends or is cut (below), and then waits until the job has no process
  left (bounded, 30 seconds), so a dying inbox is not taken for another's. So an inbox the turn started does not
  outlive its run, and the next session starts a plain `inbox`. The job stops no process by its id (invariant 7): no
  number is looked up, so none can be reused; the slot's lock goes with the process (`WatcherSlot`). Codex is in the
  job before it runs: a suspended start, or a runner that joins the job and waits for the script's word before it
  starts Codex, since `codex` on `PATH` may be a `.cmd` shim that starts a chain at once. The job's handle is not
  inherited, and breakaway is not allowed. The job needs `Add-Type`, which a PowerShell in Constrained Language Mode
  refuses: the script then says so and starts nothing. If the trial shows that Codex's sandbox starts processes
  outside the job, the safe way is a take-over checked under the lock (`inbox --replace` with the expected instance
  id: a change of the tool, not in this slice); until then, an inbox left running stops the script, as below.
- **Before every run,** the first, a restart and a wake alike, `pending`: an `INBOX running …` line is an inbox that
  is not the script's, since its own ended with the job. The script starts no Codex: it prints `pending`'s lines and
  stops with exit code 2, and that inbox runs on.
- **The streams:** the script closes Codex's standard input (a piped input is appended to the prompt), and reads its
  output and its errors at the same time, so neither fills up. The console shows the agent's messages and the script's
  own lines; the JSONL and the error stream go to two files in `%LOCALAPPDATA%\Forge.AI.InterCom\codex-unattended\`,
  named by the repository, the start time and the session id. They hold the text of the letters and of the answers,
  so they stay on the machine; the script deletes those older than 7 days when it starts.
- **When a run ends,** the script decides from this run's session log alone: a new session per run, so its file is
  this run's, and an earlier run's limit cannot classify it; a partial last line is skipped. Whether it was a limit,
  and when to wake, are two decisions. The reached type is read from the run's last `token_count` of any `limit_id`
  (in 27.1 it stood on a `premium` entry after the last `codex` one, whose own type was `null`); the windows and their
  resets from the run's last `codex` entry. Every `codex` entry carries the weekly window with a reset in the future,
  whatever its percent, so only a window at 100 % gives a wake time.
  1. **Not a limit** (no `task_complete` with `codex_error_info` `usage_limit_exceeded`): a new session at once. A run
     that ends so within an hour of its start is a failure, a cut run (below) too; five failures in a row, the first
     run included, stop the script with the last error and exit code 2, however fast or slow they come. A run of an
     hour or more starts the count again.
  2. **A limit with a clear blocking window:** this run's last `codex` entry has one window or both at 100 %, with a
     reset in the future, and the reached type is `null` or names that window's quota. The wake is at the later such
     reset plus 10 seconds (the maintainer's margin): `WAKE <time> (<window>)`; the weekly window when it is the full
     one.
  3. **A limit with no clear reset:** the reached type names another quota (`workspace_member_credits_depleted`, as in
     27.1), or no window is at 100 %, or its reset is missing or past, or this run wrote no `codex` entry (a refusal at
     the start may write none): `WAKE-UNKNOWN <reason>`. The first try is at the latest future reset among the windows
     at 100 % in this run's last `codex` entry, plus 10 seconds (in 27.1, the 5-hour window's: the credits were touched
     only after it filled), or else in 15 minutes; then one every 15 minutes. After 12 hours of an unbroken row of
     limit ends, counted from the first of them (a run that ends otherwise breaks the row), the script stops with exit
     code 2, so an account that needs a refill does not try without end: about 48 refusals of a second each. The wake
     instruction says only that the limit may have reset.
  4. **No log:** no `thread.started`, or no session file (an `--ephemeral` in the user's configuration writes none):
     the end is not guessed: `WAKE-UNKNOWN no session log`, as in 3.

  The intervals and the bounds are parameters with these defaults. No loop without an end (invariant 8): the script
  ends by these bounds, or by the person.
- **A run without events:** an active turn reads its inbox every few seconds, so a run with no JSONL event for 15
  minutes hangs. The script closes its job, and counts it as a failure (1 above).
- **The wait** goes by the wall clock, checked every 30 seconds, so a computer that slept across the reset wakes the
  reviewer right after it wakes up. A sleeping computer runs no script: for a night's work it stays awake (the README
  says so); a wake timer of the Task Scheduler is not in this slice.
- **Not at every reset:** the maintainer's first idea was a poke at every reset. The script owns the process, so it
  knows when the turn stopped; a turn that still runs needs no poke, and a poke into it would be a second writer.
- **The end:** Ctrl+C, or closing the window, ends the script, and its job ends Codex and its inbox. A person who wants
  to talk to the reviewer stops it, and starts the interactive window (`start_codex_intercom.bat`).
- **Not in the tool's code:** the session log's format is Codex's and may change with its version. In the kit, a
  repository can mend the script in place (`KEPT`) without waiting for a release, and the tool stays CLI-neutral
  (chapter 8).
- **The protocol does not change.** While the reviewer is stopped, the requester's requests end with `NO-RECEIPT` and
  go to the fallback reviewer (chapters 20 and 23); when the reviewer wakes, its late receipts reopen the gate
  (`LATE-RECEIPT`, chapter 22) and its answers come as `NEW`, to be worked in. Nobody has to be at the machine in
  between.

### 27.4 Options considered

- **(A)** *Proposed:* the loop of 27.3: one long `exec` turn, as today's active turn, and a new one after a stop.
- **(B)** The script runs `inbox` itself, and starts a Codex turn only for a `REQUEST` or a `NEW` line: the Roadmap's
  "waking a closed reviewer turn". No turn runs while nothing comes, so the idle reading's tokens are saved and the
  limit comes later; but the reviewer's life cycle changes (chapter 8, 18.10): the receipt comes from a turn started
  for it, which must fit the two-minute window, and `codex.md` needs a second way of working. A next step, after a
  measurement (the reviewer's suggestion, letter 03): on the same account and model, 30 to 60 minutes of an idle `exec`
  watch, and as long with no turn; the quota's percent at the start and at the end, and the cached and the fresh
  tokens. One measurement gives no fixed share of the window. The time a new turn takes to its receipt is measured
  for the two-minute window too.
- **(C)** Typing into the interactive window (simulated keys): it needs the window in front, and breaks on a locked
  screen. Rejected.
- **(D)** The loop in the tool's code, tested with xUnit: it would put Codex's internal format into the package, and a
  change of Codex would wait for a release. Rejected for now.

### 27.5 The README

- **"Running the reviewer":** the unattended start; what it does, and what it does not (a sleeping computer; the weekly
  limit waits for its own reset; the person talks to the reviewer only after stopping it).
- **"Running it from an AI CLI", the requester:** Claude Code's own continuation after a usage limit
  (`autoContinueAtUsageLimit`, on by default for a subscription), as its documentation says it for the version named
  (2.1.346), and a computer that stays awake. The three continuations and the wait for Enter after a sleep are said
  as the documentation's until the trial (27.6) has seen them.
- **The Roadmap's item 2** narrowed: the wake after a limit is there; a turn started per request (B) stays.
- No change in the tool's commands, output lines or settings.

### 27.6 Tests and the trial

- `TemplatesTests` and `InitCommandTests`: both files render with no `{{`; the `.bat` with CRLF and the `.ps1` in
  ASCII; they name `codex exec`, `--sandbox workspace-write`, `--add-dir`, `approval_policy`, `usage_limit_exceeded`
  and `resets_at`, and the wake instruction does not name `--replace`; `init` with the `codex` kit writes both,
  `--reviewer-kit none` neither, and `--update` after a hand change keeps them (`KEPT`).
- **The decision alone:** the script's decision runs without Codex (`-Classify <log>`, which prints the decision's
  line), on fixtures: one from the measured interactive log of 27.1 (Codex 0.177.3, with the ids and the paths taken
  out: the credits depleted on a later `premium` entry, the 5-hour window at 100 % and the weekly one at 47 %, which
  must give the 5-hour window's reset), and, after the live trial, one from a real `exec --json` limit; and made ones:
  a weekly limit, both windows full, a past reset, a refusal with no `codex` entry, a non-limit error after an earlier
  run's limit, a partial last line, and no log. A test runs them on Windows; the trial too.
- **A trial with a stub Codex** (as in 22.13), the intervals and the bounds short: a limit whose reset is a minute
  away gives `WAKE`, the wait, and a new session at the reset plus 10 seconds with the same contract; the unknown
  reset gives `WAKE-UNKNOWN`, the tries, and the stop at its bound; three quick non-limit ends stop the script with
  exit code 2, and so do five slow failures (a run cut for silence each time); a run without events is cut; a stub
  that writes much to both streams does not hang; an inbox of the script's own run is gone before the next `pending`;
  a failing `pending`
  starts nothing; the arguments as the stub receives them under Windows PowerShell 5.1 (the TOML quotes, and a
  mailbox path with non-ASCII letters, 22.14).
- **The job and the inboxes, with real processes:** a stub that starts a real `inbox` and exits at a limit: the inbox
  ends with the job; Ctrl+C during the wait and during a run; an inbox of another started during the wait (its
  `WATCHING` line): the script stops before the wake, and that inbox runs on. `WATCHING` proves the slot, not a
  reader: only a real request and its receipt prove the reading.
- **The isolation, by hand with the real Codex:** a session with the contract works in the workspace, writes into a
  scratch mailbox, and cannot write into a scratch folder outside both; `thread_settings_applied` shows the approval
  policy `never`; and whether the processes of Codex's sandbox stay in the job.
- **The live trial, with the reviewer:** one real limit: the stop, the `WAKE` line and its time, the wake, and the
  letters after it: a request acknowledged before the stop goes on, an open one without a receipt gets a late receipt,
  one closed meanwhile is left.
- **The requester's side:** at its next limit, whether Claude Code went on by itself (and the three continuations,
  and the sleep), and whether its monitors still ran after it (the watch starts again at the monitor's expiry anyway).

### 27.7 Version and roll-out

The next unpublished version, with chapters 25 and 26; `PackageReleaseNotes` get a sentence. A repository with the
`codex` kit gets the two files with `init --update` (`WROTE`); the interactive start stays as it is.

### 27.8 Questions for the reviewer

1. (A) now and (B) later, or (B) at once? How much of your 5-hour window does an idle active turn use, as you see it?
2. After a limit: resume the session, or start a new one? What must a resumed session keep (the sandbox, the writable
   root, the approvals)?
3. The wake instruction: does the woken turn need anything more (the old inbox; the requests whose receipt window
   passed while it was stopped)?
4. The limit signal: `usage_limit_exceeded` on `task_complete`, and the reset from the last `codex` entry with a full
   window. Does it match what your plan shows? Or should the script take the 5-hour window's reset whenever the turn
   ended with a limit?
5. Is there anything in `exec` that would make the turn wait for a person (an approval, a question)?

### 27.9 The reviewer's review of the plan (letters 01–03)

Letter 01 went at 22:24:27Z, the receipt (02) came in 8 seconds, the answer (03) at 22:27:04Z. Verdict: (A) can be
built, with three fixes. Taken, all of it, as 27.2 to 27.6 now say:

- **Required:** (1) an explicit contract of permissions, the same at the start and at each wake: a new session, the
  approval policy given, the isolation checked; (2) the wake must not take over another inbox: a general `--replace`
  can hit an interactive inbox started during the night, and the holder may change between a `pending` and the
  `--replace`, since `WatcherSlot.ClaimAsync` picks the instance itself; now the script owns its processes through a
  job, the wake starts a plain `inbox`, and an inbox left running stops the script; (3) the limit and the reset are two
  decisions, bound to this run: a new session per run, a clear blocking window or `WAKE-UNKNOWN` (credits, a missing
  or past reset, no entry), a bound on the 15-minute tries, the first run counted in the three, and the fixtures.
- **Suggested:** the wake instruction says what to do with the acknowledged, the unacknowledged and the closed
  requests; the streams (stdin closed, both read at once, the logs' place and their keeping); the Claude Code details
  tied to 2.1.346, with the continuations and the sleep left to the trial.
- **Nice to have:** the measurement before (B), in 27.4.
- **Her answers:** (A) now and (B) later; a new session first; the woken turn needs only the mailbox and the
  documented states, and the script handles only what it started; the current run is read, and the blocking quota
  found, since the 5-hour reset as a general default would be wrong for a weekly limit or depleted credits; `exec`
  turns down approvals and questions, so the instruction asks it to go on alone, and the script notices a run that
  hangs.

### 27.10 The fallback reviewer's follow-up (2026-12-13)

The reviewer's usage limit was reached after letter 03 (back at 23:50Z, the maintainer said), so the follow-up went
to the fallback reviewer (a Fable subagent), at `a16b50f`. Verdict: it can go to the maintainer with two fixes, which
need no second look; points 1 and 2 closed. Taken, all of it, as 27.3 and 27.6 now say:

- **Point 3, still open on two lines the fix added:** the first try at "the latest reset still in the future" would
  take the weekly window, whose reset is always in the future (47 % and six days away in 27.1's log), after the
  12-hour bound; now only a window at 100 % counts, from this run alone. And the reached type stands on a later
  `premium` entry, not on the last `codex` one, whose type was `null`: a classifier reading the `codex` entry would
  have called 27.1's stop clear; now the type comes from the run's last `token_count` of any `limit_id`. A fixture
  pins both.
- **Found late:** a run cut after 15 silent minutes could never make three failures within ten minutes, so hung or
  slow runs looped without end; now five failures in a row stop the script, however slow, and a run of an hour or
  more starts the count again.
- **Suggested, taken:** wait for the job to empty before `pending`; check `INBOX` before every run, not only a wake;
  the 12 hours counted from the first of an unbroken row of limit ends; no session log classed as unknown.
- **Its answers:** the job object is sound and keeps invariant 7, if Codex is in it before it
  runs (a `.cmd` shim starts a chain at once), its handle is not inherited, breakaway is not allowed, and Constrained
  Language Mode is named; the `WAKE-UNKNOWN` path is right once the reset is the full window's, and 12 hours is about
  48 cheap refusals; no second writer, given the wait for the job to empty.

### 27.11 What was built, and the choices made while building it

- **The files:** `codex-unattended.ps1` and `start_codex_intercom_unattended.bat` in the templates, embedded with the
  others (`Templates/*.ps1` added to the project), two entries of the `codex` kit in `GeneratedFiles` (the batch file
  with CRLF, the script with LF); `init` writes them, `--reviewer-kit none` does not, and a hand change is `KEPT`.
- **Codex in the job before it runs:** the script starts `cmd.exe`, which waits for a line on its input, puts it into
  the job, and only then sends the line; `cmd.exe` then starts Codex, whose input is closed. The values reach it
  through the environment (`INTERCOM_RUN_*`; not `FORGE_INTERCOM_*`, which the tool reads), so no path passes through a
  code page; the prompts have no double quote, percent sign or caret.
- **`-c approval_policy=never`** without TOML's quotes: a quote does not survive `cmd.exe`'s quoting, and Codex reads a
  value that does not parse as TOML as a literal string (its help). The live trial reads the policy from
  `thread_settings_applied`.
- **The wake instruction** names `--replace` only to forbid it ("`inbox` without `--replace`"); the test pins that it
  never says `inbox --replace`.
- **The reached type:** any value but `null` counts as another quota, until a sample shows what a window's own limit
  writes there. Both paths wake at a full window's reset when there is one; only the line and the bound differ.
- **No `thread.started`** is a start that failed, and counts as a failure; a session without its log is
  `WAKE-UNKNOWN no session log`. The 12 hours count from the first `WAKE-UNKNOWN` of an unbroken row; a clear limit or
  any other end breaks it.
- **A line the writer had not finished** does not parse, and is skipped. An explicit skip of the last line was built
  first, and a mutant showed it redundant (the fixture's result stayed); it would also have dropped a complete last
  line without its line end, so it went.
- **The time parameters are fractional** (`-RetryMinutes 0.1`), so the trial runs in minutes.
- **The console:** in a window the script's lines are right; redirected, they come in the console's code page (seen in
  the trial: `ó` as `�`). The logs are UTF-8.

**Checked:**

- **Tests:** 489 on `net8.0` and `net10.0`. `CodexUnattendedTests`: the text (the contract, no `resume`, no take-over,
  the bounds, no backtick, ASCII), and the decision on eleven session logs under Windows PowerShell 5.1: the measured
  stop of 27.1 (`WAKE-UNKNOWN` at the 5-hour reset plus 10 seconds, `reached workspace_member_credits_depleted`), a
  clear 5-hour limit, a weekly one, both, a past reset, no `codex` entry, no full window, a non-limit end after a
  limit, a quoted limit in a record that is not an `event_msg`, a partial last line, and no log. `InitCommandTests`:
  both files written with the `codex` kit, recorded, CRLF and ASCII for the batch file, LF and ASCII for the script,
  none without the kit, the script `KEPT` after a hand change.
- **Mutants,** each caught: the reached type read from the `codex` entry (1 test fails), any window taken as full (5),
  no `event_msg` check (1), no margin (5), the batch file written with LF (1).
- **The trial** (a stub `codex.cmd` first on `PATH` that records its call and writes a session log as Codex 0.177
  does; the built tool behind a `dotnet.cmd` shim; the repository under `Próba repo (日本)`, the mailbox under
  `Mail Box (próba 日本)`; Windows PowerShell 5.1): S1, through the batch file: the contract arrives intact, the
  non-ASCII paths too, the input is closed and empty, the wake comes 10.4 seconds after the reset with the same
  contract and the wake instruction, a restart with its own, and two quick ends stop it (exit code 2); the logs are
  named by the repository, the time, the run and the session. S2: credits depleted: the first try at the full
  window's reset plus 10 seconds (11.4 s measured), then every `-RetryMinutes`, then the bound stops it. S3: a run
  without events is cut, and the stub and its sleeping child end with the job. S4: an inbox the run started was
  `WATCHING`, ends with the job, and `pending` then says `INBOX none`, so the next run starts. S5: an inbox started
  during the wait stops the script before the wake, and runs on. S6: 20 000 lines on each stream do not hang it. S7: a
  failing `pending` starts no Codex (exit code 1). S8: a session without its log gives `WAKE-UNKNOWN no session log`,
  and no session at all a failure. S9: closing the script ends the stub and its child.
- **Not yet, then:** the live trial with the real Codex, done in 27.13; the requester's side waits for its next limit.

### 27.12 The fallback reviewer's code review (2026-12-14)

The reviewer was out until 23:50Z (the maintainer's word), so the code review of `a6f53eb` went to the fallback
reviewer (a Fable subagent). Verdict: approve with changes. It probed the decision with `-Classify`, ran the exact
command line against a copy of the npm `codex.cmd` shim with a workspace named `w & (x) 100%done %PATH% ^c !USERNAME!
é日本` and a mailbox ending in `& echo INJECTED` (every argument arrived byte-exact, nothing was injected), and checked
the structs' sizes (144 and 112 bytes for the extended limits on x64 and x86, 48 for the accounting). Taken:

- **Required:** (1) a clear limit's wake was not bounded: a `resets_at` in 2100 gave a wake in 2100, and one in
  milliseconds made `FromUnixTimeSeconds` throw, which ended the script with a raw error; now a reset is believed only
  when it is a time in seconds within the window's length from now (plus 10 minutes), else the decision is
  `WAKE-UNKNOWN … reset past, missing or out of range`, with its bounds; two fixtures, and a mutant without the range
  check is caught. (2) The live run with the real Codex before the merge: 27.13.
- **Suggested, taken:** a pause of `-RetryMinutes` from the second failure in a row, so an outage of a few minutes does
  not end the night (the bound of five stays); the test shows as skipped off Windows (`WindowsOnlyTheory`), starts
  Windows PowerShell by its full path, kills it on a time-out, and runs every fixture under PowerShell 7 too when it
  is installed.
- **Suggested, not taken now:** the trial's harness in the repository, so the loop can be tried again after a change.
  It is in Python, which the repository does not use; a PowerShell port, or Python as a tool of the repository, is the
  maintainer's decision.
- **Nice to have, taken:** `/v:off` on `cmd.exe`, since `/d` does not switch off a delayed expansion the registry
  turns on; a missing `dotnet` gives a line, not a strict-mode error on `$LASTEXITCODE`; `$event`, an automatic
  variable, renamed; the process handle disposed after each run; the console's encoding set only where there is a
  console; the README says that a start that cannot run exits with 1, and that everything a run started ends with it.
- **Nice to have, left:** the silence is measured by the wall clock, so a sleep of the computer during a run cuts a
  healthy run when it wakes: one failure, which the next run's success clears.

**Checked after the fixes:** 491 tests on `net8.0` and `net10.0`, the fixtures under PowerShell 7 too; the local Sonar
check; the trial S1–S9 again, all passed (the wake 10.6 s after the reset), and S10: three quick failures, no pause
after the first (0.5 s), a pause of `-RetryMinutes` after the second (6.4 s for 0.1 minutes), then `STOPPED`.

### 27.13 The live trial with the real Codex (2026-12-13 and 14)

The script of `a6f53eb`, written by the built tool's `init` into a scratch repository (`git init`, one commit), with
the mailbox under `Mail Box (élő 日本)`, the built tool behind a `dotnet.cmd` shim, and the real Codex CLI 0.177.4 on
the reviewer's account, whose 5-hour window was used up until 23:48:43Z. One request (`01`, a question: acknowledge,
and reply in one line) was sent at 23:08:01Z; nobody was at the machine.

- **The refusals:** runs at 23:09:45Z, 23:24:49Z and 23:39:53Z each printed `SESSION`, two `CODEX-ERROR Your
  workspace is out of credits. …` lines, and `ENDED … exit=1` within 4 seconds. Codex's session log of such a run
  holds one `token_count` of `limit_id` `premium` (both windows `null`, `rate_limit_reached_type`
  `workspace_member_credits_depleted`) and the `task_complete` with `usage_limit_exceeded`; no `codex` entry. So each
  gave `WAKE-UNKNOWN … reached workspace_member_credits_depleted`, 15 minutes on: as 27.3 says, a refusal at the
  start knows no reset.
- **The wake:** the run at 23:54:58Z, six minutes after the reset, worked. The agent's messages came to the console
  (it read `codex.md`, ran `pending` and `inbox`, found the open request without a receipt and past its window); the
  inbox it started was `WATCHING` at 23:55:19Z; the late receipt (`02`) was stamped at 23:55:36Z and the reply (`03`,
  "The reply works.") at 23:55:40Z: 42 seconds after the run began. Both in the request's language (English), as the
  instruction says.
- **The contract:** `thread_settings_applied` shows `approval_policy` `never` (the value given without TOML's quotes),
  write access to the repository and to the mailbox with its non-ASCII path, read access elsewhere;
  `session_meta` says `originator` `codex_exec`, `cli_version` 0.177.4.
- **The job:** `status` showed `INBOX running pid=… since=23:55:19Z` while the run went on; the script was then
  closed (its process killed, as a closed window does), and 4 seconds later `status` said `INBOX none`. The inbox
  that Codex's Windows sandbox started stayed in the job and ended with it, so the take-over checked under the lock
  (27.3) is not needed.
- **Seen, for a later step:** the wake came six minutes after the reset, because a refusal at the start knows no
  reset, and the tries go by 15 minutes. The account's last known reset stands in other sessions' logs (the reviewer's
  own session had the 5-hour window at 100 % with `resets_at` 23:48:43Z); taking it as a first try time, as the
  reviewer allowed in letter 03 ("at most a try time"), would have woken it 10 seconds after the reset. It reads other
  sessions' logs, so it is left for the maintainer to decide.

### 27.14 The follow-up (letter 04, 2026-12-13T23:57:38Z)

The maintainer had said to try the reviewer again for code reviews after 23:50Z. Letter 04 got no receipt
(`NO-RECEIPT` at 23:59:38Z): the reviewer's interactive window did not wake after its reset, as 27.1 measured; the
reviewer's inbox ran on with nobody reading it. The follow-up went to the fallback reviewer, which had given the code
review, at `fe92a6f`. Verdict: both required points closed, and no second look needed.

- **The reset's range:** closed. Its probes, under Windows PowerShell 5.1 and PowerShell 7: the two fixtures and its
  earlier probes give `WAKE-UNKNOWN … reset past, missing or out of range`; a reset at now plus 5 hours 10 minutes is
  still believed, one second later it is not; a string, `null` or a negative `resets_at` give `WAKE-UNKNOWN` with no
  exception; a window without `window_minutes` is bounded by the weekly length.
- **The live run:** closed (27.13). Its caveat, accepted: the live run used the script of `a6f53eb`; the later changes
  are covered by the fixtures and the stub trial, and none of them touches the start contract or the job.
- **Nothing broken, nothing found late.**
- **On the last known reset from other sessions' logs** (27.13): not in this slice; `-RetryMinutes 5` already brings
  the worst case to 5 minutes, at about 144 refusals of a second in 12 hours instead of 48. If it is built later: only
  as a first try time, through `Get-Reset`, from the newest `codex` entry of a session log written within the window's
  length, with a bounded scan, and the line stays `WAKE-UNKNOWN` with its bound; another login under the same
  `CODEX_HOME` is a risk to weigh.

### 27.15 The reviewer's answer to the follow-up (letters 05–06, 2026-12-14), and the fix

The maintainer woke the reviewer in the morning: its late receipt (`05`) came at 07:06Z, its answer (`06`) at
07:09:13Z, after the merge. Verdict: the live trial accepted; the reset's bound could still be overridden from the
same log, to be fixed before a release. Reproduced on `main` before the fix, all three: a `window_minutes` of
10 000 000 000 ended the script with exit code 1 (`AddMinutes` ran outside the `try`); one of 100 000 000 believed a
reset in 2100 (`WAKE 2100-01-01T00:00:10Z (100000000-minute)`); a `used_percent` of `"unknown"` ended it with exit
code 1. Taken, all of it:

- **Required:** the bound is the code's: a reset is believed only when it is a whole number of seconds, within its
  window's length plus 10 minutes, where the length is the log's `window_minutes` only when that is a whole number
  from 1 to 10080 (the weekly length), the weekly length when it is missing, and nothing else (`$LongestWindow`); the
  comparison runs inside the `try`. A `used_percent` that is not a number gives `WAKE-UNKNOWN … a window that cannot
  be read`. Fixtures: the three probes, a missing `window_minutes` with a reset within the week (believed) and eight
  days away (not).
- **Suggested:** the wait of an unknown limit stops at its deadline. The try is the earlier of the regular one
  (`-RetryMinutes`) and the candidate reset (a full window's believed reset plus the margin); a candidate seen in the
  row stays a try time while it is ahead, so a later try falls on it; when the next try would come at or after the
  deadline (12 hours after the row's first end), the script says `WAKE-UNKNOWN <deadline> …: the last 12 hours end
  first`, waits until then, and stops. The measured stop of 27.1 now tries at 12:15 rather than at the 13:03:30 reset,
  then again until the reset, and on it.
- **Her answer on the other sessions' resets:** keep the run's own log; if it comes later, a reset the script saw in
  its own runs, kept for a bounded time, as a try time only.
- **Found in the trial:** under strict mode, a hashtable's missing key read with a dot throws
  (`PropertyNotFoundStrict`); the `no session log` decision had no `Candidate`, and the loop ended there (S8). It has
  one now. `-Classify` does not reach the loop, so only the trial with real processes showed it.
- **Checked:** 497 tests on `net8.0` and `net10.0`, the fixtures under PowerShell 7 too; mutants caught: no weekly
  bound on `window_minutes` (1 test fails), `used_percent` not checked (1), the candidate always taken (1); the local
  Sonar check; the stub trial S1, S3–S10 again, and S2b (a no-clear-reset row: the first try the regular one at
  +15.7 s, a try on the candidate at +19.0 s against +17.9 s, `STOPPED` 72.5 s after the first end for a 72-second
  bound, no run after it) and S11 (a candidate an hour away: one run, `STOPPED` at the 36-second deadline, 36.4 s).

### 27.16 The second follow-up (letters 07–09, 2026-12-14), and a deadline after a sleep

The second follow-up (`07`, 07:20:02Z) went to the reviewer, with the gate open after its answer `06`: receipt `08` at
07:20:25Z, answer `09` at 07:21:53Z. Verdict: the required point of `06` is closed. The reviewer ran the three probes'
fixtures under Windows PowerShell 5.1 and PowerShell 7, both with exit code 0 and the expected `WAKE-UNKNOWN` line,
and agreed to keep the candidate reset to the run's own log. It was the second follow-up of this change, and its
answer has no required point, so no other is due.

- **Suggested, taken:** a wait that ends late, after a sleep of the machine or a jump of the clock, still let the loop
  start one more run after the deadline of a row without a known reset: the deadline was weighed against the planned
  try, not against the time the wait ended. The loop now checks it again before every run, after `pending`, and stops
  (`STOPPED limit without a known reset for <hours> hours`) with no run. The text test pins the check.
- **Checked:** 497 tests on `net8.0` and `net10.0`; the local Sonar check; `tools/pack.ps1` (`local.1227`). A new stub
  trial, S12: the script suspended (`NtSuspendProcess`) for 45 s right after its first `WAKE-UNKNOWN`, past a
  36-second deadline. Before the fix it started `RUN 2` on its resume; with it, `STOPPED` 0.9 s after the resume, one
  run only. S1, S2b and S3–S11 pass again; the old S2 stays out (27.15).

## 28. One start script (plan, 2026-12-14)

The maintainer decided (2026-12-14) that the `codex` kit has one start script: the start without a person of
chapter 27 takes the name `start_codex_intercom.bat`, and the interactive start goes. The reason: a second start is
knowledge the person would have to keep (which one, and when), and nobody will.

- **The templates:** `start_codex_intercom.bat` is the batch file of chapter 27, which runs
  `AI/Forge.AI.InterCom/codex-unattended.ps1`; `start_codex_intercom_unattended.bat` is gone, from
  `GeneratedFiles.KnownPaths` too, since no published version wrote it (0.1.3 was never published), so no record names
  it. The script keeps its name: the person does not run it.
- **In a repository that uses the tool:** `init --update` rewrites the interactive `start_codex_intercom.bat` of an
  earlier version (`UPDATED`), unless it was changed by hand (`KEPT`, named), and writes the script (`WROTE`).
- **What the person gives up:** the start script's interactive window. Codex CLI started by hand still works, and its
  inbox stops the start script before its next run (27.3), so the two never run at once unseen.
- **The README:** one row in `init`'s table; the start script's paragraph in "Running the reviewer" points to "The
  start script on Windows" (until now "Without a person"); "After a restart" starts the reviewer with it; the advice to
  stop it to talk to the reviewer is out. The release notes say that the interactive start is gone.
- **Checked:** 492 tests on `net8.0` and `net10.0`, five fewer than before: the two `init` tests of the two start
  scripts are one, and four template theories run over eight templates rather than nine. The local Sonar check;
  `tools/pack.ps1` (`local.1228`). `init --update` of the built tool, as a real process, on a copy of this
  repository's kit of 0.1.2: `UPDATED start_codex_intercom.bat`, equal to the template afterwards, and
  `WROTE AI/Forge.AI.InterCom/codex-unattended.ps1`. The stub trial S1 passes through the renamed batch file.

### 28.1 The reviewer's code review (letters 10–12, 2026-12-14)

Receipt `11` at 07:46:57Z, answer `12` at 07:48:54Z. Verdict: the code may go; no required point.

- **Suggested, taken:** "After a restart" still read as if Codex were opened by hand before the script ("Open both
  AI CLIs"), and its advice on an old inbox ("tell the new turn") fits only a turn started by hand: the script stops
  after its first `pending` when an inbox runs, and starts no turn. The section now starts both watchers in the main
  checkout, and says that the script stops then: when nobody reads that inbox any more, close the session that
  started it, and run the script again; the advice on `inbox --replace` stays for a turn started by hand. Only the
  README and this plan changed, so the tests did not run again.
- **Its answers:** `codex.md` names neither batch file, and the release notes name the files that stay. Dropping
  `start_codex_intercom_unattended.bat` from `KnownPaths` is safe for the published path: nuget.org has 0.1.0, 0.1.1
  and 0.1.2, whose templates wrote only the old `start_codex_intercom.bat`, known under the same path. A record
  of a local 0.1.3 build that names the dropped file would make `InitRecord.Read` refuse the whole update; the
  two-start trials all ran in scratch folders, so no such record is kept, and no compatibility entry is added.

## 29. The pack script leaves the user's PATH as it was (plan, 2026-12-14)

The maintainer found the user's PATH full of entries such as
`%TEMP%\forge-intercom-pack-<guid>\build\clihome\.dotnet\tools`, and `newest` and `sdk8` beside it: three for every
run of `tools/pack.ps1`, one for a run that stopped before its installations, each naming a folder the run had
removed. They were no longer in the registry when the cause was measured.

- **The cause, measured on SDK 11.0.101:** the script gives every phase a `DOTNET_CLI_HOME` of its own. A CLI home the
  SDK has not seen is its first use, and on Windows the first use adds `<CLI home>\.dotnet\tools` to the user's PATH
  in the registry (`HKCU\Environment`), then writes `<version>.toolpath.sentinel` so that it does so once. A fresh
  CLI home has no sentinel, so every run adds its entries again, and nothing takes them out: the SDK means it as a
  one-time setup, and the script removed the folders without knowing of the registry. With
  `DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`, which the script already set, `dotnet tool list --global` on a fresh CLI home
  still added the entry; with `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false` it did not, and wrote no tool path sentinel.
  The SDKs 6, 8, 9, 10 and 11 on the machine name the variable in their `dotnet.dll`.
- **The change:** every child of the script gets `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false`; step 5 compares the user's
  PATH at the end with the one at the start, and a change stops the script (`FAILED ISOLATION: the user's PATH changed
  during the run (added: …)`), so an SDK that adds it another way is seen, not left behind.
- **Checked:** `tools/pack.ps1 -Suffix local.1231`: `DONE`, its `ISOLATION` line names the PATH, and the user's PATH
  in the registry was the same string after the run. The mutant without the variable stopped at `ISOLATION`, naming
  the three entries of its `build`, `newest` and `sdk8` phases, with no package in the output; the script and the
  user's PATH were restored from copies afterwards.

### 29.1 The fallback reviewer's code review (2026-12-14)

The reviewer was away by the maintainer's word, so the fallback reviewer read `71e8a80`. Verdict: it may go, with one
fix. Its points:

- **Required:** the new `ISOLATION` line was 121 characters long; it is wrapped. The length check that missed it
  counted the line end of a CRLF file: measure with the `\r` taken out.
- **Suggested, taken:** the PATH is compared as the registry holds it, unexpanded, with its kind (`Get-UserPath`):
  expanded, it read the script's own environment, which the script changes on the way, so a `%DOTNET_ROOT%` in the
  PATH would have been a false alarm, and an SDK writing the PATH back expanded would have gone unseen. A run that
  stops before step 5 says what changed in a `PATH-CHANGED` line of its own, after its `FAILED` line. The message says
  that the registry keeps the change, to be set right by hand; the script does not write the PATH back, since that
  would undo a change another program made meanwhile. A change that adds nothing names what was removed, or says that
  only the order, the count, the case or the kind changed. The script's help names the PATH among what it only reads.
- **Not taken:** the same comparison after each target's installation: the final one is enough to stop a release.

**Checked:** `local.1233`: `DONE`, the registry's PATH the same string after the run. Mutants without the switch: a
full run stopped at `ISOLATION`, naming the three entries, with no `PATH-CHANGED` line besides; a run stopped at `NAMES`
(the forbidden word list set to a word the package carries) printed `PATH-CHANGED` with its `build` entry. The PATH and
the script were restored from copies after each.

The follow-up (`218dab3`, the same reviewer): the required point closed, nothing new required. Its suggestion, taken:
the comment of `Get-UserStateFingerprint` stands above its function again. Its notes, taken: a duplicate entry is
named among the count, and both messages say "set it right by hand", which fits a removal too.
