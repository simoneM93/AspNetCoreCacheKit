using AspNetCoreCacheKit.Interfaces;
using AspNetCoreCacheKit.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace AspNetCoreCacheKit
{
    /// <inheritdoc cref="ICacheService"/>
    public class CacheService : ICacheService
    {
        private readonly IMemoryCache _memoryCache;
        private readonly CacheOptions _cacheOptions;

        // Per-key locks prevent a cache stampede on concurrent misses.
        private readonly KeyLockPool<CacheKey> _locks = new();

        // Keys whose factory is running in the current logical flow. A factory that asks for its
        // own key must not wait for the lock its caller already holds.
        private readonly AsyncLocal<HeldKey?> _heldKeys = new();

        // Structural key instead of "groupKey:key" string concatenation — a bare key containing
        // ':' (e.g. "app:config", a documented convention) can never collide with a real
        // groupKey+key pair, since the two components are compared independently.
        private readonly record struct CacheKey(string GroupKey, string Key);

        private sealed class HeldKey(CacheKey key, HeldKey? parent)
        {
            public CacheKey Key { get; } = key;
            public HeldKey? Parent { get; } = parent;

            // Work started by a factory and left running still sees this node after the lock is
            // gone; the flag stops it from skipping a lock that nobody holds any more.
            public volatile bool Released;
        }

        /// <summary>Creates a <see cref="CacheService"/> wrapping <paramref name="memoryCache"/>.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="memoryCache"/> or <paramref name="cacheOptions"/> is <c>null</c>.</exception>
        public CacheService(IMemoryCache memoryCache, IOptions<CacheOptions> cacheOptions)
        {
            ArgumentNullException.ThrowIfNull(memoryCache);
            ArgumentNullException.ThrowIfNull(cacheOptions);

            _memoryCache = memoryCache;
            _cacheOptions = cacheOptions.Value;
        }

        /// <summary>Number of per-key locks currently alive.</summary>
        internal int ActiveLockCount => _locks.Count;

        /// <inheritdoc/>
        public void Set<T>(string groupKey, string key, T value, TimeSpan? duration = null)
        {
            if (_cacheOptions.IsEnabled)
            {
                var fullKey = GetFullKey(groupKey, key);
                _memoryCache.Set(fullKey, value, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = ResolveExpiration(groupKey, duration),
                    Size = _cacheOptions.DefaultEntrySize
                });
            }
        }

        /// <inheritdoc/>
        public bool TryGet<T>(string groupKey, string key, out T? value)
        {
            if (_cacheOptions.IsEnabled)
                return _memoryCache.TryGetValue(GetFullKey(groupKey, key), out value);

            value = default;
            return false;
        }

        /// <inheritdoc/>
        public async Task<T?> GetOrCreateAsync<T>(
            string groupKey,
            string key,
            Func<ICacheEntry, Task<T>> createFunc,
            TimeSpan? duration = null,
            CancellationToken cancellationToken = default)
        {
            if (!_cacheOptions.IsEnabled)
                return await createFunc(new NullCacheEntry());

            cancellationToken.ThrowIfCancellationRequested();

            var fullKey = GetFullKey(groupKey, key);

            if (_memoryCache.TryGetValue(fullKey, out T? cached))
                return cached;

            var held = _heldKeys.Value;
            if (IsHeld(held, fullKey))
                return await CreateAsync(fullKey, createFunc, duration);

            var keyLock = _locks.Rent(fullKey);
            try
            {
                await keyLock.Semaphore.WaitAsync(cancellationToken);
                var holder = new HeldKey(fullKey, held);
                try
                {
                    if (_memoryCache.TryGetValue(fullKey, out cached))
                        return cached;

                    // No reset needed: AsyncLocal changes made in an async method don't reach its caller.
                    _heldKeys.Value = holder;
                    return await CreateAsync(fullKey, createFunc, duration);
                }
                finally
                {
                    holder.Released = true;
                    keyLock.Semaphore.Release();
                }
            }
            finally
            {
                _locks.Return(fullKey, keyLock);
            }
        }

        /// <inheritdoc/>
        public T? GetOrCreate<T>(
            string groupKey,
            string key,
            Func<T> createFunc,
            TimeSpan? duration = null)
        {
            if (!_cacheOptions.IsEnabled)
                return createFunc();

            var fullKey = GetFullKey(groupKey, key);

            if (_memoryCache.TryGetValue(fullKey, out T? cached))
                return cached;

            var held = _heldKeys.Value;
            if (IsHeld(held, fullKey))
                return Create(fullKey, createFunc, duration);

            var keyLock = _locks.Rent(fullKey);
            var ownsSemaphore = false;
            try
            {
                // An async holder may need this very context to resume (e.g. Blazor Server), so
                // blocking on it here could deadlock. In that case go on with the sync lock only:
                // the factory may run twice, but the call always completes.
                if (CanBlockOnAsyncCallers())
                {
                    keyLock.Semaphore.Wait();
                    ownsSemaphore = true;
                }
                else
                {
                    ownsSemaphore = keyLock.Semaphore.Wait(0);
                }

                lock (keyLock.SyncRoot)
                {
                    if (_memoryCache.TryGetValue(fullKey, out cached))
                        return cached;

                    var holder = new HeldKey(fullKey, held);
                    _heldKeys.Value = holder;
                    try
                    {
                        return Create(fullKey, createFunc, duration);
                    }
                    finally
                    {
                        holder.Released = true;
                        _heldKeys.Value = held;
                    }
                }
            }
            finally
            {
                if (ownsSemaphore)
                    keyLock.Semaphore.Release();

                _locks.Return(fullKey, keyLock);
            }
        }

        /// <inheritdoc/>
        public void Delete(string groupKey, string key)
        {
            if (_cacheOptions.IsEnabled)
                _memoryCache.Remove(GetFullKey(groupKey, key));
        }

        /// <inheritdoc/>
        public void DeleteGroup(string groupKey)
        {
            ArgumentException.ThrowIfNullOrEmpty(groupKey);

            if (!_cacheOptions.IsEnabled)
                return;

            // Scanning the keys costs O(n) here, but needs no per-group index to keep in sync
            // with expirations and evictions.
            if (_memoryCache is not MemoryCache memoryCache)
                throw new NotSupportedException(
                    $"{nameof(DeleteGroup)} requires the registered {nameof(IMemoryCache)} to be a {nameof(MemoryCache)}.");

            foreach (var entryKey in memoryCache.Keys)
            {
                if (entryKey is CacheKey cacheKey && cacheKey.GroupKey == groupKey)
                    memoryCache.Remove(entryKey);
            }
        }

        /// <inheritdoc/>
        public void Set<T>(string key, T value, TimeSpan? duration = null)
            => Set(string.Empty, key, value, duration);

        /// <inheritdoc/>
        public bool TryGet<T>(string key, out T? value)
            => TryGet(string.Empty, key, out value);

        /// <inheritdoc/>
        public async Task<T?> GetOrCreateAsync<T>(
            string key,
            Func<ICacheEntry, Task<T>> createFunc,
            TimeSpan? duration = null,
            CancellationToken cancellationToken = default)
            => await GetOrCreateAsync(string.Empty, key, createFunc, duration, cancellationToken);

        /// <inheritdoc/>
        public T? GetOrCreate<T>(string key, Func<T> createFunc, TimeSpan? duration = null)
            => GetOrCreate(string.Empty, key, createFunc, duration);

        /// <inheritdoc/>
        public void Delete(string key)
            => Delete(string.Empty, key);

        private Task<T?> CreateAsync<T>(CacheKey fullKey, Func<ICacheEntry, Task<T>> createFunc, TimeSpan? duration)
        {
            var expiration = ResolveExpiration(fullKey.GroupKey, duration);

            return _memoryCache.GetOrCreateAsync(
                fullKey,
                entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = expiration;
                    entry.Size = _cacheOptions.DefaultEntrySize;
                    return createFunc(entry);
                });
        }

        private T? Create<T>(CacheKey fullKey, Func<T> createFunc, TimeSpan? duration)
        {
            var expiration = ResolveExpiration(fullKey.GroupKey, duration);

            return _memoryCache.GetOrCreate(
                fullKey,
                entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = expiration;
                    entry.Size = _cacheOptions.DefaultEntrySize;
                    return createFunc();
                });
        }

        private static bool IsHeld(HeldKey? held, CacheKey key)
        {
            for (var node = held; node is not null; node = node.Parent)
            {
                if (!node.Released && node.Key == key)
                    return true;
            }

            return false;
        }

        private static bool CanBlockOnAsyncCallers()
            => SynchronizationContext.Current is null && TaskScheduler.Current == TaskScheduler.Default;

        private static CacheKey GetFullKey(string groupKey, string key)
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
            return new CacheKey(groupKey ?? string.Empty, key);
        }

        private TimeSpan ResolveExpiration(string groupKey, TimeSpan? duration)
            => duration ?? _cacheOptions.GetGroupDuration(groupKey) ?? _cacheOptions.Duration;

    }
}
