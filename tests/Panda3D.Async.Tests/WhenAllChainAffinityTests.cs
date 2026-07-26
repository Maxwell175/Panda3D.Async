using System;
using System.Threading;
using Panda3D.Core;
using Xunit;
using Thread = System.Threading.Thread;

namespace Panda3D.Async.Tests;

/// <summary>
/// <c>WhenAll</c> must resume on the chain it was awaited from.
/// </summary>
/// <remarks>
/// <para>It was the one await in the library that did not: the waiter task <c>WhenAllFuturesSource</c>
/// registers on the gathered future is created with no chain of its own, so the chain servicing it is
/// "default" whatever the awaiter was on. Awaiting from any other chain silently continued on
/// "default".</para>
/// <para>The tempting wrong diagnosis is that the continuation runs off-chain entirely, on whichever
/// native thread signalled the future. It does not — <c>ManagedTrampolines</c> invokes it as a
/// <c>ManagedAsyncTask</c>, always serviced by a chain, and pins the <c>SynchronizationContext</c> to
/// that chain's dispatcher. <b>Which is why this test spawns on a named chain rather than "default".</b>
/// Written against "default" it passes with the fix reverted and proves nothing.</para>
/// <para>The future is finished by cancelling it from a foreign thread, the cheapest way to make a real
/// <c>AsyncFuture</c> complete — <c>WhenAll</c> completes when every future has finished, cancelled or
/// not.</para>
/// </remarks>
public class WhenAllChainAffinityTests {
    [Fact]
    public void WhenAll_resumes_on_the_chain_it_was_awaited_from() {
        var manager = AsyncTaskManager.GetGlobalPtr();
        var future = new AsyncFuture();

        string? chainBefore = null;
        string? chainAfter = null;
        var finished = new ManualResetEventSlim();

        PandaTask.Spawn(async () => {
            chainBefore = PandaTaskScheduler.CurrentChainName();
            await PandaTask.WhenAll(future);
            chainAfter = PandaTaskScheduler.CurrentChainName();
            finished.Set();
        }, "wa-test-chain");

        // Let the coroutine start and suspend on the await.
        for (int i = 0; i < 50 && chainBefore is null; i++) {
            manager.Poll();
            Thread.Sleep(1);
        }

        Assert.Equal("wa-test-chain", chainBefore);
        Assert.False(finished.IsSet);

        // Finish it from a thread that is on no chain at all.
        var foreign = new Thread(() => future.Cancel());
        foreign.Start();
        foreign.Join();

        for (int i = 0; i < 500 && !finished.IsSet; i++) {
            manager.Poll();
            Thread.Sleep(1);
        }

        Assert.True(finished.IsSet, "the WhenAll continuation never ran");

        // The assertion. Before the fix this was null — the continuation ran on the foreign thread,
        // which belongs to no dispatcher, and anything it touched in the scene graph was off-chain.
        Assert.Equal("wa-test-chain", chainAfter);
    }
}
