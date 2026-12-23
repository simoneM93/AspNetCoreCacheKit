namespace AspNetCoreCacheKit
{
    /// <summary>
    /// Per-key locks that exist only while at least one caller is using them, so the pool
    /// never outgrows the number of cache misses currently in flight.
    /// </summary>
    internal sealed class KeyLockPool<TKey> where TKey : notnull
    {
        private readonly Dictionary<TKey, KeyLock> _locks = [];

        /// <summary>Number of locks currently in use.</summary>
        internal int Count
        {
            get
            {
                lock (_locks)
                    return _locks.Count;
            }
        }

        /// <summary>Gets the lock for <paramref name="key"/>. Every call must be paired with <see cref="Return"/>.</summary>
        internal KeyLock Rent(TKey key)
        {
            lock (_locks)
            {
                if (!_locks.TryGetValue(key, out var keyLock))
                    _locks[key] = keyLock = new KeyLock();

                keyLock.Users++;
                return keyLock;
            }
        }

        internal void Return(TKey key, KeyLock keyLock)
        {
            lock (_locks)
            {
                if (--keyLock.Users == 0)
                    _locks.Remove(key);
            }
        }

        internal sealed class KeyLock
        {
            /// <summary>Number of callers holding or waiting for this lock. Guarded by the pool.</summary>
            internal int Users;

            /// <summary>Taken by async callers, and by sync callers when they can safely wait for one.</summary>
            internal readonly SemaphoreSlim Semaphore = new(1, 1);

            /// <summary>Taken by sync callers only, always after <see cref="Semaphore"/>.</summary>
            internal readonly object SyncRoot = new();
        }
    }
}
