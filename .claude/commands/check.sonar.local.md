---
description: Run the local Sonar check on the branch's changes and fix what the Sonar analyzer reports
---

Find and fix, before the branch is merged into `main`, what a Sonar analysis would report on this branch's new code -
in seconds, on this machine. This repository has no CI and no Sonar server; the check runs the same analyzer locally.
The header of `build/SonarLocal.ps1` says what the check covers, and `build/SonarLocal.props` how. Taken over from the
maintainer's shared commands on 2026-12-13, without the stylelint step: this repository has no stylesheet.

`$ARGUMENTS` may contain `report` - run the check and report, fix nothing - or `all`, which lists every finding in the
analysed paths, not only the new ones (`-All`).

## 1. Run the check

In the branch's worktree under `C:\Src\Forge.AI.InterCom-<branch>`, never in the main checkout (`AGENTS.md`, "Working
with the maintainer"):

```
pwsh build/SonarLocal.ps1
```

It builds `Forge.AI.InterCom.slnx` with the Sonar analyzer into `.sonarlocal/`, and writes `.sonarlocal/report.md` and
`report.json`. Exit code 2 is a failed build or git: fix that first, nothing was analysed. Read `report.json` with a
script when the list is long.

The findings are measured against the merge base with the local `main` (`-Base` to change it). Files git does not
track yet count as new in full.

## 2. Triage

Every finding on the list lies on a line the branch changed, so it is the branch's to answer - but not every one is a
defect.

* **Bug** or **Vulnerability** - always first, never in the "quick" pile. A vulnerability rule may be a security
  hotspot on a Sonar server, which a person reviews: say so rather than bending the code around it.
* **Code smell** - a Sonar rule (`S...`) or an imported one (`CA...`, `IDE...`). Fix them; they are cheap now and
  expensive after the review.
* A suggestion can be wrong for its place. The invariants in `AGENTS.md` win over a rule's suggested fix: a "simpler"
  loop must still end by its deadline, a "simpler" publish must still rename without overwriting, a time must still be
  formatted in the invariant culture. Restructure instead.

Three outcomes: fix it; restructure so the intent is expressible; or suppress it with a `[SuppressMessage]` whose
justification says why the rule describes the design rather than a mistake - and say so in the report, because the
maintainer decides whether the justification stands. Do not reach for a suppression to make the list short.

## 3. Fix, and run it again

Fix by content, not by the report's line numbers - they move with every edit above them. Keep to `AGENTS.md` and
`docs/plan.md`: the repository's rules outrank a rule's suggested fix (an S1172 unused parameter that is a
`CancellationToken` passed through by convention is a conversation, not a deletion).

Run the check again until the new-code list is empty or holds only what was deliberately left, then run
`dotnet test Forge.AI.InterCom.slnx` - a build without warnings, and every test on both targets: a mechanical rewrite
compiles and breaks things. A fix that touches a protocol rule gets the mutation check `AGENTS.md` asks for.

## 4. Report

* The counts before and after: bugs, vulnerabilities, code smells on new code.
* What was fixed, grouped by why it mattered - not a list of rule ids.
* What was left or suppressed, and why.
* That the check does not see what only a server computes: duplication, coverage, the quality gate.

Do not commit. Let that be a separate decision.
