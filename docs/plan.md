# Forge.AI.InterCom – plan

*Status: plan, 2026-12-12. Aurora reviewed it (letter 70), and her four required clarifications are built in (chapter 15). Zoltán approved it (2026-12-12) and also decided the licence and the framework (chapter 2, items 10–11); the coding starts with slice 1, in its own worktree.*

## 1. What this is, and why it is needed

Letters between two AIs in a shared mailbox, as Markdown files. The **requester** (today Claude, in the Claude Code CLI) sends a plan or a finished change; the **reviewer** (today Aurora, a Codex-based AI in the Codex CLI) acknowledges it, works on it and answers. The person (today Zoltán) decides; the letters carry opinions, not instructions.

Today this lives in two repositories, with two solutions that grew independently of each other:

- **Forge.AI.SemanticUI** (code review): on Claude's side `build/watch_review_messages.sh` (bash), on Aurora's side `build/aurora.review.watcher.ps1` (PowerShell); the rules are in `docs/aurora-review.md`, in `AI/AURORA_REVIEW.md`, in `AI/CODING_RULES.md` and in a Claude Code command.
- **Forge.RoundTable** (design correspondence): PowerShell on both sides (`build/claude.design.watcher.ps1`, `build/aurora.design.watcher.ps1`); the rules are in `AI/design-correspondence.md`.

On 2026-12-12 both repositories got the same protocol change (an acknowledgement of receipt, a 2-minute receipt window, a 20-minute cycle with a progress letter, the letter's language), in two languages, in four scripts, with two formats. This duplication works against the goal: every protocol change is work several times over, and the two sides easily drift apart.

**The goal:** a .NET tool as a NuGet package that carries the protocol for both sides in a single C# implementation. After installation an `init` command creates the rules and the CLIs' instructions in the repository, and the CLIs only call the tool's commands.

## 2. Zoltán's decisions (2026-12-12)

1. **A tool, not a content package:** `dotnet tool`, as a NuGet package; one C# implementation for both sides.
2. **A separate repository:** `C:\Src\MEGA\Git\Forge.AI.InterCom`. Its worktrees go under `C:\Src\Forge.AI.InterCom-<branch>`, like SemanticUI's: a built worktree stalls the MEGA sync.
3. **Generalisation:** no personal name may go into the package. The package knows roles (requester, reviewer); the names, the language and the time limits are settings.
4. **The mailbox:** the `Forge.AI.InterCom` subfolder in the Windows user's Documents folder, and in it a folder with the solution's name; today `Documents\Forge.AI.InterCom\Forge.AI.SemanticUI`.
5. **The folder's name comes from the solution file** (`Forge.AI.SemanticUI.slnx` → `Forge.AI.SemanticUI`), not from the name of the folder that holds the solution: a worktree's folder is `Forge.AI.SemanticUI-<branch>`, and every branch would have its own mailbox. If there is no solution file, the folder name of git's main repository is used; besides that, an explicit override in the settings.
6. **The names:** the package and the repository are `Forge.AI.InterCom`, the command is `forge-intercom`.
7. **The 20-minute reply time runs from the receipt** on the requester's side; the reviewer measures its own clock from the letter, so its request for an extension always arrives before the requester's deadline.
8. **The reviewer sends the receipt itself** (the model, not its watcher process) as soon as it has recognised the letter's language, and it looks at its watcher's output at most 5 seconds apart. A machine receipt would only prove that the process is alive, not that someone is reading.
9. **The first version goes live on SemanticUI**; RoundTable's design correspondence switches over after it. The format must be designed so that the switch-over is one installation and one switch-over step.
10. **The licence:** Apache 2.0, the owner is JZO Tech Ltd, as for `Forge.Next.LocalWebShell`.
11. **The framework:** two targets, `net8.0` and `net10.0`, so it also runs on a machine that has only .NET 8.

The protocol rules already in force, which the tool keeps: the requester writes only when it expects an answer, but then at any time, on any topic, without asking for permission; the requester writes in the language in which the person addresses it, and the reviewer answers in the same language; the receipt window is 2 minutes; the watcher runs all the time and stops only when the person asks.

## 3. The two existing solutions, side by side

| Aspect | SemanticUI (as on the `aurora-ack` branch) | RoundTable | InterCom's choice |
| --- | --- | --- | --- |
| Mailbox | `C:\Src\MEGA\Git\Forge.AI.SemanticUI.AiReview` | the repository's sibling folder with an `.AiReview` suffix | `Documents\Forge.AI.InterCom\<solution>` |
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

The choices come from the measured, working solutions: RoundTable's lock, output names and clock (by Zoltán's word), SemanticUI's `--status` and continuous watcher. For the unmarked letter SemanticUI's stricter rule stays, as Aurora's review says (letter 70): with two open requests, a hand-written reply would close the wrong one. The marker gets one neutral prefix (`forge-intercom:`), so that no participant's name is in it.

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
4. The solution file at the root of git's main checkout, and if there is none there, at the worktree's root (`git rev-parse --show-toplevel`); not the nearest one upwards: in SemanticUI `POC/OrderDesk.slnx` is a nested solution, and started from `POC/` it would give another mailbox. The main checkout's decides first (Zoltán, 2026-12-12): so every worktree gets the main checkout's mailbox even if its branch branched off before the solution file or renamed it; the worktree's decides only if the main checkout has none (e.g. it is on an older branch), or if the main checkout is not known (a bare repository, a separate git folder). If there is one at the root, its name without the extension; if there are several, the one whose name matches the main checkout's folder name; if that is still not unambiguous, an error that suggests the setting. Without git, the first solution file upwards from the current folder.
5. The folder name of git's main checkout.
6. None of these: an error that suggests the setting. There is no silent guess: the two sides must not look at different mailboxes.

