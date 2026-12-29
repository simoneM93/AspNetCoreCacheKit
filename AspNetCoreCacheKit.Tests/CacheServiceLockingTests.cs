using AspNetCoreCacheKit.Tests.Helpers;

namespace AspNetCoreCacheKit.Tests
{
    public class CacheService_Locking
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        [Fact]
        public async Task Locks_AreReleased_WhenNoLongerInUse()
        {
            var sut = CacheServiceFactory.Create();

            for (var i = 0; i < 100; i++)
            {
                await sut.GetOrCreateAsync("async", i.ToString(), _ => Task.FromResult(i), cancellationToken: Ct);
                sut.GetOrCreate("sync", i.ToString(), () => i);
            }

            Assert.Equal(0, sut.ActiveLockCount);
        }

        [Fact]
        public async Task Locks_AreReleased_WhenFactoryThrows_AndNextCallSucceeds()
        {
            var sut = CacheServiceFactory.Create();

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                sut.GetOrCreateAsync<int>("k", _ => throw new InvalidOperationException(), cancellationToken: Ct));
            Assert.Throws<InvalidOperationException>(() =>
                sut.GetOrCreate<int>("k", () => throw new InvalidOperationException()));

            Assert.Equal(0, sut.ActiveLockCount);
            Assert.Equal(1, sut.GetOrCreate("k", () => 1));
        }

        [Fact]
        public async Task CancelledWaiter_Throws_WithoutBreakingTheLock()
        {
            var sut = CacheServiceFactory.Create();
            var gate = new TaskCompletionSource<int>();
            var holder = sut.GetOrCreateAsync("k", _ => gate.Task, cancellationToken: Ct);

            using var cts = new CancellationTokenSource();
            var waiter = sut.GetOrCreateAsync("k", _ => Task.FromResult(2), cancellationToken: cts.Token);
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter.WaitAsync(Timeout, Ct));

            gate.SetResult(1);
            Assert.Equal(1, await holder.WaitAsync(Timeout, Ct));
            Assert.Equal(0, sut.ActiveLockCount);
        }

        [Fact]
        public async Task NestedAsync_SameKey_DoesNotDeadlock()
        {
            var sut = CacheServiceFactory.Create();

            var result = await sut.GetOrCreateAsync("k", async _ =>
            {
                await Task.Yield();
                return await sut.GetOrCreateAsync("other", async _ =>
                    await sut.GetOrCreateAsync("k", _ => Task.FromResult(1)));
            }, cancellationToken: Ct).WaitAsync(Timeout, Ct);

            Assert.Equal(1, result);
            Assert.Equal(0, sut.ActiveLockCount);
        }

        [Fact]
        public async Task NestedSync_SameKey_DoesNotDeadlock()
        {
            var sut = CacheServiceFactory.Create();

            var result = await Task.Run(
                () => sut.GetOrCreate("k", () => sut.GetOrCreate("k", () => 1)), Ct).WaitAsync(Timeout, Ct);

            Assert.Equal(1, result);
        }

        [Fact]
        public async Task NestedMixed_SameKey_DoesNotDeadlock()
        {
            var sut = CacheServiceFactory.Create();

            var asyncOuter = await Task.Run(
                () => sut.GetOrCreateAsync("a", _ => Task.FromResult(sut.GetOrCreate("a", () => 1))), Ct)
                .WaitAsync(Timeout, Ct);

#pragma warning disable xUnit1031 // Blocking on the nested async call is the scenario under test.
            var syncOuter = await Task.Run(
                () => sut.GetOrCreate("b", () => sut.GetOrCreateAsync("b", _ => Task.FromResult(2)).Result), Ct)
                .WaitAsync(Timeout, Ct);
#pragma warning restore xUnit1031

            Assert.Equal(1, asyncOuter);
            Assert.Equal(2, syncOuter);
        }

        [Fact]
        public async Task WorkOutlivingItsFactory_StillTakesTheLock()
        {
            var sut = CacheServiceFactory.Create();
            var start = new TaskCompletionSource();
            var gate = new TaskCompletionSource<int>();
            Task<int>? leftover = null;

            await sut.GetOrCreateAsync("k", _ =>
            {
                leftover = Task.Run(async () =>
                {
                    await start.Task;
                    return await sut.GetOrCreateAsync("k", _ => Task.FromResult(99));
                }, Ct);
                return Task.FromResult(0);
            }, cancellationToken: Ct);

            sut.Delete("k");
            var holder = sut.GetOrCreateAsync("k", _ => gate.Task, cancellationToken: Ct);
            start.SetResult();

            await Task.Delay(100, Ct);
            Assert.False(leftover!.IsCompleted);

            gate.SetResult(1);
            await holder.WaitAsync(Timeout, Ct);
            Assert.Equal(1, await leftover.WaitAsync(Timeout, Ct));
        }

        [Fact]
        public async Task ConcurrentMisses_MixedSyncAndAsync_RunFactoryOnce()
        {
            var sut = CacheServiceFactory.Create();
            var calls = 0;

            var tasks = Enumerable.Range(0, 8).Select(i => i % 2 == 0
                ? Task.Run(() => sut.GetOrCreateAsync("k", async _ =>
                {
                    Interlocked.Increment(ref calls);
                    await Task.Delay(100);
                    return 1;
                }), Ct)
                : Task.Run(() => sut.GetOrCreate("k", () =>
                {
                    Interlocked.Increment(ref calls);
                    Thread.Sleep(100);
                    return 1;
                }), Ct));

            var results = await Task.WhenAll(tasks).WaitAsync(Timeout, Ct);

            Assert.All(results, r => Assert.Equal(1, r));
            Assert.Equal(1, calls);
            Assert.Equal(0, sut.ActiveLockCount);
        }

        [Fact]
        public async Task SyncCall_UnderSynchronizationContext_DoesNotBlockOnAsyncHolder()
        {
            var sut = CacheServiceFactory.Create();
            var gate = new TaskCompletionSource<int>();
            var holder = sut.GetOrCreateAsync("k", _ => gate.Task, cancellationToken: Ct);

            var syncCall = Task.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
                try
                {
                    return sut.GetOrCreate("k", () => 2);
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(null);
                }
            }, Ct);

            Assert.Equal(2, await syncCall.WaitAsync(Timeout, Ct));

            gate.SetResult(1);
            await holder.WaitAsync(Timeout, Ct);
            Assert.Equal(0, sut.ActiveLockCount);
        }
    }
}
