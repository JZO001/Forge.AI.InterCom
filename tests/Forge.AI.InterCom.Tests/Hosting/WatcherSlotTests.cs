using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Tests.Hosting;

/// <summary>One watcher per role, and the targeted replacement of letter 73 (plan, chapter 6).</summary>
public sealed class WatcherSlotTests : IDisposable
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(400);
    private readonly TempFolder _temp = new();
    private readonly string _folder;

    public WatcherSlotTests() => _folder = _temp.Combine("box", ".intercom", "requester");

    public void Dispose() => _temp.Dispose();

    private Task<(ClaimOutcome Outcome, WatcherSlot? Slot, WatcherInstance? Other)> Claim(bool replace,
        TimeSpan? wait = null) =>
        WatcherSlot.ClaimAsync(_folder, replace, wait ?? Short, TimeProvider.System, CancellationToken.None);

    private string StopFile => Path.Combine(_folder, "watch.stop");

    private string InstanceFile => Path.Combine(_folder, "watch.instance");

    private static async Task Until(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        condition().ShouldBeTrue();
    }

    [Fact]
    public async Task ASecondWatcher_ShouldSeeTheFirstRunning()
    {
        var (outcome, slot, _) = await Claim(replace: false);
        using (slot)
        {
            outcome.ShouldBe(ClaimOutcome.Claimed);

            var second = await Claim(replace: false);

            second.Outcome.ShouldBe(ClaimOutcome.Running);
            second.Other!.Id.ShouldBe(slot!.Instance.Id);
            WatcherSlot.Running(_folder)!.Id.ShouldBe(slot.Instance.Id);
        }

        WatcherSlot.Running(_folder).ShouldBeNull();
        File.Exists(InstanceFile).ShouldBeFalse();
    }

    [Fact]
    public async Task Replace_ShouldAskTheRunningInstanceByItsIdAndTakeItsPlace()
    {
        var (_, first, _) = await Claim(replace: false);
        var replacing = Claim(replace: true, TimeSpan.FromSeconds(5));

        await Until(first!.StopRequested);
        first.Dispose();
        var (outcome, second, _) = await replacing;

        using (second)
        {
            outcome.ShouldBe(ClaimOutcome.Claimed);
            second!.Instance.Id.ShouldNotBe(first.Instance.Id);
            second.StopRequested().ShouldBeFalse();
            File.Exists(StopFile).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Replace_WhenTheRunningOneDoesNotLetGo_ShouldBeBusyAndRemoveItsRequest()
    {
        var (_, first, _) = await Claim(replace: false);
        using (first)
        {
            var (outcome, slot, other) = await Claim(replace: true);

            outcome.ShouldBe(ClaimOutcome.Busy);
            slot.ShouldBeNull();
            other!.Id.ShouldBe(first!.Instance.Id);
            File.Exists(StopFile).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Replace_WhenAThirdWatcherTookTheLockMeanwhile_ShouldLeaveItRunning()
    {
        // A runs; B asks A to go; then C holds the slot (here: the lock stays taken and the instance file names C).
        var (_, a, _) = await Claim(replace: false);
        using (a)
        {
            var b = Claim(replace: true);
            await Until(a!.StopRequested);
            var c = new WatcherInstance("c-instance", 4242, DateTimeOffset.UtcNow);
            File.WriteAllText(InstanceFile, c.Format());

            var (outcome, slot, other) = await b;

            outcome.ShouldBe(ClaimOutcome.Running);
            slot.ShouldBeNull();
            other!.Id.ShouldBe("c-instance");
        }
    }

    [Fact]
    public async Task AStopRequestLeftFromAnInterruptedReplace_ShouldNotStopTheNextWatcher()
    {
        var (_, a, _) = await Claim(replace: false);
        var aId = a!.Instance.Id;
        a.Dispose();
        File.WriteAllText(StopFile, $"target={aId} request=interrupted sent=2026-12-12T10:00:00.0000000Z");

        var (outcome, c, _) = await Claim(replace: false);
        using (c)
        {
            outcome.ShouldBe(ClaimOutcome.Claimed);
            c!.StopRequested().ShouldBeFalse();
        }
    }

    [Fact]
    public async Task TwoReplacesAtOnce_ShouldLeaveExactlyOneWatcher()
    {
        var (_, a, _) = await Claim(replace: false);
        var first = Claim(replace: true, TimeSpan.FromSeconds(1));
        var second = Claim(replace: true, TimeSpan.FromSeconds(1));

        await Until(a!.StopRequested);
        a.Dispose();
        var results = await Task.WhenAll(first, second);

        try
        {
            results.Count(result => result.Outcome == ClaimOutcome.Claimed).ShouldBe(1);
            var loser = results.Single(result => result.Outcome != ClaimOutcome.Claimed);
            loser.Outcome.ShouldBe(ClaimOutcome.Running);
            loser.Other!.Id.ShouldBe(results.Single(result => result.Slot is not null).Slot!.Instance.Id);
        }
        finally
        {
            foreach (var result in results)
            {
                result.Slot?.Dispose();
            }
        }
    }
}
