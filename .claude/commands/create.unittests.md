---
description: write unit tests for the current changes and new code
---

Write unit tests for the current changes and new code, wherever possible and necessary.
If an existing test fails, thoroughly investigate the cause. Fix it if you can.
If you have any questions, feel free to ask!

Rules for the unit tests:

* The unit tests should be created for the actual changes of the current branch where it is applicable and possible to do so.
* The unit tests should be created in "tests" folder of the solution root. Find the right project in the "tests" folder to create the unit tests.
* The unit tests should be created in a new class file named after the class that was changed in the current branch with a "Tests" suffix. For example, if the class name is "MyClass", the unit test class name should be "MyClassTests".
* The unit tests should be created in a project with a name that ends with ".Tests". For example, if the project name is "MyProject", the unit test project name should be "MyProject.Tests".
* Do not test the .NET framework itself, only the code that was changed in the current branch.
* The unit tests should be created using the xUnit Framework + Shouldly.
* Check the existing projects in the "tests" folder to see the existing patterns and conventions for unit tests. Follow those patterns and conventions when creating the new unit tests.

In this repository (taken over from the maintainer's shared commands on 2026-12-13, with these additions):

* Read the tests' rules in `AGENTS.md`, "Conventions", first: xUnit 2 and Shouldly, and no mocking library (propose a
  package before adding one); test names as sentences (`Subject_WhenCondition_ShouldOutcome`); the test files in the
  same folders as the code (`Protocol`, `Hosting`, `Cli`); the helpers of `TestSupport.cs`.
* No test touches the real Documents folder: give the test its own `ToolContext` and `FORGE_INTERCOM_MAILBOX`. The
  command tests run on a `ManualClock` and await every started command with a timeout, so a broken rule fails instead
  of hanging. The git layouts are built from files; no test runs git.
* A test of a protocol rule earns its place by a mutation check: break the rule on purpose, see the test fail, restore
  the file from a copy.
* The changes of the branch are measured against the local `main` (`git diff main...HEAD`, and the files not committed
  yet).
* `Shouldly` and `Xunit` are global usings of the test project.
* Build and test only in the branch's worktree under `C:\Src\Forge.AI.InterCom-<branch>`, never in the main checkout.
  Run `dotnet test Forge.AI.InterCom.slnx` at the end: no warning, every test green on both targets. Do not commit.
