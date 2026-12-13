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
        WatcherSlot.ClaimAsync(_folder, replace, wait ?? Short, TimeSpan.FromSeconds(10), TimeProvider.System,
            CancellationToken.None);

    /// <summary>The stop requests in the slot's folder, one file each.</summary>
    private IEnumerable<string> StopRequests => Directory.EnumerateFiles(_folder, "watch.stop.*");

    private string InstanceFile => Path.Combine(_folder, "watch.instance");

    private string LockFile => Path.Combine(_folder, "watch.lock");

    /// <summary>A killed watcher's leftovers: its instance file stays, the operating system released its
    /// lock.</summary>
    private void KilledWatcherLeftovers()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(InstanceFile, "instance=deadbeef pid=99999 since=2026-12-12T10:00:00.0000000Z");
        File.WriteAllText(LockFile, string.Empty);
    }

    /// <summary>Holds a file open for a moment from another thread, as a foreign process would.</summary>
    private static Task HoldForAMoment(FileStream handle, int milliseconds = 300) => Task.Run(async () =>
    {
        await Task.Delay(milliseconds);
        await handle.DisposeAsync();
    });

    [Fact]
    public async Task ALookAtTheLockForAMoment_ShouldNotPassAKilledWatcherOffAsRunning()
    {
        KilledWatcherLeftovers();
        // The status command looks at the lock exactly like this.
        var look = new FileStream(LockFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var released = HoldForAMoment(look);

        var (outcome, slot, _) = await Claim(replace: false);
        await released;

        using (slot)
        {
            outcome.ShouldBe(ClaimOutcome.Claimed);
            WatcherSlot.Probe(_folder).Instance!.Id.ShouldBe(slot!.Instance.Id);
        }
    }

    [Fact]
    public async Task AReaderOfTheInstanceFileForAMoment_ShouldNotStopAWatcherFromStarting()
    {
        KilledWatcherLeftovers();
        // A reader as File.ReadAllText opens it: sharing reading only, which blocks the replacing rename.
        var reader = new FileStream(InstanceFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        var released = HoldForAMoment(reader);

        var (outcome, slot, _) = await Claim(replace: false);
        await released;

        using (slot)
        {
            outcome.ShouldBe(ClaimOutcome.Claimed);
            File.ReadAllText(InstanceFile).ShouldContain($"instance={slot!.Instance.Id}");
            Directory.EnumerateFiles(_folder, "*.tmp").ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task ARunningWatcherBeingRead_ShouldStillBeSeenRunning()
    {
        var (_, first, _) = await Claim(replace: false);
        using (first)
        {
            using (new FileStream(InstanceFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var second = await Claim(replace: false);

                second.Outcome.ShouldBe(ClaimOutcome.Running);
                second.Other!.Id.ShouldBe(first!.Instance.Id);
            }
        }
    }

    [Fact]
    public async Task AReplaceCancelledWhileWaiting_ShouldTakeItsStopRequestBack()
    {
        var (_, running, _) = await Claim(replace: false);
        using (running)
        {
            using var cancel = new CancellationTokenSource();
            var replacing = WatcherSlot.ClaimAsync(_folder, replace: true, TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(10), TimeProvider.System, cancel.Token);
            await Until(running!.StopRequested);

            await cancel.CancelAsync();
            await Should.ThrowAsync<OperationCanceledException>(() => replacing);

            StopRequests.ShouldBeEmpty();
            running.StopRequested().ShouldBeFalse();
        }
    }

    [Fact]
    public void ALockInAFolderThatIsGone_ShouldBeAnError_NotATakenLock()
    {
        Should.Throw<DirectoryNotFoundException>(() =>
            FileLock.TryAcquire(Path.Combine(_temp.Path, "gone", "watch.lock")));
    }

    [Fact]
    public async Task ALockFileThatCannotBeWritten_ShouldBeAnError_NotATakenLock()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(LockFile, string.Empty);
        File.SetAttributes(LockFile, FileAttributes.ReadOnly);
        try
        {
            await Should.ThrowAsync<UnauthorizedAccessException>(() => Claim(replace: false));
        }
        finally
        {
            File.SetAttributes(LockFile, FileAttributes.Normal);
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        condition().ShouldBeTrue();
    }

    [Fact]
    public void Probe_WhenTheFolderIsNotThere_ShouldSayNoneAndCreateNothing()
    {
        var look = WatcherSlot.Probe(_folder);

        look.ShouldBe(SlotLook.Free);
        look.Describe().ShouldBe("none");
        Directory.Exists(_folder).ShouldBeFalse();
    }

    [Fact]
    public void Probe_WhenAKilledWatcherLeftItsFiles_ShouldSayNone()
    {
        KilledWatcherLeftovers();

        WatcherSlot.Probe(_folder).Describe().ShouldBe("none");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not an instance line")]
    public void Probe_WhenTheLockIsHeldWithoutAReadableInstanceFile_ShouldSayRunningWithAnUnknownInstance(
        string? instanceText)
    {
        Directory.CreateDirectory(_folder);
        if (instanceText is not null)
        {
            File.WriteAllText(InstanceFile, instanceText);
        }

        using var held = new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var look = WatcherSlot.Probe(_folder);

        look.Held.ShouldBeTrue();
        look.Instance.ShouldBeNull();
        look.Describe().ShouldBe("running instance=unknown");
    }

    [Fact]
    public async Task Probe_WhileAWatcherRuns_ShouldDescribeItsInstance()
    {
        var (_, slot, _) = await Claim(replace: false);
        using (slot)
        {
            WatcherSlot.Probe(_folder).Describe().ShouldBe($"running {slot!.Instance.Describe()}");
        }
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
            WatcherSlot.Probe(_folder).Instance!.Id.ShouldBe(slot.Instance.Id);
        }

        WatcherSlot.Probe(_folder).ShouldBe(SlotLook.Free);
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
            StopRequests.ShouldBeEmpty();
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
            StopRequests.ShouldBeEmpty();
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
        File.WriteAllText(Path.Combine(_folder, $"watch.stop.{aId}.interrupted"),
            $"target={aId} request=interrupted sent=2026-12-12T10:00:00.0000000Z");

        var (outcome, c, _) = await Claim(replace: false);
        using (c)
        {
            outcome.ShouldBe(ClaimOutcome.Claimed);
            c!.StopRequested().ShouldBeFalse();
            StopRequests.ShouldBeEmpty("a request for an instance that no longer holds the slot is removed");

            // One that comes while C runs, from a replacer still aiming at A, does not stop C either.
            File.WriteAllText(Path.Combine(_folder, $"watch.stop.{aId}.late"), $"target={aId} request=late");
            c.StopRequested().ShouldBeFalse();
        }
    }

    [Fact]
    public async Task AReplacerWithdrawingItsRequest_ShouldLeaveAnothersRequestInPlace()
    {
        // The reviewer, letter 76: B and C both ask A to go; B gives up and withdraws its request; C's must stay, or A,
        // looking between two polls, would see none.
        var (_, a, _) = await Claim(replace: false);
        // Each replacer first gives the lock a moment (1 s): B waits long enough for C's request to come.
        var b = WatcherSlot.ClaimAsync(_folder, replace: true, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10),
            TimeProvider.System, CancellationToken.None);
        await Until(a!.StopRequested);
        var c = WatcherSlot.ClaimAsync(_folder, replace: true, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10),
            TimeProvider.System, CancellationToken.None);
        for (var attempt = 0; attempt < 500 && StopRequests.Count() < 2; attempt++)
        {
            await Task.Delay(10);
        }

        StopRequests.Count().ShouldBe(2);

        (await b).Outcome.ShouldBe(ClaimOutcome.Busy);

        a.StopRequested().ShouldBeTrue();
        a.Dispose();
        var (outcome, slot, _) = await c;
        using (slot)
        {
            outcome.ShouldBe(ClaimOutcome.Claimed);
            StopRequests.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task AReplacerAskingANewWatcherAsSoonAsItsIdIsOut_ShouldBeHeard()
    {
        // The reviewer, letter 79: the claim removed the leftover requests only after publishing the new id, so a
        // replacer that read the id at once and asked it to go lost its request, and ended BUSY. B starts right after
        // the publishing, and the claim waits until B's request is there.
        Task<(ClaimOutcome Outcome, WatcherSlot? Slot, WatcherInstance? Other)>? b = null;
        var (outcome, a, _) = await WatcherSlot.ClaimAsync(_folder, replace: false, Short, TimeSpan.FromSeconds(10),
            TimeProvider.System, async () =>
            {
                b = Claim(replace: true, TimeSpan.FromSeconds(10));
                for (var attempt = 0; attempt < 500 && !StopRequests.Any(); attempt++)
                {
                    await Task.Delay(10);
                }
            }, CancellationToken.None);
        outcome.ShouldBe(ClaimOutcome.Claimed);

        bool heard;
        using (a)
        {
            heard = a!.StopRequested();
        }

        var (replaced, slot, _) = await b!;
        using (slot)
        {
            heard.ShouldBeTrue("the request for the new id came after the cleanup, and stays");
            replaced.ShouldBe(ClaimOutcome.Claimed);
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

    [Fact]
    public async Task AClaim_ShouldRemoveOnlyTheSlotsOwnLeftoverTemporaryFiles()
    {
        // The reviewer, letter 88: an instance file is written only by the slot's holder, so the claimer may remove any
        // of its temporary files; a stop request is written without the lock, so only an old one of its goes. A file of
        // another program stays, in the folder and below it.
        KilledWatcherLeftovers();
        string Leftover(string folder, string name, bool old = true)
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, name);
            File.WriteAllText(file, "x");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow - (old ? TimeSpan.FromMinutes(5) : TimeSpan.Zero));
            return file;
        }

        string Id() => Guid.NewGuid().ToString("N");
        var freshInstance = Leftover(_folder, $"watch.instance.{Id()}.tmp", old: false);
        var oldStop = Leftover(_folder, $"watch.stop.{Id()}.{Id()}.{Id()}.tmp");
        var freshStop = Leftover(_folder, $"watch.stop.{Id()}.{Id()}.{Id()}.tmp", old: false);
        string[] foreign =
        [
            Leftover(_folder, "watch.instance.old.tmp"),
            Leftover(_folder, "~syncthing~watch.instance.tmp"),
            Leftover(_folder, $"read.{Id()}.tmp"),
            Leftover(_folder, $"watch.stop.not-an-id.{Id()}.{Id()}.tmp"),
            Leftover(_folder, $"watch.stop.{Id()}.{Id()}.copy.{Id()}.tmp"),
            Leftover(_folder, $"watch.stop.{Id()}.{Id()}.tmp"),
            Leftover(Path.Combine(_folder, "progress"), $"watch.instance.{Id()}.tmp"),
        ];

        var (outcome, slot, _) = await Claim(replace: false);

        using (slot)
        {
            outcome.ShouldBe(ClaimOutcome.Claimed);
            File.Exists(freshInstance).ShouldBeFalse();
            File.Exists(oldStop).ShouldBeFalse();
            File.Exists(freshStop).ShouldBeTrue("a replacer may be writing it now");
            foreign.ShouldAllBe(file => File.Exists(file));
        }
    }
}
