using System.Diagnostics;
using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Tests.Hosting;

/// <summary>
/// The unattended start of the <c>codex</c> kit (plan, chapter 27): its text, and its decision after a run, tried on
/// session logs with the script's <c>-Classify</c>, so no Codex runs. One sample is a reviewer's real stop (Codex CLI
/// 0.177.3, the ids taken out); the others are made. The decision runs under Windows PowerShell 5.1, and under
/// PowerShell 7 too when it is installed, so on Windows only.
/// </summary>
public sealed class CodexUnattendedTests : IDisposable
{
    private const string Now = "2026-12-13T12:00:00Z";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static string Script() => Templates.Render(Templates.Load(Templates.CodexUnattended),
        Templates.Values(new Settings(), "Sample"));

    [Fact]
    public void TheScript_ShouldStartEveryRunWithTheContract_AndWakeWithoutATakeOver()
    {
        var script = Script();

        script.ShouldContain("exec --json");
        script.ShouldContain("--sandbox workspace-write --add-dir");
        script.ShouldContain("-c approval_policy=never");
        script.ShouldNotContain(" resume ", Case.Sensitive, "every run is a new session (plan, 27.3)");
        script.ShouldContain("'usage_limit_exceeded'");
        script.ShouldContain("'resets_at'");
        script.ShouldContain("'rate_limit_reached_type'");
        script.ShouldContain("dotnet forge-intercom inbox without ' +");
        script.ShouldNotContain("inbox --replace", Case.Sensitive, "the wake takes no inbox over (plan, 27.9)");
        script.ShouldContain("KillOnJobClose");
        script.ShouldContain("$_ -like 'INBOX running*'");
        script.ShouldContain("[int] $FailureLimit = 5");
        script.ShouldContain("[int] $MarginSeconds = 10");
        script.ShouldContain("[double] $GiveUpHours = 12");
        script.ShouldContain("$LongestWindow = 10080");
        script.ShouldContain("(Get-UtcNow) -ge $unknownSince.AddHours($GiveUpHours)",
            customMessage: "a wait that ends late still stops at the deadline");
        script.ShouldNotContain("`", Case.Sensitive, "no backtick: the template guards read spans between them");
        script.ShouldAllBe(letter => letter < 0x80, "Windows PowerShell 5.1 reads a file without a BOM as ANSI");
    }

    [WindowsOnlyTheory]
    [InlineData("codex-measured-0.177.3", "WAKE-UNKNOWN 2026-12-13T12:15:00Z reached workspace_member_credits_depleted")]
    [InlineData("codex-credits-soon", "WAKE-UNKNOWN 2026-12-13T12:05:10Z reached workspace_member_credits_depleted")]
    [InlineData("codex-window-huge", "WAKE-UNKNOWN 2026-12-13T12:15:00Z reset past, missing or out of range")]
    [InlineData("codex-window-long-2100", "WAKE-UNKNOWN 2026-12-13T12:15:00Z reset past, missing or out of range")]
    [InlineData("codex-used-unknown", "WAKE-UNKNOWN 2026-12-13T12:15:00Z a window that cannot be read")]
    [InlineData("codex-no-window-length", "WAKE 2026-12-13T13:03:30Z (primary)")]
    [InlineData("codex-no-window-length-far", "WAKE-UNKNOWN 2026-12-13T12:15:00Z reset past, missing or out of range")]
    [InlineData("codex-clear-5-hour", "WAKE 2026-12-13T13:03:30Z (5-hour)")]
    [InlineData("codex-weekly", "WAKE 2026-12-19T14:51:27Z (weekly)")]
    [InlineData("codex-both-windows", "WAKE 2026-12-19T14:51:27Z (5-hour, weekly)")]
    [InlineData("codex-past-reset", "WAKE-UNKNOWN 2026-12-13T12:15:00Z reset past, missing or out of range")]
    [InlineData("codex-far-reset", "WAKE-UNKNOWN 2026-12-13T12:15:00Z reset past, missing or out of range")]
    [InlineData("codex-millisecond-reset", "WAKE-UNKNOWN 2026-12-13T12:15:00Z reset past, missing or out of range")]
    [InlineData("codex-no-entry", "WAKE-UNKNOWN 2026-12-13T12:15:00Z no codex entry")]
    [InlineData("codex-no-full-window", "WAKE-UNKNOWN 2026-12-13T12:15:00Z no window at 100 percent")]
    [InlineData("codex-error-after-limit", "NOT-LIMIT")]
    [InlineData("codex-quoted-limit", "NOT-LIMIT")]
    [InlineData("codex-partial-line", "NOT-LIMIT")]
    [InlineData(null, "WAKE-UNKNOWN 2026-12-13T12:15:00Z no session log")]
    public async Task TheDecision_ShouldReadTheRunsOwnLog(string? sample, string expected)
    {
        var script = _temp.WriteFile("codex-unattended.ps1", Script());
        var log = _temp.Combine("session.jsonl");
        if (sample is not null)
        {
            await using var resource = typeof(CodexUnattendedTests).Assembly.GetManifestResourceStream(
                $"Forge.AI.InterCom.Tests.TestData.{sample}.jsonl")!;
            await using var file = File.Create(log);
            await resource.CopyToAsync(file);
        }

        (await ClassifyAsync(WindowsPowerShell, script, log)).ShouldBe(expected, "Windows PowerShell 5.1");
        if (PowerShell7() is { } pwsh)
        {
            (await ClassifyAsync(pwsh, script, log)).ShouldBe(expected, "PowerShell 7");
        }
    }

    private static string WindowsPowerShell => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
        "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>PowerShell 7 on the path, or null when it is not installed.</summary>
    private static string? PowerShell7() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Where(folder => folder.Length > 0)
        .Select(folder => Path.Combine(folder, "pwsh.exe"))
        .FirstOrDefault(File.Exists);

    private static async Task<string> ClassifyAsync(string shell, string script, string log)
    {
        var start = new ProcessStartInfo(shell)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-Classify", log,
                     "-Now", Now,
                 })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(Patience);
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        process.ExitCode.ShouldBe(0, await errors);
        return (await output).Trim();
    }
}
