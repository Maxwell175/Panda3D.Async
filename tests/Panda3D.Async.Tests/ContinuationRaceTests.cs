using System.Threading;
using System.Threading.Tasks;
using Panda3D.Async.CompilerServices;
using Xunit;

namespace Panda3D.Async.Tests;

public class ContinuationRaceTests {
    sealed class Holder {
        public PandaTaskCompletionSourceCore<int> Core;
    }

    // An awaiter registering on one thread while the source completes on another: the
    // continuation must run exactly once, and with the state it was registered with. A
    // completion landing between OnCompleted publishing the continuation and writing its
    // state used to hand the continuation null.
    [Fact]
    public void A_completion_racing_the_await_hands_the_continuation_its_state() {
        const int Races = 200_000;
        var holders = new Holder[Races];
        var states = new object[Races];
        for (int i = 0; i < Races; i++) {
            holders[i] = new Holder();
            holders[i].Core.Reset();
            states[i] = new object();
        }

        int ran = 0, wrong = 0;
        using var barrier = new Barrier(2);
        var awaiter = Task.Run(() => {
            for (int i = 0; i < Races; i++) {
                barrier.SignalAndWait();
                object expected = states[i];
                holders[i].Core.OnCompleted(s => {
                    if (!ReferenceEquals(s, expected)) Interlocked.Increment(ref wrong);
                    Interlocked.Increment(ref ran);
                }, expected, holders[i].Core.Version);
            }
        });
        var completer = Task.Run(() => {
            for (int i = 0; i < Races; i++) {
                barrier.SignalAndWait();
                holders[i].Core.TrySetResult(i);
            }
        });
        Task.WaitAll(awaiter, completer);

        Assert.Equal(0, wrong);
        Assert.Equal(Races, ran);
    }
}
