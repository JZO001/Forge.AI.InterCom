# Forge.AI.InterCom

A .NET tool for letters between two AI agents in a shared mailbox: a requester (for example Claude Code) sends a plan or a finished change, and a reviewer (for example a Codex-based agent) acknowledges it, works on it and answers. A person decides; the letters carry opinions, not instructions.

**Status:** in development. The requester's side works; the reviewer's commands, `init` and the packaging follow.

## The protocol in short

- Every letter is a Markdown file, `NN_<from>_to_<to>.md`, whose first line says what it is and when it was published:

  ```text
  <!-- forge-intercom: request sent=2026-12-12T10:00:00.0000000Z -->
  <!-- forge-intercom: receipt 01_requester_to_reviewer.md sent=2026-12-12T10:00:24.4076526Z -->
  <!-- forge-intercom: progress:1 01_requester_to_reviewer.md sent=2026-12-12T10:19:00.0000000Z -->
  <!-- forge-intercom: reply 01_requester_to_reviewer.md sent=2026-12-12T10:22:05.0000000Z -->
  ```

- The reviewer acknowledges a request within two minutes of its publication, or it counts as absent.
- The requester waits 20 minutes from the receipt for the answer; every progress letter adds 20 more.
- Every decision rests on the publish times in the letters, never on file times or on when a letter was noticed. Letters are published under a shared lock, with a temporary name and a rename, so nobody sees half a letter and no two letters share a number.
- A letter without the first-line marker is shown to the other side but closes no request.

## The mailbox

`Documents\Forge.AI.InterCom\<name>`, where the name comes from the solution file at the main checkout's root (so the main checkout, every worktree and every subfolder share one mailbox, even a worktree of a branch without the solution file or with a renamed one), else from the solution file at the worktree's root, else from the main checkout's folder name, or from `mailboxName` in `forge-intercom.json`. `FORGE_INTERCOM_MAILBOX` sets a full path instead (environment variables in it, `%NAME%`, are expanded). A mailbox name has no invalid characters, no leading or trailing space and no trailing dot: Windows drops those, so two spellings would name one folder. A worktree of a bare repository or of a separate git folder has no main checkout that its files name: without a solution file at its root it needs `mailboxName`. Nothing is guessed: two sides must never look at two mailboxes, so a relative path in `mailboxRoot` or in the environment is an error, and so is an account without a Documents folder that sets no root.

## The requester's commands

```
dotnet forge-intercom send <draft | -> [--wait]
dotnet forge-intercom wait <request>
dotnet forge-intercom watch [--minutes N] [--once] [--after N] [--replace]
dotnet forge-intercom status
dotnet forge-intercom read <letter>...
dotnet forge-intercom next
```

Every command writes one event per line, at once, with a fixed upper-case prefix:

| Command | Lines |
| --- | --- |
| `send` | `SENT <letter> sent=<time>`; with `--wait`, then the lines of `wait` |
| `wait` | `WAITING <request>`, then `RECEIPT <letter> sent=<time>` (with `(late)` after the window), `PROGRESS <letter> until <time>`, `ALSO <letter>` for another letter of the reviewer meanwhile, and one closing line: `REPLY <letter>`, `NO-RECEIPT …` or `NO-REPLY …` |
| `watch` | `MAILBOX <path> (<rule>)`, `WATCHING <path> until <time> …`, then `NEW <letter>[: <title>]`, `LATE-RECEIPT <receipt> for <request> deadline=<time>` (the reviewer acknowledged after the window, when `wait` had already said `NO-RECEIPT`), `UNREADABLE <letter>: …`, and one closing line: `TIMEOUT …`, `REPLACED …`, or at the start `RUNNING pid=… instance=… since=…` or `BUSY …` |
| `status` | `MAILBOX …`, `WATCH none` or `WATCH running pid=…`, `UNREAD <letter>[ (unmarked: it closes no request)][: <title>]`, `OPEN <request> <stage>[ late-receipt] deadline=<time>[ expired][ unreadable=<letter>]` where the stage is `awaiting-receipt`, `no-receipt`, `acknowledged` or `extended progress=<N>`, and `QUIET …` |
| `read` | `READ <letter>...` |
| `next` | `NEXT <letter>` |
| any | `ERROR …` (a wrong call, or an unexpected fault), `MAILBOX-ERROR …` (the mailbox cannot be used), `STOPPED` (cancelled) |

