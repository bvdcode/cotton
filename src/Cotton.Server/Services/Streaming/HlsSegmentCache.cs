// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Mediana;
using Mediana.Streaming.Hls;
using Microsoft.Extensions.Caching.Memory;

namespace Cotton.Server.Services.Streaming
{
    internal class HlsSegmentCache : IDisposable
    {
        private static readonly TimeSpan VideoPlanLifetime = TimeSpan.FromHours(1);
        private static readonly TimeSpan SessionIdleLifetime = TimeSpan.FromMinutes(2);
        private readonly MemoryCache _cache;
        private readonly long _sizeLimit;
        private readonly ILogger<HlsSegmentCache> _logger;
        private int _disposed;

        public HlsSegmentCache(HlsSegmentCacheOptions options, ILogger<HlsSegmentCache> logger)
        {
            ArgumentNullException.ThrowIfNull(options);

            _sizeLimit = Math.Max(0, options.SizeLimitBytes);
            _logger = logger;
            _cache = new MemoryCache(new MemoryCacheOptions
            {
                SizeLimit = _sizeLimit,
            });
        }

        public bool TryGet(HlsSegmentKey key, [NotNullWhen(true)] out byte[]? bytes)
        {
            if (_cache.TryGetValue<byte[]>(key, out byte[]? value) && value is { Length: > 0 })
            {
                bytes = value;
                return true;
            }

            bytes = null;
            return false;
        }

        public void Set(HlsSegmentKey key, byte[] bytes)
        {
            ArgumentNullException.ThrowIfNull(bytes);

            if (bytes.Length == 0 || (_sizeLimit > 0 && bytes.Length > _sizeLimit))
            {
                return;
            }

            _cache.Set(key, bytes, new MemoryCacheEntryOptions
            {
                Size = bytes.Length,
            });
        }

        internal bool TryGetPlan(HlsVideoPlanKey key, [NotNullWhen(true)] out HlsVideoPlan? plan) =>
            _cache.TryGetValue(key, out plan) && plan is not null;

        internal void SetPlan(HlsVideoPlanKey key, HlsVideoPlan plan)
        {
            _cache.Set(key, plan, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = VideoPlanLifetime,
                Size = plan.SizeBytes,
            });
        }

        internal MediaHlsSession? TakeSession((Guid Id, MediaHlsOptions Options) key)
        {
            if (!_cache.TryGetValue(key, out StrongBox<MediaHlsSession?>? entry) || entry is null)
            {
                return null;
            }

            MediaHlsSession? session = Interlocked.Exchange(ref entry.Value, null);
            _cache.Remove(key);
            return session;
        }

        internal void ReturnSession((Guid Id, MediaHlsOptions Options) key, MediaHlsSession session)
        {
            _cache.Set(key, new StrongBox<MediaHlsSession?>(session),
                new MemoryCacheEntryOptions()
                    .SetAbsoluteExpiration(SessionIdleLifetime)
                    .SetSize(session.AllocatedBufferBytes + (long)session.SegmentCount * Unsafe.SizeOf<HlsVideoWindow>())
                    .RegisterPostEvictionCallback(static (_, value, _, state) =>
                    {
                        if (value is StrongBox<MediaHlsSession?> entry
                            && Interlocked.Exchange(ref entry.Value, null) is MediaHlsSession evicted)
                        {
                            _ = DisposeSessionAsync(evicted, (ILogger<HlsSegmentCache>)state!);
                        }
                    }, _logger));
        }

        private static async Task DisposeSessionAsync(MediaHlsSession session, ILogger<HlsSegmentCache> logger)
        {
            try
            {
                await session.DisposeAsync();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not dispose an evicted HLS session");
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _cache.Clear();
            _cache.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
