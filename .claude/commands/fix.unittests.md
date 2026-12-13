---
description: fixing broken unit tests
---

Check the tests in the "tests" folder and fix any that are broken.

In this repository (taken over from the maintainer's shared commands on 2026-12-13, with these additions):

* Run `dotnet test Forge.AI.InterCom.slnx` to find them, in the branch's worktree under
  `C:\Src\Forge.AI.InterCom-<branch>`, never in the main checkout. Read the tests' rules in `AGENTS.md`,
  "Conventions", before changing a test.
* Find why a test fails before changing it: fix the code when the test states a rule of `AGENTS.md` or `docs/plan.md`
  that the code breaks, and the test only when the test itself is wrong - say which, for each. A test that hangs
  instead of failing is a finding of its own: every started command is awaited with a timeout.
* Run `dotnet test Forge.AI.InterCom.slnx` again at the end: no warning, every test green on both targets. Do not
  commit.
