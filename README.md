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

`Documents\Forge.AI.InterCom\<name>`, where the name comes from the solution file at the repository's root (so the main checkout, every worktree and every subfolder share one mailbox), or from `mailboxName` in `forge-intercom.json`. `FORGE_INTERCOM_MAILBOX` sets a full path instead.

## The requester's commands

```
dotnet forge-intercom send <draft | -> [--wait]
dotnet forge-intercom wait <request>
dotnet forge-intercom watch [--minutes N] [--once] [--after N] [--replace]
dotnet forge-intercom status
dotnet forge-intercom read <letter>...
dotnet forge-intercom next
```

Every command writes one event per line with a fixed prefix (`SENT`, `WAITING`, `RECEIPT`, `PROGRESS`, `REPLY`, `NO-RECEIPT`, `NO-REPLY`, `ALSO`, `NEW`, `TIMEOUT`, `RUNNING`, `REPLACED`, `BUSY`, `MAILBOX`, `OPEN`, `UNREAD`, `UNREADABLE`, `QUIET`). The exit code is 0 for every regular outcome, a negative protocol outcome included, 1 for a wrong call, and 2 when the tool cannot do its job (an unusable mailbox, or `BUSY`).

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

Numbers use a dot for decimals, whatever the machine's culture. Every time is a finite number of at most 7 days; `pollMilliseconds` is a whole number, and `replaceSeconds` is at least two polls long. A value out of range is a wrong call.

## Licence

Apache 2.0, © JZO Tech Ltd.