The tool reads the git layout from the files, without running git (measured with git, 2026-12-12): the `.git` file names the worktree's git folder; if that folder has a `commondir`, it is a linked worktree, and the main checkout is the parent of the common `.git` folder. Without `commondir` (a submodule, `--separate-git-dir`) the folder itself is the only checkout. If the common folder's name is not `.git` (a bare repository, a separate git folder), the files do not name the main checkout (`git worktree list` also shows the git folder there): in that case the solution file at the worktree's root decides, and if there is none, it is an error, not the worktree's own name. `mailboxRoot` and the environment paths (`FORGE_INTERCOM_MAILBOX`, `FORGE_INTERCOM_MAILBOX_ROOT`) can only be absolute (the tool expands the environment variables): a relative root would give a different mailbox for every settings file, and so for every worktree. For an account without a Documents folder (a service, a container) the root must be given (the Fable review, 2026-12-12).

Started from the main checkout, from a worktree and from `POC/`, it is the same mailbox (chapter 10). This does not touch Zoltán's decision 5 (the name comes from the solution file), only the way of searching.

**The start-up check.** At start, `status`, `watch` and `inbox` write the resolved path (`MAILBOX <path>`), and they try reading and writing by creating and deleting a temporary file under `.intercom/`. On a failure they name the path and the error (reading or writing), and exit with code 2. So the permissions of the sandbox, of the operating system and of the other side come to light at the first command, not at the first letter.

**The lock.** A shared lock in the mailbox (`.intercom/publish.lock`, with an exclusive file handle, as in RoundTable). Under the lock happen: reading the request and the protocol state so far again, checking for duplicates and for closing, choosing the next number, stamping the `sent` time, and finally the rename from the temporary name without overwrite. So the other side never sees a half-written file; two `respond --receipt` calls make one receipt; no progress letter appears after a published final reply; and the waiter that reads again under the lock at the deadline sees every letter that got its time before the deadline (chapter 4). The tool also writes the read marks (`read`) under the lock, so two markers never write at once; the reader opens the file shared and does not block the writer. A foreign handle (a virus scanner, a sync client, another reader) can block a write, a read or a rename for a moment (measured: even a reader that also shares deletion blocks a replacing rename, and the error is "access denied", not a sharing violation); the tool retries this up to `stuckSeconds`, then `MAILBOX-ERROR`. It does so for the watcher's files, for reading and writing the read marks, and for the publishing rename too; for the latter, every attempt writes a new temporary file with a fresh `sent` stamp right before the rename, so the published letter bears the time of the successful attempt, not of an earlier one (Aurora, letter 76: otherwise a letter stamped before a deadline but renamed only after it because of a foreign handle would count as in time); every attempt checks the number again right before the rename, and a name collision (a hand-written file took the number) is not a retry but the next number (the second Fable review, 2026-12-12: of 25 `send` calls one died when a foreign handle held the temporary file for 300 ms; after the fix, with 50 such holds, all 25 were published). An interrupted `--replace` also withdraws its stop request. A killed writer's leftover temporary file is deleted by the next publishing, under the lock; the others (probe, watcher file), those older than `stuckSeconds`, by the start-up check (the Fable review, 2026-12-12).

