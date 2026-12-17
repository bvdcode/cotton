// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Concurrency;
using Cotton.Server.Abstractions;
using Cotton.Server.Extensions;
using EasyExtensions.AspNetCore.Extensions;
using Microsoft.Extensions.Caching.Memory;
using System.Net;

namespace Cotton.Server.Services
{
    public class SharedLinkAccessNotifier(
        IMemoryCache _cache,
        IServiceScopeFactory _scopeFactory,
        IGeoLookupService _geoLookup,
        ILogger<SharedLinkAccessNotifier> _logger) : ISharedLinkAccessNotifier
    {
        private static readonly KeyedAsyncGate<string> Gates = new(StringComparer.Ordinal);

        private static string BuildKey(Guid ownerId, Guid tokenId, string ip, string userAgent) =>
            $"shared-access:{ownerId:N}:{tokenId:N}:{ip}:{userAgent}";

        public async Task NotifyOnceAsync(Guid ownerId, Guid tokenId, string name, HttpContext httpContext, CancellationToken ct)
        {
            if (!HttpMethods.IsGet(httpContext.Request.Method))
            {
                return;
            }

            IPAddress requestIp = httpContext.Request.GetTrustedClientIPAddress();
            string ip = requestIp.ToString();
            string userAgent = httpContext.Request.Headers.UserAgent.ToString();

            string cacheKey = BuildKey(ownerId, tokenId, ip, userAgent);

            await using IAsyncDisposable gate = await Gates.EnterAsync(cacheKey, ct);
            if (_cache.TryGetValue(cacheKey, out _))
            {
                return;
            }

            try
            {
                await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                INotificationsProvider notifications = scope.ServiceProvider.GetRequiredService<INotificationsProvider>();
                await notifications.SendSharedLinkOpenedNotificationAsync(
                    _geoLookup,
                    ownerId,
                    name,
                    requestIp,
                    httpContext.Request.Headers.UserAgent);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Failed to send the notification for shared link {SharedLinkId}.", tokenId);
                return;
            }

            _cache.Set(cacheKey, true, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10)
            });
        }
    }
}
