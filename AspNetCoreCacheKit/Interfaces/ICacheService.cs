using Microsoft.Extensions.Caching.Memory;

namespace AspNetCoreCacheKit.Interfaces
{
    /// <summary>
    /// Group-based caching abstraction over <see cref="IMemoryCache"/> with per-entry and
    /// per-group expiration.
    /// </summary>
    public interface ICacheService
    {
        /// <summary>Writes <paramref name="value"/> to the cache under <paramref name="groupKey"/> + <paramref name="key"/>.</summary>
        /// <param name="groupKey">Logical group the entry belongs to; used to resolve the group's configured duration.</param>
        /// <param name="key">Entry key, unique within <paramref name="groupKey"/>.</param>
        /// <param name="value">Value to store.</param>
        /// <param name="duration">Explicit expiration override; falls back to the group duration, then the global duration.</param>
        void Set<T>(string groupKey, string key, T value, TimeSpan? duration = null);

        /// <summary>Writes <paramref name="value"/> to the cache under <paramref name="key"/>, with no group.</summary>
        /// <remarks>
        /// When <paramref name="value"/> is a <see cref="string"/>, pass the duration by name
        /// (<c>duration: ...</c>): <c>Set("key", "text", someTimeSpan)</c> binds to the group overload
        /// and stores the <see cref="TimeSpan"/>.
        /// </remarks>
        /// <param name="key">Entry key.</param>
        /// <param name="value">Value to store.</param>
        /// <param name="duration">Explicit expiration override; falls back to the global duration.</param>
        void Set<T>(string key, T value, TimeSpan? duration = null);

        /// <summary>
        /// Returns the cached value for <paramref name="groupKey"/> + <paramref name="key"/>, or
        /// invokes <paramref name="createFunc"/> and caches its result on a miss.
        /// </summary>
        /// <param name="groupKey">Logical group the entry belongs to; used to resolve the group's configured duration.</param>
        /// <param name="key">Entry key, unique within <paramref name="groupKey"/>.</param>
        /// <param name="createFunc">Factory invoked on a cache miss.</param>
        /// <param name="duration">Explicit expiration override; falls back to the group duration, then the global duration.</param>
        /// <param name="cancellationToken">See remarks.</param>
        /// <remarks>
        /// <paramref name="cancellationToken"/> is checked before the cache lookup and also cancels
        /// the wait for a concurrent caller already populating the same key. It does not cancel an
        /// in-flight <paramref name="createFunc"/> call — pass the token to the work done inside
        /// <paramref name="createFunc"/> if needed. It is ignored when caching is disabled.
        /// <para>A <c>null</c> result is cached like any other value.</para>
        /// </remarks>
        Task<T?> GetOrCreateAsync<T>(
            string groupKey,
            string key,
            Func<ICacheEntry, Task<T>> createFunc,
            TimeSpan? duration = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Returns the cached value for <paramref name="key"/>, or invokes
        /// <paramref name="createFunc"/> and caches its result on a miss. No group.
        /// </summary>
        /// <param name="key">Entry key.</param>
        /// <param name="createFunc">Factory invoked on a cache miss.</param>
        /// <param name="duration">Explicit expiration override; falls back to the global duration.</param>
        /// <param name="cancellationToken">See remarks.</param>
        /// <remarks>
        /// <paramref name="cancellationToken"/> is checked before the cache lookup and also cancels
        /// the wait for a concurrent caller already populating the same key. It does not cancel an
        /// in-flight <paramref name="createFunc"/> call — pass the token to the work done inside
        /// <paramref name="createFunc"/> if needed. It is ignored when caching is disabled.
        /// <para>A <c>null</c> result is cached like any other value.</para>
        /// </remarks>
        Task<T?> GetOrCreateAsync<T>(
           string key,
           Func<ICacheEntry, Task<T>> createFunc,
           TimeSpan? duration = null,
           CancellationToken cancellationToken = default);

        /// <summary>
        /// Returns the cached value for <paramref name="key"/>, or invokes
        /// <paramref name="createFunc"/> and caches its result on a miss. No group.
        /// </summary>
        /// <param name="key">Entry key.</param>
        /// <param name="createFunc">Factory invoked on a cache miss.</param>
        /// <param name="duration">Explicit expiration override; falls back to the global duration.</param>
        T? GetOrCreate<T>(string key, Func<T> createFunc, TimeSpan? duration = null);

        /// <summary>
        /// Returns the cached value for <paramref name="groupKey"/> + <paramref name="key"/>, or
        /// invokes <paramref name="createFunc"/> and caches its result on a miss.
        /// </summary>
        /// <param name="groupKey">Logical group the entry belongs to; used to resolve the group's configured duration.</param>
        /// <param name="key">Entry key, unique within <paramref name="groupKey"/>.</param>
        /// <param name="createFunc">Factory invoked on a cache miss.</param>
        /// <param name="duration">Explicit expiration override; falls back to the group duration, then the global duration.</param>
        T? GetOrCreate<T>(
            string groupKey,
            string key,
            Func<T> createFunc,
            TimeSpan? duration = null);

        /// <summary>Removes the entry at <paramref name="groupKey"/> + <paramref name="key"/>, if present.</summary>
        void Delete(string groupKey, string key);

        /// <summary>Removes the entry at <paramref name="key"/>, if present. No group.</summary>
        void Delete(string key);

        /// <summary>Removes every entry stored under <paramref name="groupKey"/>.</summary>
        /// <param name="groupKey">Group to clear; must not be null or empty.</param>
        /// <remarks>
        /// Scans all the keys of the underlying cache, so the cost grows with the total number of
        /// entries. A value whose factory is still running is stored when the factory completes.
        /// </remarks>
        /// <exception cref="NotSupportedException">
        /// The implementation does not support it, or the underlying <see cref="IMemoryCache"/> is not a <see cref="MemoryCache"/>.
        /// </exception>
        void DeleteGroup(string groupKey)
            => throw new NotSupportedException($"{GetType()} does not implement {nameof(DeleteGroup)}.");

        /// <summary>Reads the entry at <paramref name="groupKey"/> + <paramref name="key"/> without creating it.</summary>
        /// <param name="groupKey">Logical group the entry belongs to.</param>
        /// <param name="key">Entry key, unique within <paramref name="groupKey"/>.</param>
        /// <param name="value">The cached value, which may be <c>null</c> if <c>null</c> was cached.</param>
        /// <returns><c>true</c> if an entry of type <typeparamref name="T"/> exists; always <c>false</c> when caching is disabled.</returns>
        /// <exception cref="NotSupportedException">The implementation does not support it.</exception>
        bool TryGet<T>(string groupKey, string key, out T? value)
            => throw new NotSupportedException($"{GetType()} does not implement {nameof(TryGet)}.");

        /// <summary>Reads the entry at <paramref name="key"/> without creating it. No group.</summary>
        /// <param name="key">Entry key.</param>
        /// <param name="value">The cached value, which may be <c>null</c> if <c>null</c> was cached.</param>
        /// <returns><c>true</c> if an entry of type <typeparamref name="T"/> exists; always <c>false</c> when caching is disabled.</returns>
        /// <exception cref="NotSupportedException">The implementation does not support it.</exception>
        bool TryGet<T>(string key, out T? value)
            => throw new NotSupportedException($"{GetType()} does not implement {nameof(TryGet)}.");
    }
}
