// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Services
{
    internal class KeyedAsyncGate<TKey>(IEqualityComparer<TKey>? comparer = null)
        where TKey : notnull
    {
        private readonly Lock _gateLock = new();
        private readonly Dictionary<TKey, (SemaphoreSlim Semaphore, int Users)> _gates = new(comparer);

        public int Count
        {
            get
            {
                lock (_gateLock)
                {
                    return _gates.Count;
                }
            }
        }

        public async ValueTask<IAsyncDisposable> EnterAsync(
            TKey key,
            CancellationToken cancellationToken)
        {
            SemaphoreSlim semaphore;
            lock (_gateLock)
            {
                if (!_gates.TryGetValue(key, out (SemaphoreSlim Semaphore, int Users) entry))
                {
                    entry = (new SemaphoreSlim(1, 1), 0);
                }
                semaphore = entry.Semaphore;
                _gates[key] = (semaphore, entry.Users + 1);
            }

            bool acquired = false;
            try
            {
                await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                acquired = true;
                return new AsyncGateLease(() => Release(key, semaphore));
            }
            finally
            {
                if (!acquired)
                {
                    ReleaseReference(key);
                }
            }
        }

        private void Release(TKey key, SemaphoreSlim semaphore)
        {
            semaphore.Release();
            ReleaseReference(key);
        }

        private void ReleaseReference(TKey key)
        {
            lock (_gateLock)
            {
                (SemaphoreSlim semaphore, int users) = _gates[key];
                if (users == 1)
                {
                    _gates.Remove(key);
                    semaphore.Dispose();
                    return;
                }

                _gates[key] = (semaphore, users - 1);
            }
        }
    }
}