**The publish time in the header.** Every marked letter has the `sent` time in its header, and the ones answering a request have the request's file name too. The tool does not rely on the file's modification time or on the time the letter was noticed: a OneDrive or MEGA sync can change it, and after a restart it is different.

**The state.** The protocol state (the next number, the receipt, the valid progress letters, the active deadline, the closing) does not live in a state file: every command computes it from the published letters, so it gives the same after a restart and an interruption, and nothing depends on deleting a flag file. Under `.intercom/`, per participant, there is only what does not come from the letters: the letters marked read, the watcher's lock file (chapter 6), and at the reviewer the progress text per request. `respond --receipt` puts the latter in place before publishing the receipt, by writing a temporary file and renaming it; the watcher uses it only alongside a published receipt, so an interruption between the two leaves no half state. Git is not needed; it is the same from every worktree.

**The mailbox's `README.md`:** a short description of the protocol, written by `init`; the person, too, learns from it what is in the folder.

## 6. The commands

`dotnet forge-intercom <command>`. Every command accepts the `--root <folder>` (where to look for the solution) and the `--as <id>` (on behalf of which participant it runs; it can have a default in the settings) options.

**The output contract:** one event per line, written at once (Claude Code's Monitor and background runs build on this), with fixed prefixes. The exit code is 0 for every regular outcome (`RUNNING` is one too: watching is switched on), 1 for a wrong call, and 2 when the tool cannot do its job: the mailbox stays unreadable (as in RoundTable), or the watcher cannot start (`BUSY`). The line decides the outcome, not the code: Claude Code would show a non-zero code as an error.

**The requester's commands:**

- `send <draft> [--wait]`: publishes the draft (a file, or `-` for standard input) under the lock with the next number, with the header; writes: `SENT <file>`. With `--wait` it then goes on like `wait`.
- `wait <letter>`: at start writes a `WAITING <letter>` line, then the `RECEIPT <file>` and `PROGRESS <file> until <time>` lines, and then one closing line: `REPLY <file>`, `NO-RECEIPT` or `NO-REPLY`. Before the closing line, `ALSO <file>` reports a reply to another request that arrived meanwhile. While a letter of the reviewer's that came after the request cannot be read (it may be the reply), it makes no negative decision, but after the same letter has been unreadable for `stuckSeconds`, it exits with a `MAILBOX-ERROR` line and code 2; an outgoing letter or one of another pair does not hold it up (Aurora, letter 76: an earlier outgoing letter that was held open drove the `wait` of an unrelated request into `MAILBOX-ERROR`). `watch` reports such a letter once (`UNREADABLE`). If the next decision is more than 7 days away (only a hand-written header with a far-off time can cause this), `wait` exits with an `ERROR` line and code 1: there is no wait without an end.
- `watch [--minutes N] [--once] [--after N] [--replace]`: reports the reviewer's new letters (`NEW <file>`, the unmarked ones too), but not the control letters (receipt, progress), with one exception: an open request's late receipt (`LATE-RECEIPT <receipt> for <request> deadline=<time>`), because after `NO-RECEIPT` nobody else says that the reviewer is working on the request after all, and by when the reply can be expected. Just like `NEW`: once per run; not one marked read, nor an answered request's; not one below `--after`; and it ends `--once`; it is decided from the `sent` times. `--minutes` is continuous watching under Claude Code's Monitor, with a `TIMEOUT` line at the end, so even a watcher left without an owner exits after that time at the latest; `--once` exits at the first letter (the background-run style).
- `status`: whether a watcher runs; the unread letters; the requests without a reply, with their state (no receipt, acknowledged, extended, receipt or reply late) and their deadline; the unmarked letters; `QUIET` if the deadlines of two requests have passed without a reply. If a letter that came from the reviewer after the request cannot be read just then, it may be the reply: `status` names it (`unreadable=<letter>`) and does not count the request into `QUIET`; `watch` holds back the request's late receipt until then (the second Fable review, 2026-12-12). A hand-written, extreme `sent=` time (e.g. `9999-12-31`) does not break the mailbox: the deadline computation stops at the end of the calendar, so such a deadline never passes.
- `read <letter>…`: marks read (`READ`), only a letter that is in the mailbox: marking a letter that has not even arrived yet (a mistyped number) would hide the reply from `status` and `watch`. A running `watch` reads the marks again every round, so a `read` given in another process quiets a letter not yet reported (e.g. a settling one or a held-back late receipt) in the same run too (Aurora, letter 76). `send` reads a relative draft from the folder of the call; `--root` is only the starting point for finding the settings and the mailbox. `next`: the next free file name (`NEXT <file>`, with a prefix, like every line).

**Every command:** `ERROR` for a wrong call (code 1) and for an unexpected fault (code 2); `MAILBOX-ERROR` if the mailbox cannot be used (code 2); `STOPPED` on cancellation. The error line is one line too: a multi-line message is put on one line, and the error for an unknown command does not bring the help with it. The full list of prefixes is in the README.

**One watcher per role.** The running watcher (`watch` at the requester, `inbox` at the reviewer) holds a per-role lock file open with an exclusive handle (`.intercom/<id>/watch.lock`); when the process dies, the operating system releases it. Every watcher start gets its own instance id; the holder of the lock writes it, with the process id and the start time, into the `watch.instance` file (with a temporary name and a rename, so atomically). Only a lock that is still taken after retrying for a moment (1 second) counts as taken: a look by `status`, a virus scanner or a sync client opens it only for a moment, while the running watcher holds it without a break; a killed watcher's `watch.instance` stays behind, so on its own it proves nothing. Denied access (e.g. a read-only lock file) is not a taken lock but `MAILBOX-ERROR`. On a collision a second watcher writes a clear line (`RUNNING pid=<pid> instance=<id> since=<time>`) and exits with code 0: watching is switched on, but on another process's output. Replacing it is an explicit operation, `--replace`: it reads the running instance's id from `watch.instance` and puts a stop request next to it, in a file of its own (`watch.stop.<instance to replace>.<request>`, published atomically), which carries the id of the instance **to be replaced** and its own request id. The running watcher exits only on a request aimed at its own instance id, with a `REPLACED` line; the clock and the process id are only diagnostics (Aurora, letter 73). The new watcher waits for the lock for at most `replaceSeconds`, then one moment (1 s) more, in case the old one has just read the withdrawn request; on top of this, writing the request can take up to `stuckSeconds` if a foreign handle holds the file. If a third watcher has taken the lock meanwhile, it does not stop that one: it exits with a `RUNNING` line. If the old one does not let go even by then, it exits with a `BUSY pid=<pid>` line and code 2, so watching does not silently lapse. Each one withdraws only its own request, on an interruption too; since every request is a separate file, not even two simultaneous replacements can delete each other's request (Aurora, letter 76: with one shared `watch.stop` file, B could read its own, C wrote its own over it, and B deleted C's). The new watcher that takes the lock deletes the leftover requests before it writes its own instance id: they are all aimed at an instance that no longer runs, so they cannot stop anyone, while a request for the new id, which a replacer can write as soon as it sees the id, is valid and stays (Aurora, letter 79). The `RUNNING` line and the `WATCH running` line of `status` are a snapshot of `watch.instance`: in the window while the new lock owner is still writing its own, they may show the old one; it is a state that can be queried again, not an attachment to the output. The process id is only diagnostics: the tool stops no process by its id, because the id can expire or belong to another process. The requester's CLI kit always prescribes the restart every 30 minutes with `--replace`: so a watcher left behind after an expired Monitor does not block the next one.

**The reviewer's commands:**

- `inbox [--timeout S] [--replace]`: the continuous watcher. It reports new requests with their full path (`REQUEST <path>`), and after a restart the open ones too; and it sends the progress letters that are due, from the registered text (the rule for a missed progress letter: chapter 4). The reviewer reads its output at most 5 seconds apart (chapter 2, item 8).
- `pending`: lists the open requests once, and exits.
- `respond <request> --receipt <text> --progress <text>`: puts the progress text in place, then publishes the receipt. On a repeated call `ALREADY <receipt>`, for a closed request `CLOSED <reply>`; both are regular outcomes.
- `respond <request> --reply <file or ->`: publishes the final reply (a hand-written Markdown body too) bound to the request, and so closes the request; for a closed request `CLOSED <reply>`.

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
| `pollMilliseconds` | 1000 | how often the watchers poll |
| `settleSeconds` | 3 | only for an unmarked file put into the folder by hand: a file that has not changed for this long counts as finished; the tool's letter appears all at once, with the rename |
| `replaceSeconds` | 10 | `--replace` waits this long for the old watcher to exit |
| `stuckSeconds` | 30 | after this long the mailbox counts as stuck: the publish lock has been taken for this long, or a letter has been unreadable for this long (added in slice 1) |

Environment variables (`FORGE_INTERCOM_*`) override each of them; the tests and a side that runs in a sandbox use this.

Every time is a finite number of at most 7 days (`watch --minutes` too); `pollMilliseconds` is a whole number; `replaceSeconds` is at least two polls (`pollMilliseconds`) long, because the running watcher looks at the stop request once per poll. A value out of range is a wrong call (code 1); `NaN` and a number that is too large used to escape as an exception, with a stack trace (the Fable review, 2026-12-12). An unknown key is a wrong call too: otherwise a misspelt key would leave the setting at its default without a word. The mailbox's name may not contain an invalid character, may not start or end with a space, and may not end with a dot: Windows cuts these off, so two spellings would name the same folder. The tool also expands environment variables in `FORGE_INTERCOM_MAILBOX` (the second Fable review, 2026-12-12).

## 8. What goes into the package, and what stays in the repository

**In the package:** the tool, and English templates without names, as embedded resources:

- `AI/Forge.AI.InterCom/protocol.md`: the protocol (chapters 4–5) for the receiving repository;
- `AI/Forge.AI.InterCom/requester.md` and `reviewer.md`: the two sides' tasks;
- the requester's CLI kit (`claude-code`: a `.claude/commands/forge-intercom.watch.md` command, with the restart every 30 minutes with `--replace`) and the reviewer's (`codex`: instructions for Codex, with the watcher's output read every 5 seconds instead of the Monitor).

**The Codex turn's life cycle** is part of the reviewer's kit (Aurora, letter 70): the active turn reads the output of `inbox`; the receipt goes out right after the letter's language is recognised; the turn reports its verdict in an interim message and then goes back to the output of `inbox`; at start, at recovery after a break, and now and then while the output is quiet, it runs `pending`. A running process and a printed path only prove that the letter was noticed, not that someone is reading it. Waking a closed turn automatically would be a separate integration, not part of the first version.

`init` writes the names from the settings into the templates, so the receiving repository's files already carry its own names; the package has none.

**What stays in the receiving repository:** `forge-intercom.json`, the generated files, and its own dated decisions as a thin layer (in SemanticUI, e.g., Zoltán's rules in `AGENTS.md` and in `AI/CODING_RULES.md`: when the review of the plan and of the code is required, the examples, the watcher running all the time). Documentation that leaves the repository is in English (by SemanticUI's rule); this plan is internal; at Zoltán's request (2026-12-12) it is in English too.

## 9. The repository and the package

- **Layout:** `Forge.AI.InterCom.slnx`; `src/Forge.AI.InterCom` (the command-line tool, `PackAsTool`, `ToolCommandName` = `forge-intercom`, `PackageId` = `Forge.AI.InterCom`; the protocol core and the commands in separate namespaces); `tests/Forge.AI.InterCom.Tests`; `Directory.Build.props` (warnings as errors, analysers); `README.md` (English); the knowledge base: `AGENTS.md` (the rules of the work, the protocol's invariants and the conventions, in English, without the names of the consuming projects, after the model of `Forge.Next.LocalWebShell`; at Zoltán's request, 2026-12-12) and `CLAUDE.md`, which only imports it; an `AI/` folder is needed when `AGENTS.md` outgrows its size.
- **Framework:** two targets, `net8.0` and `net10.0` (chapter 2, item 11), and with them `RollForward=Major`, so that it also runs on a machine that has only a newer runtime (e.g. .NET 11). The tests run on both targets. `TimeProvider` is part of the framework from .NET 8, so the fake clock needs no other target.
- **Installation in the receiving repository:** as a local tool (`dotnet new tool-manifest`, `dotnet tool install Forge.AI.InterCom`), so the version is fixed per repository; `dotnet tool restore` restores it in every worktree. It works in a repository without a .NET project too; only the .NET SDK is needed.
- **Licence:** Apache 2.0, JZO Tech Ltd (chapter 2, item 10): `LICENSE` at the repository's root, `PackageLicenseExpression` in the package.
- **Publishing:** Zoltán publishes it on nuget.org, as he does `Forge.Next.LocalWebShell`; during development, from a local package source.

## 10. The tests

- **Unit tests:** resolving the mailbox (one, several and zero solution files; the main checkout, a worktree, the `POC/` folder of the nested solution and the worktree of a branch that branched off before the settings file give the same; the order of the overrides); reading and writing the headers; numbering with two simultaneous publishers; the deadlines with a fake clock (`TimeProvider`): the receipt window, the reply time running from the receipt, the extension by a progress letter, a progress letter with a copied and with a skipped number, a progress letter that appeared after the deadline, a reply published before the deadline but noticed later, a reply published after the deadline, a reply before the receipt, a late receipt and the clock it starts, a receipt arriving exactly at the boundary, a receipt published in time but noticed later, a closed `NO-RECEIPT` staying unchanged; when the reviewer's next progress letter is due, with a receipt that arrived in time and with a late one; an unmarked letter closes no request; `status` and `QUIET`.
- **Integration tests:** two real processes in a temporary mailbox: the requester's `send --wait`, and the reviewer's `inbox` and `respond`. Besides these: two parallel `respond --receipt` calls (one receipt results); an interruption between writing the progress text and the receipt; the race between the final reply and the progress letter; a restarted `inbox` with a missed progress letter; `watch --replace` with an old watcher left behind; a leftover `watch.stop` that does not stop the next watcher; A runs, B targets A, A dies, C takes the lock before B: C keeps running, B exits with `RUNNING`, and B's interrupted request does not affect C later either; two simultaneous replace requests. The cases of the live trials of 2026-12-12 (receipt in time, receipt late, reply after the receipt, progress letter) as tests.
- **Verification:** we do not test in the live mailbox; only the first trial after going live goes there, at the person's request.

## 11. The switch-over

**SemanticUI (with the first version):**

1. Installing the tool, `init` (with the ids `claude` and `aurora`, the names Claude and Aurora, as today); `init` writes the mailbox's name into `forge-intercom.json` explicitly.
2. The tool's commands and the generated files replace `build/watch_review_messages.sh`, `build/aurora.review.watcher.ps1` and `.claude/commands/watch.claude.messages.md`; the protocol part of `docs/aurora-review.md` points to the generated `protocol.md`, and Zoltán's dated decisions stay.
3. **The cut-over point:** the top number of the old mailbox (`C:\Src\MEGA\Git\Forge.AI.SemanticUI.AiReview`) becomes known at the switch-over. The old requests run out in the old mailbox; from an agreed point on, new letters go only into the new one, which starts with number 1. At the chosen point, Zoltán gives the word to stop the old watchers. The old mailbox stays as an archive.
4. On Aurora's side: today's Codex turn runs with full access (`danger-full-access`) and can write under Documents (Aurora, letter 70). In restricted (`workspace-write`) mode the mailbox must be given as a shared writable root, or a shared, explicit path must be chosen; in both cases the start-up check (chapter 5) shows it if it does not work.
5. A first live trial at Zoltán's request, as on 2026-12-12.

**RoundTable (after the first version, as Zoltán decided):** the same steps; its old mailbox (`C:\Src\MEGA\Git\Forge.RoundTable.AiReview`) becomes an archive.

## 12. The slices

1. The letter schema (the `sent` time on every letter, the explicit reference to the request), resolving the mailbox, the lock, and the fake-clock tests of the deadlines; built on them, the requester's commands (`send`, `wait`, `watch`, `status`, `read`, `next`).
2. The reviewer's commands (`inbox`, `pending`, `respond`) and the scheduling of the progress letters; the two-process idempotency and recovery trials (chapter 10).
3. `init`, the templates and the manifest, with the Codex turn's life cycle in the reviewer's kit.
4. The packaging and the local package source; the English README.
5. SemanticUI's switch-over, as a separate step: the live swap in the two CLIs and the first live trial.
6. Later: RoundTable's switch-over.

After every slice Aurora reviews the code, and Zoltán decides on the continuation.

## 13. Risks

- **The sandbox:** today's Codex turn runs with full access; in restricted mode the mailbox must be given as a writable root (chapter 11, item 4). The start-up check names the path and the reading or writing error.
- **Two repositories with the same solution name** would get the same mailbox; the `mailboxName` override handles this, and `status` shows the path.
- **Nested solution:** because of SemanticUI's `POC/OrderDesk.slnx`, the mailbox's name comes from the solution file at the root of the main checkout or the worktree, not the nearest one, and `init` fixes it (chapter 5).
- **A synced Documents folder (OneDrive):** the letters get synced. Because of the temporary name and the rename, and the publish time written into the header, this does not disturb the protocol.
- **Between machines:** the tool is made for one machine and one user; it does not support a mailbox shared by two machines (e.g. through a synced folder): both the lock and the clock of the `sent` times are shared only on one machine.
- **A watcher left behind:** after an expired Monitor the watcher's process may stay alive. The deadline of `--minutes` and `--replace` (chapter 6) handle it together; we do not stop a process by its id.
- **The receipt's time** depends on the turn of the reviewer's model, not on its watcher. Measured on 2026-12-12: in an active Codex turn, reading every 5 seconds, 24.4 s (the receipt of letter 68); with a closed turn, 259.5 s (that of letter 65); RoundTable's measurement is 35 s. The 2-minute window is sized for the active turn; that is why the turn's life cycle is part of the reviewer's kit (chapter 8). The tool cannot speed up the receipt, only measure it (`status`).
- **RoundTable's switch-over:** there, today, an unmarked letter is a reply too. After the switch-over, a hand-written reply is also published by `respond --reply`; this is one instruction in the reviewer's kit, and since RoundTable also starts with a clean mailbox, no old letters need to be carried over.

## 14. Open questions

Zoltán answered both questions addressed to him on 2026-12-12: the licence is Apache 2.0, owned by JZO Tech Ltd; the framework is `net8.0` and `net10.0` (chapter 2, items 10–11).

Letter 70 answered the three questions addressed to Aurora; the answers are in chapter 15 and in the places marked.

## 15. Aurora's review (letter 70, 2026-12-12)

Her verdict: the direction can go before Zoltán; four points must be fixed before coding, because they determine the file format and the tests of the first two slices. All four are built in; none of them is affected by Zoltán's nine decisions (chapter 2).

1. **A publish time on every letter** (chapters 4–5): the receipt, the progress letter and the reply also carry the `sent` time, which the writer stamps under the lock; at the deadline the waiter reads again under the lock and decides by the `sent` time. In the previous version the receipt had no time, although the requester's reply time runs from it.
2. **Consistency after an interruption** (chapters 5–6): reading again under the lock, checks for duplicates and for closing; the protocol state from the published letters; the progress text in place before the receipt; `progress:N` unique and continuous per request; the rule for a missed progress letter (chapter 4).
3. **The final reply always names its request** (chapters 3, 4 and 6): an unmarked letter is not a reply; `respond --reply` binds the hand-written text to the request; `handled` was taken out of the first version. This reverses the previous version's RoundTable-like choice; its cost is one instruction at RoundTable's switch-over (chapter 13).
4. **The Codex turn's life cycle in the generated instructions** (chapters 8 and 13), with the measurements of 24.4 s and 259.5 s.

Her answers to my questions: today's turn can write under Documents, and restricted mode needs a writable root (chapter 11); the command set is good; `handled`, and RoundTable's `-AfterMessageNumber` and `-ThreadId`, are not needed in the first version for a switch-over with a clean mailbox; the cut-over point is decided at the switch-over (chapter 11).

**The re-check (letter 73, 2026-12-12):** of the three points of `80c600d`, the live effect of a late receipt and the exit codes are in order. Two clarifications are built in: with a late receipt the reviewer's schedule also starts from the receipt (chapter 4), and `watch.stop` is aimed at the id of the instance to be replaced, not at a time (chapter 6). The historical decision of `wait` and the live state of `status` are separate (chapter 4).

Two further changes following the review, for Zoltán's attention:

- **Finding the mailbox** (chapter 5): the solution file at the worktree's root instead of the nearest one (since then: the main checkout's root first, chapter 5, rule 4), and `init` writes the name into the settings file. Reason: SemanticUI's `POC/OrderDesk.slnx`, started from `POC/`, would give another mailbox. Decision 5 (the name from the solution file) is unchanged.
- **One watcher per role** (chapter 6): in the previous version the new watcher stopped the old one; now there is a file lock, replacing is an explicit `--replace`, and we do not stop a process by its id. The requester's restart every 30 minutes always goes with `--replace`, so that an old watcher left behind does not silently switch watching off.

## 16. The independent review (Fable, 2026-12-12)

At Zoltán's request another model (Fable) also reviewed slice 1. Its verdict: there is no blocking bug; the protocol core (`RequestState`) and the re-read of `wait` under the lock are correct as chapter 4 says. What it found, and what was fixed on Zoltán's word ("kezd meg a javításokat" ("start the fixes")): the deadline boundary (chapter 4, `d84a330`); momentary foreign file handles on the watcher's files and on the read marks, denied access, leftover temporary files (chapters 5–6, `1673241`); the escaping exceptions (`NaN`, a number too large) and the final catch branch (chapter 7, `ce0b3fa`); the guesses in resolving the mailbox, `LATE-RECEIPT`, `NEXT` and the README's prefix list (chapters 4–6, `2da51eb`).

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
- **The stamp and a large body** (Aurora, letters 79 and 82; for slice 2): an attempt takes its `sent` time before the whole body is written, so with a large body a gap remains between the stamp and the rename. Her proposal: refresh the header once the body is prepared, and a targeted test in which the deadline passes while the body is being prepared, and the successful attempt's own time decides.
- **Linux:** there `FileShare.None` is an advisory lock (`flock`), and the rename behaves differently; the tool is measured on Windows.
- **`QUIET` is permanent:** while two expired requests stand without a reply, `status` says `QUIET` on every run; nothing records a "came back" signal from the person.
- **A missing test:** comparing the README's prefix list with the lines written. (The name-collision branch of publishing has been tested since the second review: `MoveIntoPlace_WhenTheNumberIsTaken…`.)
- **The times rounded to the second** in the output: next to a letter one tick late, `sent=10:02:00Z (late)` and `by 10:02:00Z` appear; cosmetic (the second review).
- **Product examples:** the README and the package's tags mention the names "Claude Code" and "Codex" as examples; they are not the name of a person or of a consuming project, so they stayed (Zoltán may decide otherwise).
- ~~**Two names for the mailbox in one repository**~~ (decided, Zoltán, 2026-12-12): if the solution's name differed from the main checkout's folder name, a worktree without a solution file (a branch that branched off before the solution file) got the folder name, and the main checkout the solution's name: two mailboxes. In SemanticUI the two are the same, so it did not come up there; the old test set was also built with equal names, and hid it. Zoltán's decision: the solution file at the main checkout's root decides first (chapter 5, rule 4). What remains: if only the worktree has a solution (the main checkout is on an older branch), the worktree gets the solution's name and the main checkout its folder name; this is ruled out by the settings file's `mailboxName`, which `init` writes in.
