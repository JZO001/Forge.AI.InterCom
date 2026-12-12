# The knowledge base: what to write down, and where

> Part of the project's knowledge base; the map is in `AGENTS.md`. Read this file before you add to the knowledge base or change it: when a task taught something worth keeping, when the maintainer asks for a new rule, or when you find an entry wrong.

The knowledge base is what a future session needs and cannot get from the code: what the project is for, the decisions and why they were made, what not to do, and the traps. It is not a description of the code. The code describes itself, and a second copy drifts from it.

## The bar

An entry goes in only if you can say what it would save. Ask of each candidate:

- Would a future session find it out in five minutes by reading the code? **Leave it out.**
- Does it only describe what was built? **Leave it out:** the code says that.
- Is it about one ticket, branch or bug count? **Leave it out:** version control keeps that.
- Would someone sensibly assume the opposite and lose a day to it? **That is what goes in.**

Prefer what is invisible where it matters: a rule with no trace at the place it applies, a tool that silently does nothing, a setting that looks on and is not.

**"Nothing worth keeping" is a valid and common result.** Most tasks teach nothing durable, and saying so is better than padding the knowledge base.

## Where it goes

Route each entry; do not put everything in one place.

- **`AGENTS.md`:** only what must shape every task. It is loaded into every session, so each line is a cost paid again and again, by every task, including all the ones about something else. One or two sentences, and the file that explains it. If you are not sure, it does not go here.
- **`docs/plan.md`:** the protocol, its decisions and their reasons, and the slices. A protocol decision goes into the chapter it belongs to, not into a topic file.
- **A topic file, `AI/<topic>.md`:** the explanation, the mechanism, the measurement, the worked example. Pick the file where the reader will stand when they need it, not the one its subject sounds like. A new topic file needs a row in the map in `AGENTS.md`, with its trigger.
- **A code comment:** when it explains one line and nothing else. It belongs beside that line, not in a document that will drift away from it.
- **The assistant's personal memory:** how one person likes to work. The knowledge base holds what the project needs, whoever works on it.
- **Nowhere:** the honest answer for most of what happens in a session.

## An entry

An entry is the rule or the fact, then why, then how we know. Add when and who decided for a decision:

> - Every public function gets a test in the same change. The last release broke on an untested one (decided by the maintainer, 2026-03-02; read: the release notes of 2.4).

- **Who decided** is a role ("the maintainer", "the reviewer"), never a name or an email address.
- **How we know**, in one of three ways:
  - **measured:** what was run, and what it printed;
  - **read:** which file and which member (by name: line numbers move);
  - **inferred:** say so, and say what would confirm it.
- Without its evidence an entry turns into folklore, and folklore is what people override when they are in a hurry.

## Fix before you add

Before you write anything new, check what the task proved wrong or out of date in what is already there:

- a rule the code below it contradicts;
- a "current state" that a later change has overtaken;
- a file, member or setting named that no longer exists under that name;
- advice the task followed and found wrong.

A correction is worth more than an addition. A missing entry fails to help; a wrong one misleads, and it is trusted because it is written down.

## How to write

- **In the voice and structure of the file you edit.** A section that reads like another author's gets skipped.
- **One topic, one place.** Extend the entry that is there; do not open a second one beside it.
- **When you point to something, name its file.** A section title alone breaks when the section moves.
- **Keep the header of a topic file true:** what belongs in it, and when to read it. The map row in `AGENTS.md` says the same.
- **Mind the size limits:** This project's size limits are **15 KB** for the core and **25 KB** for a topic file. The core is `AGENTS.md` with what `CLAUDE.md` imports. When a write takes a file past its limit, say so, and suggest checking the knowledge base (the `forge-kb-check` skill). The knowledge base page of the forge-agent-tree pane changes the two numbers; the tools read this line as it is written.
- **Never commit.** Writing to the knowledge base is not a decision to commit it.

## Learning on your own

At the end of a task the assistant asks whether the task taught something that clears the bar (the rule is in `AGENTS.md`). This project's setting is **writes on its own**.

- **Writes on its own** (the default):
  - It writes each entry where it belongs, with its evidence.
  - It logs each write in `AI/.kb/learn-log.md`, so every write can be reviewed and undone.
  - It ends its answer with one short line: what it wrote, and where. If it wrote nothing, it says nothing.
  - **A correction** may change an entry the task disproved, with the evidence. The log keeps the old text.
  - **A decision of a person** (a rule the maintainer set, a "won't do") is never removed or reversed on its own. The assistant lists it for the maintainer instead.
- **Proposes first:** it lists the candidates (what, where, the evidence, what it would have saved), with the corrections as their own items, and stops. It writes only what is approved. Struck items are the filter working, not a failure.

**The log** (`AI/.kb/learn-log.md`, newest first):

```
## 2026-03-02 14:05: the release checklist
- added to AI/testing.md: "Every public function gets a test in the same change." Read: the release notes of 2.4.
- corrected in AI/build.md: "A clean build takes 2 minutes." → "A clean build takes 5 minutes." Measured: `npm run build` on a clean checkout printed 4 m 51 s.
```

## The working folder

`AI/.kb/` holds the tools' backups, reports, state and the learning log. It is always ignored by version control, and never edited by hand, except that the assistant adds entries to the learning log, as above.
