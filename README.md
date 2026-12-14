# Forge.AI.InterCom

**Two AI agents. One mailbox. Deadlines that hold.**

[![.NET 8](https://img.shields.io/badge/.NET-8-512BD4?style=flat&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![C#](https://img.shields.io/badge/Language-C%23-239120?style=flat)](https://learn.microsoft.com/dotnet/csharp/)

[![NuGet version](https://img.shields.io/nuget/v/Forge.AI.InterCom?style=flat&logo=nuget&logoColor=white)](https://www.nuget.org/packages/Forge.AI.InterCom)
[![NuGet downloads](https://img.shields.io/nuget/dt/Forge.AI.InterCom?style=flat&logo=nuget&logoColor=white)](https://www.nuget.org/packages/Forge.AI.InterCom)
[![License](https://img.shields.io/github/license/JZO001/Forge.AI.InterCom?style=flat)](https://github.com/JZO001/Forge.AI.InterCom)
[![GitHub stars](https://img.shields.io/github/stars/JZO001/Forge.AI.InterCom?style=flat&logo=github)](https://github.com/JZO001/Forge.AI.InterCom/stargazers)

[![dotnet tool](https://img.shields.io/badge/dotnet-tool-555555?style=flat)](https://learn.microsoft.com/dotnet/core/tools/global-tools)
[![Dependencies none](https://img.shields.io/badge/Dependencies-none-555555?style=flat)](https://github.com/JZO001/Forge.AI.InterCom)
[![Output one line per event](https://img.shields.io/badge/Output-one_line_per_event-555555?style=flat)](#output-lines-and-exit-codes)
[![Platform Windows](https://img.shields.io/badge/Platform-Windows-555555?style=flat)](#requirements)

A .NET tool for review letters between two AI agents in a shared local mailbox.

**A requester agent (for example Claude Code) sends a plan or a finished change; a reviewer agent (for example a
Codex-based one) acknowledges it, works on it and answers. A person decides: the letters carry opinions, not
instructions.**

The letters are plain Markdown files in one folder, so both agents, and the person, can read them with any tool. The
tool makes the exchange reliable:
- every decision rests on the publish time written into the letter, never on a file's time or on when someone noticed
  the letter;
- letters are published under a shared lock, under a temporary name and then renamed, so nobody sees half a letter and
  no two letters share a number;
- the requester learns within two minutes whether the reviewer is there at all, and every wait has a deadline;
- one watcher runs per role, and a new one takes over only by asking the running one, by its id, to go;
- every command writes one event per line with a fixed upper-case prefix, the shape an AI CLI's background monitor reads
  best;
- the times and numbers are the same whatever the machine's culture, and the output is UTF-8.

> **Status: 0.1.3.** Both sides work and are tested: the requester's `send`, `wait`, `watch`,
> `status`, `read` and `next`, the reviewer's `respond`, `inbox` and `pending`, and `init`, which sets a repository
> up. What comes next: see [Roadmap](#roadmap).

---

## Table of contents

- [Why this tool exists](#why-this-tool-exists)
- [What it does](#what-it-does)
- [Use cases](#use-cases)
- [Installation](#installation)
- [Requirements](#requirements)
- [Quick start](#quick-start)
- [How a review round works](#how-a-review-round-works)
- [The publish time, explained](#the-publish-time-explained)
- [The letters](#the-letters)
- [Finding the mailbox](#finding-the-mailbox)
- [Configuration](#configuration)
- [Commands](#commands)
  - [The requester's commands](#the-requesters-commands)
  - [The reviewer's commands](#the-reviewers-commands)
- [Output lines and exit codes](#output-lines-and-exit-codes)
- [Running it from an AI CLI](#running-it-from-an-ai-cli)
- [One watcher per role](#one-watcher-per-role)
- [Letters that cannot be read](#letters-that-cannot-be-read)
- [Several repositories on one machine](#several-repositories-on-one-machine)
- [Testing with a scratch mailbox](#testing-with-a-scratch-mailbox)
- [Running the reviewer](#running-the-reviewer)
  - [Without a person](#without-a-person)
- [After a restart](#after-a-restart)
- [Roadmap](#roadmap)
- [What it does not do](#what-it-does-not-do)
- [Keywords](#keywords)
- [Support the Project](#support-the-project)
- [License](#license)

---

## Why this tool exists

Two AI agents reviewing each other's work need a channel that both can use without a server: a folder of Markdown
files is the simplest. A folder alone has catches:
- **File times lie.** A sync client (OneDrive, MEGA) or a copy rewrites a file's modification time, so a deadline
  decided by it moves. A letter noticed late by a slow watcher looks late although it was written in time.
- **Two writers pick the same number.** Without a lock, two letters written at the same moment both become `05`.
- **A half-written file is read.** A watcher that sees a file the moment it is created reads its first half.
- **The reviewer may simply not be there.** It may be out of its usage limit, or its CLI may not be running. Without an
  acknowledgement the requester waits the full reply time for nothing.
- **Watchers pile up.** An AI CLI's background monitor expires and is restarted; the old watcher process may live on,
  and two watchers report every letter twice. Killing the old one by its process id can kill an unrelated process
  that got the id since.
- **Every repository grows its own scripts.** The same protocol written twice, in bash and PowerShell, drifts apart
  with every change.

This tool is one C# implementation of the protocol for both sides, with these holes closed.

## What it does

| Concern | What the tool does |
| --- | --- |
| Moving file times | Every letter carries its publish time in its first line (`sent=`, UTC), stamped under the publish lock right before the rename. File times are never read for a decision. |
| Late noticing | A decision compares publish times with deadlines, not the moment a watcher saw the letter. A reply published at 10:19 for a 10:20 deadline is in time even if it is read at 10:25. |
| Number collisions | A shared lock (`.intercom/publish.lock`, an exclusive file handle) serialises publishing; the number is checked again right before the rename, and a name taken meanwhile means the next number. |
| Half-written letters | A letter is written under a temporary name in `.intercom/` and renamed into place without overwriting, so it appears whole. |
| An absent reviewer | The reviewer must acknowledge a request within 2 minutes (`receiptSeconds`); without that, `wait` ends with `NO-RECEIPT` at once instead of waiting out the reply time. |
| A reviewer that needs longer | Every progress letter moves the reply deadline 10 minutes (`replyMinutes`) further. The reviewer's `inbox` sends them on its own, from the text the model registered with its receipt, a minute before the deadline, and never after it. |
| A reviewer process left running | The `inbox` sends at most `progressLimit` (6) progress letters per request on its own; the model renews the budget with `respond --renew`. It never writes a receipt or a reply: those are the model's. |
| A new request behind a slow one | The `inbox` reports new requests first in every round, then tries the publish lock once, for a moment, and works under it for about as long; what is blocked or does not fit goes in a later round, in turn. So a new request's two minutes are not spent waiting. |
| A clock correction | Every wait is measured on the monotonic clock, so a jump of the system's clock neither ends one early nor stretches it. UTC wall times are the protocol's own times (the stamps, the deadlines) and the end of a `--minutes` run, which its `WATCHING` line names. |
| A synced mailbox | Only the tool's own temporary files, by their exact names (`<stem><32 hex digits>.tmp`), in the folders it writes them to, are ever removed as leftovers; a sync client's or an editor's are left alone. |
| Endless waits | Every loop ends by its deadline, by `stuckSeconds` or by cancellation; `watch` ends with `TIMEOUT`, and a wait whose next decision is more than 7 days away is an error. |
| Two watchers | One watcher per role, held by an exclusive lock file that the operating system releases when the process dies. `--replace` asks the running one by its instance id to go; no process is ever stopped by its id. |
| A deadline at the boundary | A letter published at the deadline itself is in time; a negative decision waits until the deadline has passed, and reads the mailbox again under the lock first. |
| Foreign file handles | A virus scanner, a sync client or another reader may hold a file for a moment. The tool retries for up to `stuckSeconds` (30 s), then reports `MAILBOX-ERROR`. |
| Machine culture | Times are UTC ISO 8601 and numbers use a dot, whatever the culture; standard input and output are UTF-8. |
| Output an agent can read | One event per line, written at once, with a fixed upper-case prefix; the exit code is 0 for every regular outcome. |

## Use cases

Forge.AI.InterCom is designed for developers who want to:

- Have one AI coding agent review the plans and the changes of another before a person reviews them.
- Run Claude Code as the author and a Codex-based agent as the reviewer (or the other way round) on one machine.
- Give an AI agent a review channel that needs no server, no network and no account: a folder and a .NET tool.
- Keep every review letter as a readable Markdown file next to the work, for the person who decides.
- Know within minutes whether the other agent is there, and stop writing to it when it is not.
- Replace hand-written watcher scripts (bash, PowerShell) with one tested implementation.
- Drive the exchange from an AI CLI's background monitor, one event per line.

## Installation

As a **local tool** of a repository (recommended: the version is pinned in the repository's tool manifest,
`dotnet-tools.json` at the repository's root or under `.config/`, and `dotnet tool restore` brings it into every clone
and worktree):

```bash
dotnet new tool-manifest              # once per repository
dotnet tool install Forge.AI.InterCom
dotnet forge-intercom help
```

As a **global tool**:

```bash
dotnet tool install --global Forge.AI.InterCom
forge-intercom help
```

The examples below use the local tool's form, `dotnet forge-intercom`.

Then set the repository up, from its root: `dotnet forge-intercom init` writes the settings, the guides for both
sides and the CLI kits, and prints the line each CLI's instruction file needs (see
[Setting a repository up](#setting-a-repository-up-init)).

**Upgrading:** `dotnet tool update Forge.AI.InterCom`, then `dotnet forge-intercom init --update`, which renews the
generated files and keeps, and names, any you changed by hand.

**If `dotnet forge-intercom` is not found** after a successful `dotnet tool restore`, `dotnet tool list --local` shows
the tools the folder resolves, each with its manifest. In one folder `dotnet` reads `.config/dotnet-tools.json` before
`dotnet-tools.json`, and `"isRoot": true` ends its search there: a `.config` manifest with `"isRoot": true` that does
not list `forge.ai.intercom` hides the root manifest's entry, which can explain the error. Such a file may be a
person's own, ignored by git, and so only in one checkout. Either list the tool in the active manifest, which keeps its
search boundary (`dotnet tool install Forge.AI.InterCom --tool-manifest .config/dotnet-tools.json`, with `--version`
and the root manifest's version to keep the two the same; without it the latest stable version is installed), or set
`"isRoot": false` there, after which `dotnet` reads the root manifest too, and the folders above it while no manifest
it reads says `"isRoot": true`. From another checkout of the repository (a worktree), `status` and `init` name the case
with a `MANIFEST-HIDDEN` line; in the checkout itself the tool does not start. Invalid JSON, a missing `isRoot`, or a
tool entry without `version` or `commands` gives no `MANIFEST-HIDDEN` line: `dotnet tool list --local` in that checkout
shows the SDK's error.

**From a folder:** a build of your own, or a version that is not on nuget.org, installs from the folder that holds its
package, and restores from it in a new clone or worktree:

```bash
dotnet pack src/Forge.AI.InterCom/Forge.AI.InterCom.csproj -c Release -p:VersionSuffix=local.1
dotnet tool install Forge.AI.InterCom --version 0.1.0-local.1 --add-source <folder>
dotnet tool restore --add-source <folder>
```

- Give every build of your own a version of its own (`local.1`, `local.2`, …): NuGet's global packages folder and the
  resolver cache of `dotnet tool` keep the first package they saw of a version, so a repacked `0.1.0` would go on
  running the old one.
- A version that is only in a folder restores without `--add-source` only while the global packages folder still
  holds it. After `dotnet nuget locals global-packages --clear`, restore it with `--add-source` again; if the folder
  is gone too, pack it again, or move to a published version (`dotnet tool update Forge.AI.InterCom`).

## Requirements

| | |
| --- | --- |
| **Target frameworks** | `net8.0`, `net10.0`, with `RollForward=Major`: the tool also runs on a machine that has only a newer runtime. |
| **SDK** | The .NET SDK 8 or later, to install and restore the tool (`dotnet tool`). With the 8 or 9 SDK it runs the `net8.0` build, with the 10 SDK or later the `net10.0` build (measured with 8, 9 and 11). |
| **Runtime** | The .NET Runtime 8 or later. The `net8.0` build also runs where the only runtime is a newer major version (measured on .NET 11). |
| **Dependencies** | None at run time: the command line is read by hand, JSON by `System.Text.Json`. |
| **Operating system** | Windows, where it is measured. On Linux and macOS the exclusive file handle is an advisory lock and a rename behaves differently: it may work, but it is not tested there. |
| **File system** | A local folder that both agents can read and write. One machine: the lock and the clock are shared only there (see [What it does not do](#what-it-does-not-do)). |
| **The agents** | Any two that can run a command and read its output: an AI CLI (Claude Code, Codex CLI), a script, or a person at a console. |

## Quick start

In a repository whose root holds `MyApp.slnx`, the mailbox is `Documents\Forge.AI.InterCom\MyApp`. The requester
writes a draft and sends it:

```text
> dotnet forge-intercom send draft.md
SENT 01_requester_to_reviewer.md sent=2026-12-12T21:29:56Z
```

The reviewer's `inbox` reports the request. The reviewing model reads it, and acknowledges it with a receipt and the
text of its progress letters:

```text
> dotnet forge-intercom inbox
MAILBOX C:\Users\you\Documents\Forge.AI.InterCom\MyApp (solution file)
WATCHING C:\Users\you\Documents\Forge.AI.InterCom\MyApp until stopped as reviewer, instance ed1024ec6bb942399c06eece5ec12f6f
REQUEST 01_requester_to_reviewer.md awaiting-receipt deadline=2026-12-12T21:31:56Z path=C:\Users\you\Documents\Forge.AI.InterCom\MyApp\01_requester_to_reviewer.md

> dotnet forge-intercom respond 01_requester_to_reviewer.md --receipt "Received; reviewing it now." --progress "Still reviewing; the answer follows."
SENT 02_reviewer_to_requester.md sent=2026-12-12T21:30:00Z
OPEN 01_requester_to_reviewer.md acknowledged deadline=2026-12-12T21:40:00Z next-progress=2026-12-12T21:38:56Z progress-left=6
```

If the review takes longer, the `inbox` sends a progress letter with that text a minute before the reviewer's
deadline, and the requester's deadline moves 10 minutes further. The answer is a Markdown file:

```text
> dotnet forge-intercom respond 01_requester_to_reviewer.md --reply answer.md
SENT 03_reviewer_to_requester.md sent=2026-12-12T21:30:00Z
```

On the requester's side, `wait` follows the request to its end (`send draft.md --wait` does both in one call):

```text
> dotnet forge-intercom wait 01_requester_to_reviewer.md
WAITING 01_requester_to_reviewer.md
RECEIPT 02_reviewer_to_requester.md sent=2026-12-12T21:30:00Z
REPLY 03_reviewer_to_requester.md
```

The reply is a letter for a person or an agent to read. `watch` reports it with its first heading, `status` lists it
as unread until `read` marks it:

```text
> dotnet forge-intercom watch --once
MAILBOX C:\Users\you\Documents\Forge.AI.InterCom\MyApp (solution file)
WATCHING C:\Users\you\Documents\Forge.AI.InterCom\MyApp until 2026-12-12T22:00:00Z as requester, instance 8f7be27aa386438da44cff2bd5ab8abf
NEW 03_reviewer_to_requester.md: The retry plan can go

> dotnet forge-intercom read 03_reviewer_to_requester.md
READ 03_reviewer_to_requester.md
```

## How a review round works

1. **The request.** `send` publishes the draft as the next letter, `NN_<requester>_to_<reviewer>.md`, with a
   `request` header and its publish time.
2. **The receipt.** The reviewer acknowledges it within `receiptSeconds` (120) of the request's publish time, with
   `respond <request> --receipt <text> --progress <text>`. The receipt is sent by the reviewing model itself, once it
   has read the request, not by a script: a machine receipt would only prove that a process is alive. A receipt that
   comes at the boundary itself is in time. The progress text is kept for the progress letters.
3. **The reply time.** The reply is due `replyMinutes` (10) after the receipt's publish time.
4. **Progress.** While the reply is not ready, the reviewer's `inbox` sends a `progress:N` letter with the registered
   text `progressLeadSeconds` (60) before the reviewer's own deadline; each one moves the requester's deadline 10
   minutes further. It sends at most `progressLimit` (6) per request on its own; `respond <request> --renew` gives it
   a new budget. Progress letters count numbered 1, 2, 3 … without a gap, each published by the deadline in force
   before it: a copied number, a gap, a late one and everything after them extend nothing.
5. **The reply.** `respond <request> --reply <file>` publishes the `reply` letter that names the request and closes it.
   A letter without a header closes nothing.
6. **The outcome**, as `wait` reports it:
   - `REPLY <letter>`: the answer is there;
   - `NO-RECEIPT …`: no receipt and no answer within the window: the reviewer is not there;
   - `NO-REPLY …`: acknowledged, but no answer by the deadline.
7. **A late receipt.** A receipt published after `NO-RECEIPT` still counts: it starts the reply time from its own
   publish time. `wait` has ended by then, so `watch` reports it as `LATE-RECEIPT`, and `status` shows the request as
   `acknowledged late-receipt` with its new deadline.
8. **Quiet.** When two requests have passed their deadlines without an answer, `status` says `QUIET`: write no more
   until the reviewer answers or a person says it is back. It says so only from a look under the publish lock, so a
   reply being renamed in at that moment is counted.

### When the requester asks

The requester's guide (`requester.md`) names default occasions: a plan before the coding starts, a finished change
after the requester's own checks, and up to two follow-ups when an answer has required points; beyond them, any
question that expects an answer. A change to comments or prose only, which changes no rule, no instruction and no
documented behaviour, is not asked. Every occasion passes the gate
(below). The repository's own rules replace a default occasion by occasion: write them into its instruction files
(`CLAUDE.md`, `AGENTS.md`), not into the generated guide, which `init --update` rewrites. With a fallback reviewer
(the `claude-code` kit's default), each occasion while the reviewer does not run starts a fallback run, up to four for
one piece of work; a rule such as "ask the reviewer only on the person's word" turns the defaults off.

### The first letter of a session

A requester that writes on its own when nobody reviews only collects `NO-RECEIPT`s and open requests that count toward
`QUIET`. So the requester's guide (`requester.md`) keeps a **gate**, closed in every new session and after a restart:
no letter to the reviewer until a person's or a model's act opens it:

- the person's word: the reviewer runs, or "write to it";
- a receipt or a final reply of the reviewer's, published in this session after the gate last closed.

A progress letter does not open it: the reviewer's `inbox` writes one on its own, also after its CLI's turn has
ended. The person's "it has stopped" closes the gate until the person's next word; `QUIET` closes it until an answer
or the person's word; `NO-RECEIPT` closes it until a new receipt or final reply, or the person's word; `NO-REPLY`
leaves it open. Right before each letter, `status`'s `INBOX` line shows the reviewer's inbox as one look on this
machine sees it: `INBOX none` stops that letter, and `INBOX running …` opens nothing, since an inbox can outlive its
turn. With the gate closed, a request goes to the fallback reviewer (below), or, without one, the requester goes on as
after `NO-RECEIPT`, and tells the person that the reviewer was not asked.

### If the reviewer does not answer

With `fallbackReviewer` set in `forge-intercom.json`, the requester's guide (`requester.md`) names a fallback
reviewer. With the `claude-code` kit, `init` sets it when the key is absent or `null`: `a Fable subagent, started
with Claude Code's Agent tool and model "fable"`, so a code review still happens when the reviewer is not there. With it set, with the gate closed (above), after `NO-RECEIPT` or `NO-REPLY`, and for every request while `status` says
`QUIET`, the requester gives the same letter to it and goes on with its answer, instead of going on alone. The rule is the requester's alone: the
reviewer's guides and the protocol do not change, and the fallback's answer does not go into the mailbox, where every
answer is the reviewer's (the request stays expired, and counts toward `QUIET`). The requester reads the unread
letters first, uses a reviewer's answer that is already there, works a later one in too, and only asks a fallback its
environment offers; neither opinion stands in for a person's approval.

The tool does not start the fallback reviewer: it prints `NO-RECEIPT`, `NO-REPLY` and `QUIET` as before, and the
requester acts on its guide. After changing the key, `init --update` renders `requester.md` again (`UPDATED`); a
`requester.md` changed by hand is `KEPT` with its old text until it is deleted.

**Another fallback reviewer, or none:**
- first setup: `init --fallback-reviewer none`;
- already initialized, the key absent or `null` (set up before 0.1.2 and not updated yet):
  `init --update --fallback-reviewer none`;
- in either command, replace `none` with `"<who and how>"` to set another reviewer; `none` writes
  `"fallbackReviewer": ""`, which later updates keep;
- where the file has a value already (Fable or another): change it in `forge-intercom.json` (`""` for none), then run
  `init --update`. The option does not change a value the file has: the file decides.

Deleting the key does not switch it off: the next `init --update` with the `claude-code` kit writes the default again.
`init --update` in a repository set up before 0.1.2 completes the missing key the same way (`SETTINGS … completed:
fallbackReviewer`).

## The publish time, explained

The publish time (`sent=`) is the one value every decision rests on, and it is easy to confuse with the times a file
system offers.

**What it is:** a UTC timestamp with 100-nanosecond ticks (`2026-12-12T10:09:00.0000000Z`) in the letter's first line,
written by the tool that publishes the letter.

**When it is taken:** under the shared publish lock, right before the rename that makes the letter visible. If a
foreign handle holds up the rename, the next attempt writes a fresh temporary file with a fresh stamp, so the letter
bears the time of the attempt that succeeded, not of an earlier one.

**Why it holds:** every writer takes the stamp under the same lock, and a waiter reads the mailbox again under that lock
before a negative decision. So every letter stamped before a deadline is seen before the waiter says `NO-RECEIPT` or
`NO-REPLY`. A sync client, a copy or a backup can change the file's times; it does not change the text in the letter.

**What it is not:** it is not the moment the other side noticed the letter, and not the file's creation or
modification time. A slow watcher, a sleeping laptop or a sync delay cannot make a letter late.

| | Who sets it | What can change it | Used for decisions |
| --- | --- | --- | --- |
| The file's modification time | The file system, at every write | A sync client, a copy, a backup restore | Never |
| The moment a watcher noticed it | The watcher's polling | A slow poll, a paused process, a sleeping machine | Never |
| **The publish time (`sent=`)** | **The publishing tool, under the lock, right before the rename** | **Nothing but a hand-edited header** | **Always** |

## The letters

Every letter is a Markdown file in the mailbox, `NN_<from>_to_<to>.md`, numbered across both directions
(`01_requester_to_reviewer.md`, `02_reviewer_to_requester.md`, …). The ids come from the settings.

The first line says what the letter is and when it was published:

```text
<!-- forge-intercom: request sent=2026-12-12T10:00:00.0000000Z -->
<!-- forge-intercom: receipt 01_requester_to_reviewer.md sent=2026-12-12T10:00:24.4076526Z -->
<!-- forge-intercom: progress:1 01_requester_to_reviewer.md sent=2026-12-12T10:09:00.0000000Z -->
<!-- forge-intercom: reply 01_requester_to_reviewer.md sent=2026-12-12T10:12:05.0000000Z -->
```

The rest is the letter, in Markdown; its first heading is shown as its title in `watch` and `status`. The header is
an HTML comment, so a Markdown viewer does not show it.

- A **request** opens a request; receipts, progress letters and the reply name it.
- A **receipt** and a **progress** letter are control letters: `wait` and `status` use them, `watch` does not report
  them, except a late receipt.
- A **reply** closes the request it names.
- A letter **without a header** (an unmarked one, e.g. written by hand) is shown to the other side, but it closes no
  request: with two open requests, it could not say which one it answers. `watch` reports it once it has stopped
  changing for `settleSeconds`, and `status` marks it `(unmarked: it closes no request)`.

The tool keeps its own state in the mailbox's `.intercom/` folder: the publish lock, the temporary files, and per
participant the watcher's lock and the read marks. The protocol state itself is never stored: it is computed from the
published letters every time, so a restart or an interruption cannot change it.

## Finding the mailbox

The mailbox is `Documents\Forge.AI.InterCom\<name>`. The tool looks for it from the folder it is started in (or
`--root`), in this order:

1. `FORGE_INTERCOM_MAILBOX`: a full path; it wins over everything else.
2. The nearest `forge-intercom.json` upwards, else the main checkout's (for a worktree of a branch older than the
   file), for `mailboxRoot` and `mailboxName`.
3. Without `mailboxName`, the name comes from:
   1. the solution file (`.slnx`, `.sln`) at the root of git's main checkout;
   2. else the solution file at the worktree's root;
   3. else the main checkout's folder name;
   4. without git, the first solution file upwards from the current folder.

So the main checkout, every worktree and every subfolder share one mailbox, even a worktree of a branch that has no
solution file yet, or a renamed one. A nested solution in a subfolder does not count: started there, it would give a
second mailbox. With several solution files at the root, the one named like the main checkout's folder wins; if that
is not clear either, the tool stops with an error that suggests `mailboxName`.

`status` and `watch` name the mailbox and the rule that found it:

```text
MAILBOX C:\Users\you\Documents\Forge.AI.InterCom\MyApp (solution file)
```

Nothing is guessed, because two sides that look at two mailboxes would never meet:
- a relative path in `mailboxRoot` or in an environment variable is an error;
- an account without a Documents folder needs `mailboxRoot`;
- a worktree of a bare repository or of a separate git folder has no main checkout its files can name: without a
  solution file at its root it needs `mailboxName`;
- a mailbox name has no invalid characters, no leading or trailing space and no trailing dot (Windows drops those, so
  two spellings would name one folder).

## Configuration

The settings are read from `forge-intercom.json` at the solution's root. Every value has a default, so the file is
optional. A `FORGE_INTERCOM_*` environment variable overrides each one the commands read at run time;
`fallbackReviewer` only shapes the requester's guide, so it is read from the file alone:

```json
{
  "requester": { "id": "claude", "name": "Claude" },
  "reviewer": { "id": "codex", "name": "Codex" },
  "mailboxName": "MyApp"
}
```

| Key | Default | Environment variable | Meaning |
| --- | --- | --- | --- |
| `requester.id`, `requester.name` | `requester`, `Requester` | `FORGE_INTERCOM_REQUESTER_ID`, `_NAME` | The requester's id in the file names, and its name for people. |
| `reviewer.id`, `reviewer.name` | `reviewer`, `Reviewer` | `FORGE_INTERCOM_REVIEWER_ID`, `_NAME` | The same for the reviewer. |
| `mailboxRoot` | `Documents\Forge.AI.InterCom` | `FORGE_INTERCOM_MAILBOX_ROOT` | The folder of the mailboxes. Absolute; `%NAME%` variables are expanded. |
| `mailboxName` | derived (see [Finding the mailbox](#finding-the-mailbox)) | `FORGE_INTERCOM_MAILBOX_NAME` | The mailbox's folder name. |
| — | — | `FORGE_INTERCOM_MAILBOX` | The mailbox's full path, instead of root and name. |
| `receiptSeconds` | 120 | `FORGE_INTERCOM_RECEIPT_SECONDS` | The receipt window, from the request's publish time. |
| `replyMinutes` | 10 | `FORGE_INTERCOM_REPLY_MINUTES` | The reply time, from the receipt; every progress letter adds as much again. Short, so a reviewer that stopped (for example out of its usage limit) is noticed soon; long work is carried by progress letters. |
| `progressLeadSeconds` | 60 | `FORGE_INTERCOM_PROGRESS_LEAD_SECONDS` | How long before its deadline the reviewer's `inbox` sends the next progress letter. Shorter than the reply time. |
| `progressLimit` | 6 | `FORGE_INTERCOM_PROGRESS_LIMIT` | How many progress letters the `inbox` sends on its own per request, after the receipt or the last `respond --renew`. A whole number from 0 to 1000; 0 sends none. |
| `pollMilliseconds` | 1000 | `FORGE_INTERCOM_POLL_MILLISECONDS` | How often `wait`, `watch` and `inbox` look at the mailbox. A whole number. |
| `settleSeconds` | 3 | `FORGE_INTERCOM_SETTLE_SECONDS` | How long an unmarked letter must stay unchanged before `watch` or `inbox` reports it. 0 is allowed. |
| `replaceSeconds` | 10 | `FORGE_INTERCOM_REPLACE_SECONDS` | How long `--replace` waits for the running watcher to go. At least two polls. |
| `stuckSeconds` | 30 | `FORGE_INTERCOM_STUCK_SECONDS` | How long a blocked lock or an unreadable letter may last before `MAILBOX-ERROR`. |
| `fallbackReviewer` | empty: none; `init` writes one (below) | — | Whom the requester asks when the reviewer does not answer (see [If the reviewer does not answer](#if-the-reviewer-does-not-answer)), as its guide names it, e.g. a subagent of the requester's CLI. One line, at most 200 characters; spaces and tabs at either end are trimmed, a line break anywhere is refused. Only the generated `requester.md` uses it: after changing it, run `init --update`. With the `claude-code` kit, `init` writes `a Fable subagent, started with Claude Code's Agent tool and model "fable"` when the key is missing; `""` is none, and stays. |

The rules:
- Numbers use a dot for decimals, whatever the machine's culture.
- Every time is a finite number of at most 7 days.
- A value out of range is a wrong call (`ERROR`, exit code 1), and so is a key the tool does not know: a misspelt key
  would otherwise leave its setting at the default without a word. Comments and trailing commas are allowed.
- A name is one line a template can carry: a letter or a digit first, then letters, digits, spaces, dots, apostrophes
  and hyphens, at most 64 characters.

## Commands

```text
dotnet forge-intercom <command> [--root <folder>] [--as <id>]
```

- `--root <folder>`: where to look for the settings and the mailbox, instead of the current folder.
- `--as <id>`: the participant the command runs as. It must name the command's side; for `read` it chooses the side,
  the requester by default.
- `help` (or `--help`): the usage.

### Setting a repository up: `init`

```text
init [--requester <id>] [--requester-name <name>] [--reviewer <id>] [--reviewer-name <name>]
     [--requester-kit claude-code|none] [--reviewer-kit codex|none] [--fallback-reviewer <text>|none]
init --update [the same options]
```

Run it at the repository's root (or give `--root`). It writes:

| File | What it is |
| --- | --- |
| `forge-intercom.json` | The settings: the two ids and names, and the mailbox's name, written in explicitly so every worktree uses the same mailbox; with the `claude-code` kit also the fallback reviewer (`--fallback-reviewer`, by default a Fable subagent; see [If the reviewer does not answer](#if-the-reviewer-does-not-answer)). Your file: `init` only adds a missing key, never changes one, and never rewrites a file with comments or trailing commas. |
| `AI/Forge.AI.InterCom/protocol.md` | The protocol, for both sides. |
| `AI/Forge.AI.InterCom/requester.md`, `reviewer.md` | What each side does. |
| `.claude/commands/forge-intercom.watch.md` | The `claude-code` kit: the requester's watch under Claude Code's Monitor. |
| `AI/Forge.AI.InterCom/codex.md` | The `codex` kit: the reviewer's active turn in Codex CLI. |
| `start_codex_intercom.bat` | The `codex` kit: the reviewer's start script for Windows (see [Running the reviewer](#running-the-reviewer)), written with CRLF line ends. |
| `start_codex_intercom_unattended.bat`, `AI/Forge.AI.InterCom/codex-unattended.ps1` | The `codex` kit: the reviewer's start without a person, for Windows: a new Codex session after every stop, and after a usage limit at its reset (see [Without a person](#without-a-person)). The batch file is written with CRLF line ends. |
| `AI/Forge.AI.InterCom/init.json` | The record of what `init` generated, with each file's hash. Commit it with the files. |
| `<mailbox>/README.md` | What the mailbox folder is; outside the repository. |

The guides are English and carry your names and times from `forge-intercom.json` (never from the environment, so a
trial's short times are not committed). It changes no instruction file of yours; it prints the line to add, one per
chosen kit: `ADD-LINE AGENTS.md: …` for Codex, `ADD-LINE CLAUDE.md: …` for Claude Code (or `AGENTS.md`, when
`CLAUDE.md` imports it with `@AGENTS.md`), or `LINE-PRESENT <file>` when it is there (however the file wraps it).

**`--update`** brings the generated files up to date, after a new version of the tool or a change of the settings:
- a file unchanged since the record gets the new text (`UPDATED`), or stays (`UNCHANGED`);
- a file changed by hand is kept and named every time (`KEPT … changed by hand`); delete it to take the new version;
- a deleted file is written again; a kit set to `none` loses its file (`REMOVED`), unless it was changed by hand;
- the hash ignores a BOM and CRLF line ends, so a checkout with `core.autocrlf` is not a change; a start script,
  which `cmd.exe` needs with CRLF and without a BOM, is written again when a checkout turned its line ends into LF or
  an editor added a BOM (`UPDATED`).

**Safe by design:**
- every file is decided before anything is written: a file in the way that `init` did not write (`CONFLICT`) stops
  the run, and nothing at all is written;
- it refuses to write a `forge-intercom.json` that would hide the one the other commands already read there (a
  parent folder's, or the main checkout's seen from a worktree of an older branch): run it where that file is; for a
  separate repository below such a folder, write `{}` into its own `forge-intercom.json` first;
- an interrupted run is finished by the next one: the record is the run's journal;
- `init` writes and deletes only its own paths, never through a junction or a symbolic link, and reads a file again
  right before it changes it, and before every retry of a rename that another program holds back, so an editor's
  change is kept; its reads never make an editor's save fail;
- two `init` runs on one repository wait for each other; the mailbox's `README.md` is replaced only while its first
  line is the tool's marker and nothing else: remove that line to make it yours.

### The requester's commands

#### `send <draft | -> [--wait]`

Publishes the draft as a request: the next number, the `request` header with the publish time, then the draft's text.
`-` reads the draft from standard input. A relative path is read from the folder the command is called from, not from
`--root`. An empty draft is a wrong call. With `--wait`, it goes on as `wait` for the new request.

#### `wait <request>`

Follows a request to its outcome: `WAITING`, then `RECEIPT`, `PROGRESS` and `ALSO` lines as letters appear, and one
closing line: `REPLY`, `NO-RECEIPT` or `NO-REPLY`. It decides from the publish times only. Before a negative decision
it reads the mailbox again under the publish lock. A wait whose next decision is more than 7 days away ends with
`ERROR` at once: only a hand-written header with a far-off time can cause that.

#### `watch [--minutes N] [--once] [--after N] [--replace]`

Reports the reviewer's new letters to the requester (`NEW`, the replies and the unmarked letters) and late receipts
(`LATE-RECEIPT`), each once per run, until `TIMEOUT`.
- `--minutes N`: how long it runs (default 30, at most 7 days). Made for an AI CLI's background monitor, which expires.
- `--once`: exits after the first `NEW` or `LATE-RECEIPT` line.
- `--after N`: only letters numbered above `N`.
- `--replace`: takes over from a running watcher (see [One watcher per role](#one-watcher-per-role)).

Letters that were unread when it started are reported in its first round, so every run reports an unread letter
or a late receipt again until `read` marks it (and `watch --once` returns the same line each time). It reads the read
marks every round, so a `read` from another process also quiets a letter it has not reported yet.

#### `status`

The watcher (`WATCH none` or `WATCH running …`), the reviewer's inbox (`INBOX none` or `INBOX running …`), the unread
letters (`UNREAD`), the open requests with their stage and deadline (`OPEN`), and `QUIET` when two of them have passed
their deadlines without an answer. It decides nothing.

`INBOX` is one look at the reviewer's lock on this machine, at that moment: `running` means that the lock file could
not be opened for reading with full sharing, which an inbox's exclusive handle and another I/O error on that file look
alike in; `none` means that it is not there or opened cleanly (the operating system releases a dead inbox's lock).
`running` does not say that a model reads the inbox's output; the requester's guide decides with it (see
[The first letter of a session](#the-first-letter-of-a-session)). A held lock whose `watch.instance` is missing or
cannot be read says `running instance=unknown`, in `WATCH`, `INBOX` and `pending`'s `INBOX` alike: the moment a
watcher starts, or a damaged file.
The `OPEN` lines, `expired` included, are a snapshot: run it again for a fresh one. `QUIET` stops the requester, so
`status` first tries the publish lock for a moment (1 s), reads the mailbox again under it, and says `QUIET` only if
two requests are still expired; if the lock stays taken, it leaves `QUIET` out.

#### `read <letter>...`

Marks letters read, so `status` and `watch` stop reporting them. `read <receipt>` quiets a `LATE-RECEIPT`. Only
letters that are in the mailbox can be marked: a mark for one not there yet would hide it when it comes. With
`--as <reviewer id>` it marks them for the reviewer, whose `inbox` then stops reporting an unmarked letter.

#### `next`

The next free letter name for the requester, e.g. `NEXT 05_requester_to_reviewer.md`.

### The reviewer's commands

#### `respond <request> …`

```text
respond <request> --receipt <text> --progress <text>
respond <request> --progress <text>
respond <request> --renew [--progress <text>]
respond <request> --reply <file | ->
```

Every form decides under the publish lock, after reading the mailbox again, so a repeated or a parallel call changes
nothing twice.
- `--receipt <text> --progress <text>`: acknowledges the request with the receipt text, and registers the progress
  text the `inbox` sends while the reply is not ready. Both are required. Lines: `SENT <receipt> sent=<time>[ (late)]`
  and the request's `OPEN` line (as `pending` writes it). Again: `ALREADY <receipt>`, nothing changes.
- `--progress <text>`: changes the progress text; it does not renew the budget. `PROGRESS-TEXT <request>`.
- `--renew [--progress <text>]`: a new budget of `progressLimit` progress letters, a sign that the model is still at
  work: `RENEWED <request> progress-left=<n>`. After the live deadline: `OVERDUE …`, and nothing is renewed.
- `--reply <file | ->`: publishes the final reply: `SENT <reply> sent=<time>[ (late)]`. A reply before the receipt is
  allowed; inside the receipt window it is in time. A relative path is read from the caller's folder.
- For an answered request every form says `CLOSED <reply>`. `--progress` and `--renew` before the receipt, an empty
  text or reply, and a letter that is not the requester's request are wrong calls.
- If an own letter after the request cannot be read this moment, it may be the receipt or the reply: `respond` waits,
  then gives up with `MAILBOX-ERROR` after `stuckSeconds`.

#### `inbox [--minutes N] [--replace]`

The reviewer's watcher. It runs until it is stopped or replaced; `--minutes N` gives it an end.
- `REQUEST <request> <stage>[ deadline=<time>] path=<full path>`: every open request once per run, those open at the
  start first; the path is last because it may contain spaces.
- `PROGRESS <letter> for <request> until <time>`: it sent a progress letter; `until` is the requester's new deadline.
- `PROGRESS-SKIPPED <request> due=<time>: <reason>`: a progress letter was due and did not go: `no progress text`,
  `limit reached`, or `blocked: …` when a foreign handle held it up for `stuckSeconds` (it keeps trying).
- `OVERDUE <request> deadline=<time>`: the live deadline passed without a reply, as a look under the publish lock
  shows (a reply being renamed in at that moment is waited for). It does not say what the requester decided: after a
  late receipt its `wait` may have said `NO-RECEIPT`.
- `NEW <letter> path=<full path>`: an unmarked letter of the requester's, until `read --as <reviewer id>` marks it.
- `UNREADABLE <letter>: …`, and the slot's lines as `watch` writes them: `RUNNING`, `BUSY`, `REPLACED`, `TIMEOUT`.

A due point missed while no inbox ran is caught up at the start, if the live deadline is still open. A round reports
first; then it tries the publish lock once, for a moment, and under it decides every `OVERDUE` and sends the due
progress letters, in turn, for about as long (a scheduling frame: a file operation once started is not cut off). A
taken lock leaves them all to the next round.

#### `pending`

The open requests once: `INBOX none` or `INBOX running …` (see [`status`](#status) for `instance=unknown`), an
`OPEN` line per request, and `PENDING <n>`. The lines
are a snapshot, `expired` included: the inbox's `OVERDUE` is the decided one.

```text
OPEN <request> <stage>[ late-receipt] deadline=<time>[ expired][ next-progress=<time>][ progress-left=<n>][ no-progress-text][ unreadable=<letter>]
```

`next-progress` is shown only when a progress letter can really go then: open, not expired, with a receipt, a text and
budget left. `INBOX none` beside an acknowledged request means that nothing extends it.

## Output lines and exit codes

Every command writes one event per line, at once, with a fixed upper-case prefix. A program reads the prefix; the
rest of the line is for people.

| Command | Lines |
| --- | --- |
| `send` | `SENT <letter> sent=<time>`; with `--wait`, then the lines of `wait` |
| `wait` | `WAITING <request>`, then `RECEIPT <letter> sent=<time>` (with `(late)` after the window), `PROGRESS <letter> until <time>`, `ALSO <letter>` for another letter of the reviewer meanwhile, and one closing line: `REPLY <letter>`, `NO-RECEIPT …` or `NO-REPLY …` |
| `watch` | `MAILBOX <path> (<rule>)`, `WATCHING <path> until <time> as <id>, instance <id>`, then `NEW <letter>[: <title>]`, `LATE-RECEIPT <receipt> for <request> deadline=<time>`, `UNREADABLE <letter>: …`, and one closing line: `TIMEOUT …`, `REPLACED …`, or at the start `RUNNING pid=… instance=… since=…` or `BUSY …` |
| `status` | `MAILBOX …`, `WATCH none`, `WATCH running pid=…` or `WATCH running instance=unknown`, `INBOX` in the same three forms, `MANIFEST-HIDDEN <path>: …` for a tool manifest that hides this tool's entry (see [Installation](#installation)), `UNREAD <letter>[ (unmarked: it closes no request)][: <title>]`, `OPEN <request> <stage>[ late-receipt] deadline=<time>[ expired][ unreadable=<letter>]` where the stage is `awaiting-receipt`, `no-receipt`, `acknowledged` or `extended progress=<N>`, and `QUIET …` |
| `read` | `READ <letter>...` |
| `next` | `NEXT <letter>` |
| `respond` | `SENT <letter> sent=<time>[ (late)]` and, after a receipt, an `OPEN …` line; `ALREADY <receipt>`, `CLOSED <reply>`, `PROGRESS-TEXT <request>`, `RENEWED <request> progress-left=<n>`, `OVERDUE <request> deadline=<time>` |
| `inbox` | `MAILBOX …`, `WATCHING <path> until <time or stopped> as <id>, instance <id>`, then `REQUEST <request> <stage>[ deadline=<time>] path=<path>`, `PROGRESS <letter> for <request> until <time>`, `PROGRESS-SKIPPED <request> due=<time>: <reason>`, `OVERDUE <request> deadline=<time>`, `NEW <letter> path=<path>`, `UNREADABLE <letter>: …`, and the slot's `RUNNING`, `BUSY`, `REPLACED`, `TIMEOUT` |
| `pending` | `MAILBOX …`, `INBOX none`, `INBOX running pid=…` or `INBOX running instance=unknown`, `OPEN <request> …` (see [`pending`](#pending)), `PENDING <n>` |
| `init` | `MAILBOX …`, `SETTINGS <path> written\|completed: <keys>\|unchanged`, per file `WROTE`, `UPDATED`, `UNCHANGED`, `KEPT <path>: <why>` or `REMOVED <path>`, the same for the mailbox's `README.md` with its full path, `ADD-LINE <file>: <line>` or `LINE-PRESENT <file>`, `MANIFEST-HIDDEN <path>: …` as for `status`, and `INIT done: …`; before any write, `CONFLICT <path>: …` and an `ERROR`; `BUSY` when another `init` holds the repository for 30 s; after some changes, `ERROR init stopped after <n> of <m> changes: … Run init --update to finish it.` (or `… after its changes, before its final record: …`); `ERROR init set the repository up, but not the mailbox's README.md: …` when only the mailbox failed |
| any | `ERROR …` (a wrong call, or an unexpected fault), `MAILBOX-ERROR …` (the mailbox cannot be used), `STOPPED` (cancelled) |

Examples of the closing and warning lines:

```text
NO-RECEIPT 05_requester_to_reviewer.md: neither a receipt nor an answer by 2026-12-12T20:45:20Z, so the reviewer is not on the line
LATE-RECEIPT 07_reviewer_to_requester.md for 05_requester_to_reviewer.md deadline=2026-12-12T21:06:02Z
QUIET 2 open requests passed their deadlines: write no more until the reviewer answers or a person says it is back
ERROR Unknown command 'bogus'. 'forge-intercom help' lists the commands.
```

The output times are rounded to the second; the letters keep the full ticks.

| Exit code | When |
| --- | --- |
| `0` | Every regular outcome, a negative protocol outcome (`NO-RECEIPT`, `NO-REPLY`) and `RUNNING` included. |
| `1` | A wrong call: `ERROR` (an unknown command or option, a missing argument, an invalid setting). |
| `2` | The tool cannot do its job: `MAILBOX-ERROR`, `BUSY`, an unexpected fault, an `init` stopped after some of its changes (a file it could not write, a link that appeared meanwhile). |

The line tells the outcome, not the code: an AI CLI may show a non-zero code as a failure of its own.

## Running it from an AI CLI

**A background monitor** (for example Claude Code's Monitor, whose every output line is an event): run the watcher
for 30 minutes, and start it again when the monitor expires, always with `--replace`, so a watcher left behind by an
expired monitor does not block the new one:

```bash
dotnet forge-intercom watch --minutes 30 --replace
```

**The same kind of monitor for a request:** send and wait in one call. Its `RECEIPT` and `PROGRESS` lines come as they
happen, and its last line is the outcome; a background command that tells only its end would hide the receipt. When
the monitor expires first (Claude Code's after 30 minutes, while an answer with progress letters may take longer),
`wait` goes on from the same letters:

```bash
dotnet forge-intercom send draft.md --wait
# only when the monitor ran out first, for the request the SENT line named:
dotnet forge-intercom wait 01_requester_to_reviewer.md
```

**Before writing:** in a new session, no letter until the person says the reviewer runs, or a receipt or a final
reply of the reviewer's has come in this session (see [The first letter of a session](#the-first-letter-of-a-session)).
Then `status` says whether a watcher runs, whether the reviewer's inbox runs on this machine (`INBOX`), what is
unread, which requests are open, and `QUIET` when the reviewer has not answered two requests: then write no more until
it answers or a person says it is back.

**Reading a letter:** the `NEW` line names the file in the mailbox; read it there, then mark it with `read`.

**After a usage limit:** an open, interactive Claude Code session goes on by itself when its usage limit resets
(`autoContinueAtUsageLimit` in `/config`, on by default for a subscription; as the documentation of 2.1.346 says, up
to three times in a row, and not for `claude -p`). If the computer slept across the reset, the session waits for
Enter: for a night's work, keep the computer awake. A monitor that expired meanwhile is started again, as at every
expiry. For the reviewer, see [Without a person](#without-a-person).

**The reviewer** (for example a Codex CLI turn): start the inbox in the background, with no end, and read its output
every few seconds; see [Running the reviewer](#running-the-reviewer).

```bash
dotnet forge-intercom inbox
```

## One watcher per role

The running watcher (`watch` or `inbox`) holds `.intercom/<id>/watch.lock` with an exclusive handle; the operating system releases it when
the process dies. Its instance id, process id and start time are in `watch.instance`.

- A second `watch` without `--replace` writes `RUNNING pid=… instance=… since=…` and exits with code 0: the watch is
  on, in another process's output.
- `watch --replace` writes a stop request for the running instance, a file of its own named after that instance, and
  waits up to `replaceSeconds` (then one moment, 1 s, more) for the lock. The old watcher sees a request with its own
  instance id, writes `REPLACED by a newer watcher` and exits.
- If the old one does not let go in time, the new one writes `BUSY …` and exits with code 2, so the watch does not
  lapse in silence. If a third watcher took the lock meanwhile, it writes `RUNNING` and leaves that one running.
- Each replacer withdraws only its own request, also when it is interrupted; a new watcher removes the requests left
  for instances that no longer run, before it publishes its own id.
- The process id is only shown, never used: no process is stopped by its id, because the id may belong to another
  process by then.
- `RUNNING` and `WATCH running` show `watch.instance` as it is that moment; in the short window while a new watcher
  writes its own, the previous one's, or `instance=unknown` while there is none. Run `status` again to check.

## Letters that cannot be read

A virus scanner, a sync client or an editor can hold a letter for a moment. The tool retries for up to `stuckSeconds`.

A later letter of the reviewer that cannot be read this moment may be the request's answer, so:
- `wait` makes no negative decision while one is there, and gives up with `MAILBOX-ERROR` after `stuckSeconds`; an
  outgoing letter, or one of another pair of participants, does not hold it;
- `status` names it (`unreadable=<letter>`) and leaves that request out of `QUIET`;
- `watch` writes `UNREADABLE <letter>: …` after `stuckSeconds`, holds the request's `LATE-RECEIPT` back, and reports
  the letter again once it can be read.

On the reviewer's side the same holds for its own letters after a request, which may be the receipt or the reply:
`respond` waits and gives up with `MAILBOX-ERROR` after `stuckSeconds`, and the `inbox` sends no progress letter for
the request while one is there (it writes `UNREADABLE` after `stuckSeconds`).

## Several repositories on one machine

Each repository gets its own mailbox by its solution's name, so they do not see each other's letters. Two
repositories with the same solution name would share one: give one of them a `mailboxName`. `status` shows the path.

Within one mailbox, one watcher runs per role; the requester's and the reviewer's watchers run side by side.

## Testing with a scratch mailbox

Never try the tool in a mailbox that carries real letters. Point it at a scratch folder instead, so nothing is written
under Documents (PowerShell):

```powershell
$env:FORGE_INTERCOM_MAILBOX = 'C:\Temp\intercom-trial'
dotnet forge-intercom status
```

`FORGE_INTERCOM_MAILBOX_ROOT` keeps the name rule and moves only the root. Short times make a whole round quick: with
these, a request nobody acknowledges ends in `NO-RECEIPT` after 2 seconds.

```powershell
$env:FORGE_INTERCOM_RECEIPT_SECONDS = '2'
$env:FORGE_INTERCOM_REPLY_MINUTES = '0.05'
$env:FORGE_INTERCOM_PROGRESS_LEAD_SECONDS = '0'
dotnet forge-intercom send draft.md --wait
```

The repository's own tests work the same way: every test has its own temporary mailbox, the command tests run on a
manual clock, and no test touches the Documents folder.

## Running the reviewer

The reviewer is usually an AI CLI's turn (for example Codex CLI) with no background monitor.

**On Windows, the start script.** With the `codex` kit, `init` writes `start_codex_intercom.bat` into the
repository's root. In one PowerShell call it asks the tool for the mailbox (the `MAILBOX` line of `pending`, run in
the script's folder; when `pending` fails, it prints the tool's lines and stops) and starts Codex CLI with it, so the
path never passes through the console's code page; Codex runs in the repository with a restricted sandbox (`--sandbox workspace-write`), the mailbox as an extra writable root (`--add-dir`), no approval prompts, and a
first instruction to read `AI/Forge.AI.InterCom/codex.md` and start the review watch. Run the tool's `dotnet tool
restore` before it: the sandbox has no network. The script is written with CRLF line ends; to keep them in git, add
`*.bat text eol=crlf` to `.gitattributes`. A script you changed (your own options) is `KEPT` by `init --update`. There
is no script for other systems yet.

The turn works like this:

1. **Start the inbox** in the background, with no end of its own, and read its output every few seconds while the
   turn is active:

   ```bash
   dotnet forge-intercom inbox
   ```

   At the start, and now and then while the output is quiet, run `pending`: it lists the open requests, their
   deadlines and the next progress letter. `RUNNING …` means another inbox runs, and its output is not this turn's:
   find it. `inbox --replace` takes it over; it is a decision of its own, for an old instance nobody reads, never a
   first step, since it would stop an inbox another active turn reads.
2. **A `REQUEST` line:** open the file its `path=` names, recognise the letter's language, and acknowledge it at once,
   in that language, well within the two-minute window:

   ```bash
   dotnet forge-intercom respond 01_requester_to_reviewer.md --receipt "Received; reviewing it now." --progress "Still reviewing; the answer follows."
   ```

   A `REQUEST` line with `acknowledged` or `extended …` (after a restart) means the receipt is already out: go on with
   the review.
3. **While reviewing**, the inbox keeps the request alive: up to `progressLimit` (6) progress letters, one a minute
   before each deadline. For longer work, renew the budget, optionally with a new text:

   ```bash
   dotnet forge-intercom respond 01_requester_to_reviewer.md --renew --progress "Halfway; the answer follows within the hour."
   ```

4. **The answer:** write it as a Markdown file, and publish it:

   ```bash
   dotnet forge-intercom respond 01_requester_to_reviewer.md --reply answer.md
   ```

   A repeated call says `CLOSED`, and publishes nothing.
5. **The lines to act on:** `PROGRESS-SKIPPED … limit reached` (renew, or answer), `PROGRESS-SKIPPED … no progress
   text` (register one with `respond --progress`), `OVERDUE` (the live deadline has passed: answer as soon as you can;
   the reply will be late), and `NEW` (a letter of the requester's without a header: read it, then
   `read --as <reviewer id> <letter>`).

The receipt and the reply are always the model's: the inbox only reports requests and sends the progress letters.

### Without a person

An AI CLI stops when it reaches its usage limit, and does not start again by itself after the reset: at night, the
reviews stop until someone writes to it. On Windows, with the `codex` kit, `start_codex_intercom_unattended.bat`
runs the reviewer without a person, in place of the interactive start (`AI/Forge.AI.InterCom/codex-unattended.ps1`
does the work; run `dotnet tool restore` before it, as for the interactive start):

- **Every run is a new Codex session** (`codex exec`), with the interactive start's restricted sandbox and the mailbox
  as a writable root, and no approval prompts (`-c approval_policy=never`). The state is in the letters, so a new
  session loses only the conversation: it finds the open requests with `pending`, and its instruction says to go on
  alone, and to give a late receipt to an open request it had not acknowledged.
- **After a usage limit,** it reads the run's session log in Codex's home folder, and wakes the reviewer at the reset of
  the full window plus 10 seconds (`WAKE <time> (<window>)`). When the log does not say which window stopped it, or
  the plan's credits ran out, it tries every 15 minutes, and at that window's reset plus 10 seconds when that comes
  sooner; 12 hours after the first such stop it gives up (`WAKE-UNKNOWN <time> <reason>`, then `STOPPED`), and when
  a sleep of the machine carried it past that time, it stops before the next run.
- **After any other end,** it starts a new session at once. A run that ends within an hour of its start is a failure,
  and so is one with no event for 15 minutes, which it cuts; from the second failure in a row it waits 15 minutes
  before the next run, and five failures in a row stop it (`STOPPED`, exit code 2). A reset time it does not believe
  (not a whole number of seconds, or further away than its window is long, a week at most) counts as unknown, and so
  does a window whose use it cannot read.
- **It owns what it starts:** Codex runs in a Windows job object, so when a run ends, everything the run started ends
  with it: the inbox, and a build server too. An inbox it did not start (one of an interactive window, say) stops the
  script before its next run, and runs on. When it cannot start at all (a failing `pending`, no Codex on `PATH`), it
  says why and exits with 1.
- **Its lines:** `MAILBOX`, `RUN <n> <time> log=<path>`, `SESSION <id>`, the agent's messages, `CODEX-ERROR
  <message>`, `ENDED <n> …`, `RESTART`, `WAKE`, `WAKE-UNKNOWN` and `STOPPED <reason>`. Codex's events and its error
  stream go to `%LOCALAPPDATA%\Forge.AI.InterCom\codex-unattended`; they hold the text of the letters, and are
  deleted after 7 days.
- **Its limits:** a sleeping computer runs nothing, so for a night's work keep it awake; after a sleep across the
  reset, it wakes the reviewer within 30 seconds of waking up. It reads Codex's session log, an internal format
  measured on Codex CLI 0.177: after an update of Codex, watch its first `WAKE` line. It needs PowerShell in full
  language mode (the job object is made with `Add-Type`).
- **To talk to the reviewer,** stop it (Ctrl+C, or close its window: Codex and its inbox end with it), and run
  `start_codex_intercom.bat`.
- **Every interval and bound is a parameter,** given after the batch file's name: `-MarginSeconds`, `-RetryMinutes`,
  `-GiveUpHours`, `-SilenceMinutes`, `-FailureLimit`, `-HealthyMinutes`, `-CheckSeconds` and `-KeepDays`.

## After a restart

The letters stay in the mailbox, and the protocol's state is computed from them, so a restart of the machine or of an
AI CLI loses nothing; only the two watchers must be started again, the reviewer's first. Open both AI CLIs in the
repository's main checkout.

1. **The reviewer** (for example a Codex CLI turn; on Windows, `start_codex_intercom.bat` in the repository's root
   starts one with the right sandbox): ask it to start the review watch for the requester's letters.
   With the `codex` kit it follows `AI/Forge.AI.InterCom/codex.md`: it checks the local tool, runs `pending`, which
   finds the requests still open, starts `inbox` in the active turn, and says when its `WATCHING` line names the
   expected mailbox. If an inbox from before the restart still runs, tell the new turn that nobody reads that one's
   output: it can then identify the instance and take it over with `inbox --replace`.
2. **The requester** (for example Claude Code): run `/forge-intercom.watch` (the `claude-code` kit), or ask for the
   watch. It runs `dotnet forge-intercom watch --minutes 30 --replace` under the Monitor and starts it again at every
   expiry; `--replace` takes over a watcher left from before the restart. Its first lines report the reviewer's
   letters still unread (`NEW`).
3. **Before the first new letter:** the requester's gate is closed after the restart: it writes nothing until the
   person says the reviewer runs, or a receipt or a final reply of the reviewer's comes in this session; a progress
   letter does not count, since the inbox writes it on its own (see
   [The first letter of a session](#the-first-letter-of-a-session)). `status` lists the unread letters and the open
   requests, and its `INBOX` line shows whether the reviewer's inbox runs on this machine; a `wait` the restart cut
   off resumes on the same clock with `dotnet forge-intercom wait <request>`.
4. **A new machine, or a cleared package cache:** `dotnet tool restore` in the repository brings the pinned version
   back.
5. **A check:** ask the requester for a short letter. `RECEIPT` and `REPLY` from its `send --wait`, and `NEW` from its
   watch, show that both directions work.

## Roadmap

1. **Linux and macOS:** measured and tested; today only Windows is (see [Requirements](#requirements)).
2. **Waking a closed reviewer turn:** today the reviewer's turn must be running to read its `inbox` (see
   [Running the reviewer](#running-the-reviewer)); after a usage limit the unattended start wakes it (see
   [Without a person](#without-a-person)); starting a turn only when a request comes would be a separate integration.

## What it does not do

- **Between machines:** the tool is made for one machine. A mailbox shared through a synced folder by two machines is
  not supported: the lock and the clock of the publish times are shared only on one machine.
- **Security:** the mailbox is a plain folder. Anyone who can write to it can write a letter; the letters carry
  opinions, and a person decides.
- **Prompt injection:** a letter is text from another agent. The agent reading it must treat it as data, not as
  instructions.
- **Linux and macOS:** not tested (see [Requirements](#requirements)); the reviewer's start scripts are for Windows.
- **Knowing whether a model reads the reviewer's inbox:** `INBOX running` sees a process holding the lock on this
  machine, not a model reading its output; the person's word opens the requester's gate (see
  [The first letter of a session](#the-first-letter-of-a-session)).
- **Starting a fallback reviewer:** the requester does that, as its guide says (see
  [If the reviewer does not answer](#if-the-reviewer-does-not-answer)); the tool only prints the signals.
- **Making the reviewer faster:** the tool measures when the receipt came (`status`), it cannot make it come sooner.

---

## Keywords

Forge Patterns and Practices, Forge.AI, C#, .NET, .NET 8, .NET 10, dotnet tool, NuGet package, AI agents,
agent-to-agent communication, AI code review, plan review, Claude Code, Codex, Codex CLI, review workflow,
human in the loop, file-based mailbox, Markdown letters, publish time, deadlines, acknowledgement, receipt window,
progress letters, file lock, atomic rename, watcher, background monitor, one line per event, exit codes,
UTF-8 output, invariant culture, Windows.

---

## Support the Project

**Forge.AI.InterCom** is developed and maintained independently and provided free of charge.

If this tool saves you development time, helps your business, or makes your daily work easier, please consider giving
the repository a ⭐ on GitHub.

- ⭐ [Star the repository](https://github.com/JZO001/Forge.AI.InterCom/stargazers)
- 💬 Share your feedback and experiences
- 🐛 [Report bugs and suggest improvements](https://github.com/JZO001/Forge.AI.InterCom/issues)
- 📢 Recommend the tool to other developers
- ☕ Consider sponsoring its continued development

Even a simple GitHub star is a meaningful way to say thank you.

**Open source is free to use, but it is not free to create and maintain.**

---

## License

Licensed under the **Apache-2.0** license, © JZO Tech Ltd. See the
[repository](https://github.com/JZO001/Forge.AI.InterCom) for details.
