// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Validators;

namespace Cotton.Server.Services.WebDav
{
    public class WebDavLockManager
    {
        private readonly Lock _stateLock = new();
        private readonly Dictionary<string, WebDavLockInfo> _locks = [];

        public WebDavLockInfo? TryCreate(Guid userId, string path, TimeSpan timeout)
        {
            string key = GetKey(userId, NormalizePath(path));
            lock (_stateLock)
            {
                RemoveExpiredLocks();
                if (FindEffectiveLock(key) is not null || HasNestedLocks(key))
                {
                    return null;
                }

                WebDavLockInfo lockInfo = new(
                    $"opaquelocktoken:{Guid.NewGuid():D}",
                    DateTimeOffset.UtcNow.Add(timeout));
                _locks.Add(key, lockInfo);
                return lockInfo;
            }
        }

        public WebDavLockInfo? TryRefresh(Guid userId, string path, IReadOnlySet<string> tokens, TimeSpan timeout)
        {
            lock (_stateLock)
            {
                RemoveExpiredLocks();
                string? key = FindEffectiveLock(GetKey(userId, NormalizePath(path)));
                if (key is null || !tokens.Contains(_locks[key].Token))
                {
                    return null;
                }

                _locks[key] = _locks[key] with { ExpiresAt = DateTimeOffset.UtcNow.Add(timeout) };
                return _locks[key];
            }
        }

        public void Unlock(Guid userId, string path, string token)
        {
            string key = GetKey(userId, NormalizePath(path));
            lock (_stateLock)
            {
                if (_locks.TryGetValue(key, out WebDavLockInfo? lockInfo) && lockInfo.Token == token)
                {
                    _locks.Remove(key);
                }
            }
        }

        public void Release(Guid userId, string path)
        {
            string key = GetKey(userId, NormalizePath(path));
            lock (_stateLock)
            {
                foreach (string releasedKey in _locks.Keys.Where(item => item == key || IsNested(key, item)).ToArray())
                {
                    _locks.Remove(releasedKey);
                }
            }
        }

        public bool IsSatisfied(Guid userId, string path, IReadOnlySet<string> tokens, bool includeNested = false)
        {
            string key = GetKey(userId, NormalizePath(path));
            lock (_stateLock)
            {
                RemoveExpiredLocks();
                string? effectiveKey = FindEffectiveLock(key);
                return (effectiveKey is null || tokens.Contains(_locks[effectiveKey].Token))
                    && (!includeNested || _locks
                        .Where(item => IsNested(key, item.Key))
                        .All(item => tokens.Contains(item.Value.Token)));
            }
        }

        private string? FindEffectiveLock(string key)
        {
            for (string? current = key; current is not null; current = GetParentKey(current))
            {
                if (_locks.ContainsKey(current))
                {
                    return current;
                }
            }

            return null;
        }

        private bool HasNestedLocks(string key) => _locks.Keys.Any(item => IsNested(key, item));

        private static bool IsNested(string key, string candidate)
            => candidate.StartsWith(key + WebDavPathResolver.PathSeparator, StringComparison.Ordinal);

        private static string NormalizePath(string path)
        {
            return string.Join(WebDavPathResolver.PathSeparator, path
                .Replace('\\', WebDavPathResolver.PathSeparator)
                .Split(WebDavPathResolver.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Select(segment => NameValidator.GetNameKey(segment.Trim().TrimEnd('.'))));
        }

        private static string GetKey(Guid userId, string path)
            => path.Length == 0 ? $"{userId:N}" : $"{userId:N}{WebDavPathResolver.PathSeparator}{path}";

        private static string? GetParentKey(string key)
        {
            int separatorIndex = key.LastIndexOf(WebDavPathResolver.PathSeparator);
            return separatorIndex < 0 ? null : key[..separatorIndex];
        }

        private void RemoveExpiredLocks()
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            foreach (string key in _locks.Where(item => item.Value.ExpiresAt <= now).Select(item => item.Key).ToArray())
            {
                _locks.Remove(key);
            }
        }
    }
}