`watch` reports an unread letter and a late receipt again in the first round of every run, until `read` marks it: `read <receipt>` quiets a `LATE-RECEIPT`, or `watch --once` returns the same line each time. A running `watch` reads the marks every round, so a `read` from another process also quiets a letter it has not reported yet.

A later letter of the reviewer that cannot be read this moment may be a request's answer: `wait` makes no negative decision while one is there (and gives up with `MAILBOX-ERROR` after `stuckSeconds`; an outgoing letter or one of another pair does not hold it), `status` names it as `unreadable=` and leaves that request out of `QUIET`, and `watch` holds the request's `LATE-RECEIPT` back.

One watcher runs per role. `--replace` asks the running one, by its instance id, to go, in a request file of its own, and waits up to `replaceSeconds` for it to let go, then one moment (1 s) more; writing the request may take up to `stuckSeconds` while another handle holds the file. `RUNNING` and `WATCH running` show the instance file as it is that moment (in the short window while a new watcher writes its own, the previous one's): run `status` again to check.

No wait is without an end: `wait` ends with `ERROR` when its next decision is more than 7 days away, which only a hand-written header with a far-off time can cause.

A letter published at a deadline itself is in time: `wait` decides `NO-RECEIPT` or `NO-REPLY`, and `status` says `expired`, only once the deadline has passed.

`read` marks only letters that are in the mailbox: a mark for one not there yet would hide it from `status` and `watch` when it comes. A relative draft path for `send` is read from the folder the command is called from; `--root` only says where to look for the settings and the mailbox.

The exit code is 0 for every regular outcome, a negative protocol outcome and `RUNNING` included, 1 for a wrong call (`ERROR`, a missing command too), and 2 when the tool cannot do its job (`MAILBOX-ERROR`, `BUSY`, an unexpected fault). The line tells the outcome, not the code. `help` prints the usage.

## Settings

`forge-intercom.json` at the solution's root; every value has a default, and a `FORGE_INTERCOM_*` environment variable overrides it:

| Key | Default | Environment variable |
| --- | --- | --- |
| `requester.id`, `requester.name` | `requester`, `Requester` | `FORGE_INTERCOM_REQUESTER_ID`, `_NAME` |
| `reviewer.id`, `reviewer.name` | `reviewer`, `Reviewer` | `FORGE_INTERCOM_REVIEWER_ID`, `_NAME` |
| `mailboxRoot` | `Documents\Forge.AI.InterCom` | `FORGE_INTERCOM_MAILBOX_ROOT` |
| `mailboxName` | the root solution's name | `FORGE_INTERCOM_MAILBOX_NAME` |
| `receiptSeconds` | 120 | `FORGE_INTERCOM_RECEIPT_SECONDS` |
| `replyMinutes` | 20 | `FORGE_INTERCOM_REPLY_MINUTES` |
| `progressLeadSeconds` | 60 | `FORGE_INTERCOM_PROGRESS_LEAD_SECONDS` |
| `pollMilliseconds` | 1000 | `FORGE_INTERCOM_POLL_MILLISECONDS` |
| `settleSeconds` | 3 | `FORGE_INTERCOM_SETTLE_SECONDS` |
| `replaceSeconds` | 10 | `FORGE_INTERCOM_REPLACE_SECONDS` |
| `stuckSeconds` | 30 | `FORGE_INTERCOM_STUCK_SECONDS` |

Numbers use a dot for decimals, whatever the machine's culture. Every time is a finite number of at most 7 days; `pollMilliseconds` is a whole number, and `replaceSeconds` is at least two polls long. A value out of range is a wrong call, and so is a key the tool does not know (a misspelt key would otherwise leave its setting at the default without a word). `mailboxRoot` is an absolute path; environment variables in it (`%NAME%`) are expanded.

## Licence

Apache 2.0, © JZO Tech Ltd.
