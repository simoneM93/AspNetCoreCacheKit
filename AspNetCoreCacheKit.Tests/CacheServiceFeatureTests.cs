using AspNetCoreCacheKit.Extensions;
using AspNetCoreCacheKit.Interfaces;
using AspNetCoreCacheKit.Models;
using AspNetCoreCacheKit.Tests.Helpers;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AspNetCoreCacheKit.Tests
{
    public class CacheService_TryGet
    {
        [Fact]
        public void TryGet_ReturnsStoredValue_WithAndWithoutGroup()
        {
            var sut = CacheServiceFactory.Create();
            sut.Set("users", "1", 10);
            sut.Set("bare", 20);

            Assert.True(sut.TryGet<int>("users", "1", out var grouped));
            Assert.True(sut.TryGet<int>("bare", out var bare));
            Assert.Equal(10, grouped);
            Assert.Equal(20, bare);
        }

        [Fact]
        public void TryGet_MissOrWrongType_ReturnsFalse()
        {
            var sut = CacheServiceFactory.Create();
            sut.Set("k", 1);

            Assert.False(sut.TryGet<int>("missing", out _));
            Assert.False(sut.TryGet<string>("k", out _));
        }

        [Fact]
        public void TryGet_CachedNull_ReturnsTrue()
        {
            var sut = CacheServiceFactory.Create();
            sut.GetOrCreate<string?>("k", () => null);

            Assert.True(sut.TryGet<string>("k", out var value));
            Assert.Null(value);
        }

        [Fact]
        public void TryGet_WhenDisabled_ReturnsFalse()
        {
            var sut = CacheServiceFactory.Create(isEnabled: false);
            sut.Set("k", 1);

            Assert.False(sut.TryGet<int>("k", out _));
        }
    }

    public class CacheService_DeleteGroup
    {
        [Fact]
        public void DeleteGroup_RemovesOnlyThatGroup()
        {
            using var memoryCache = new MemoryCache(new MemoryCacheOptions());
            var sut = new CacheService(memoryCache, Options.Create(new CacheOptions()));
            memoryCache.Set("users", "not ours");
            sut.Set("users", "1", 1);
            sut.Set("users", "2", 2);
            sut.Set("orders", "1", 3);
            sut.Set("users", 4);

            sut.DeleteGroup("users");

            Assert.False(sut.TryGet<int>("users", "1", out _));
            Assert.False(sut.TryGet<int>("users", "2", out _));
            Assert.True(sut.TryGet<int>("orders", "1", out _));
            Assert.True(sut.TryGet<int>("users", out _));
            Assert.True(memoryCache.TryGetValue("users", out _));
        }

        [Fact]
        public void DeleteGroup_UnknownGroupOrDisabled_DoesNotThrow()
        {
            CacheServiceFactory.Create().DeleteGroup("missing");
            CacheServiceFactory.Create(isEnabled: false).DeleteGroup("users");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void DeleteGroup_NullOrEmpty_Throws(string? groupKey)
        {
            var sut = CacheServiceFactory.Create();

            Assert.ThrowsAny<ArgumentException>(() => sut.DeleteGroup(groupKey!));
        }

        [Fact]
        public void DeleteGroup_CustomMemoryCache_ThrowsNotSupported()
        {
            var sut = new CacheService(new CustomMemoryCache(), Options.Create(new CacheOptions()));

            Assert.Throws<NotSupportedException>(() => sut.DeleteGroup("users"));
        }

        private sealed class CustomMemoryCache : IMemoryCache
        {
            public ICacheEntry CreateEntry(object key) => throw new NotImplementedException();
            public void Remove(object key) { }
            public bool TryGetValue(object key, out object? value) { value = null; return false; }
            public void Dispose() { }
        }
    }

    public class CacheService_EntrySize
    {
        private static CacheService Create(MemoryCache memoryCache, long? size)
            => new(memoryCache, Options.Create(new CacheOptions { DefaultEntrySize = size }));

        [Fact]
        public async Task DefaultEntrySize_IsAppliedToEveryWrite_AndCanBeOverridden()
        {
            using var memoryCache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 100, TrackStatistics = true });
            var sut = Create(memoryCache, 2);

            sut.Set("a", 1);
            sut.GetOrCreate("b", () => 1);
            await sut.GetOrCreateAsync("c", _ => Task.FromResult(1), cancellationToken: TestContext.Current.CancellationToken);
            await sut.GetOrCreateAsync("d", entry =>
            {
                entry.Size = 10;
                return Task.FromResult(1);
            }, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(16, memoryCache.GetCurrentStatistics()!.CurrentEstimatedSize);
        }

        [Fact]
        public void WithoutDefaultEntrySize_SizeLimitedCacheStillThrows()
        {
            using var memoryCache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 100 });

            Assert.Throws<InvalidOperationException>(() => Create(memoryCache, null).Set("a", 1));
        }

        [Fact]
        public void NegativeDefaultEntrySize_FailsValidation()
            => OptionsAssert.Fails(o => o.DefaultEntrySize = -1, nameof(CacheOptions.DefaultEntrySize));
    }

    public class CacheOptions_NullGroupDurations
    {
        [Fact]
        public void NullGroupDurations_FailsValidationWithClearMessage()
            => OptionsAssert.Fails(o => o.GroupDurations = null!, nameof(CacheOptions.GroupDurations));

        [Fact]
        public void NullGroupDurations_WithoutValidation_UsesGlobalDuration()
        {
            using var memoryCache = new MemoryCache(new MemoryCacheOptions());
            var sut = new CacheService(memoryCache, Options.Create(new CacheOptions { GroupDurations = null! }));

            Assert.Equal(1, sut.GetOrCreate("users", "1", () => 1));
        }
    }

    public class ICacheService_Compatibility
    {
        // Written against the 4.0.0 interface: it must keep compiling without the 4.1.0 members.
        private sealed class LegacyCacheService : ICacheService
        {
            public void Set<T>(string groupKey, string key, T value, TimeSpan? duration = null) { }
            public void Set<T>(string key, T value, TimeSpan? duration = null) { }
            public Task<T?> GetOrCreateAsync<T>(string groupKey, string key, Func<ICacheEntry, Task<T>> createFunc, TimeSpan? duration = null, CancellationToken cancellationToken = default) => Task.FromResult<T?>(default);
            public Task<T?> GetOrCreateAsync<T>(string key, Func<ICacheEntry, Task<T>> createFunc, TimeSpan? duration = null, CancellationToken cancellationToken = default) => Task.FromResult<T?>(default);
            public T? GetOrCreate<T>(string key, Func<T> createFunc, TimeSpan? duration = null) => default;
            public T? GetOrCreate<T>(string groupKey, string key, Func<T> createFunc, TimeSpan? duration = null) => default;
            public void Delete(string groupKey, string key) { }
            public void Delete(string key) { }
        }

        [Fact]
        public void ExistingImplementations_GetNotSupportedDefaults()
        {
            ICacheService sut = new LegacyCacheService();

            Assert.Throws<NotSupportedException>(() => sut.DeleteGroup("g"));
            Assert.Throws<NotSupportedException>(() => sut.TryGet<int>("k", out _));
            Assert.Throws<NotSupportedException>(() => sut.TryGet<int>("g", "k", out _));
        }
    }

    internal static class OptionsAssert
    {
        public static void Fails(Action<CacheOptions> configure, string expectedInMessage)
        {
            var services = new ServiceCollection();
            services.AddAspNetCoreCacheKit(configure);
            using var provider = services.BuildServiceProvider();

            var ex = Assert.Throws<OptionsValidationException>(
                () => { _ = provider.GetRequiredService<IOptions<CacheOptions>>().Value; });
            Assert.Contains(expectedInMessage, ex.Message);
        }
    }
}
