# Forge.AI.InterCom

A .NET tool for letters between two AI agents in a shared mailbox: a requester (for example Claude Code) sends a plan or a finished change, and a reviewer (for example a Codex-based agent) acknowledges it, works on it and answers. A person decides; the letters carry opinions, not instructions.

**Status:** planning. There is no code yet. The plan is in `docs/plan.md` (internal, in Hungarian).

Planned use, once built:

```
dotnet tool install Forge.AI.InterCom
dotnet forge-intercom init
dotnet forge-intercom send draft.md --wait
```
