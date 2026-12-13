---
description: Creating a commit message for the actual changes than do the commit
---

Write me a description of what I changed in the current solution code. This text is for a "git commit". Do not include any information about the AI or its creator in the commit text.

Put the text into a new git commit and execute it. Do not push the commit into the repository.

Before doing the commit, always run the tests from the folder "tests". If something is failing, do not commit and report the issue.

If you have any questions, ask!

## In this repository

Taken over from the maintainer's shared commands on 2026-12-13; the rules are in `AGENTS.md`, "Working with the
maintainer", and they win over the text above:

* Never commit on `main`. Check the branch in the same command as the commit
  (`test "$(git branch --show-current)" = <branch> && git commit …`); on `main`, stop and ask.
* The commit message is English and carries no AI or Claude lines: no Co-Authored-By, no session links.
* Run `dotnet test Forge.AI.InterCom.slnx` in the branch's worktree under `C:\Src\Forge.AI.InterCom-<branch>`, never
  in the main checkout. Skip it only when nothing but Markdown changed since the last commit, and say in the report
  that the tests were skipped, and why.
* Never push: publishing is the maintainer's.
