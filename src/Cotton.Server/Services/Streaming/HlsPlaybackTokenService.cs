// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Models;
using System.Buffers.Binary;

namespace Cotton.Server.Services.Streaming
{
    public class HlsPlaybackTokenService(CottonEncryptionSettings settings, TimeProvider clock,
        ILogger<HlsPlaybackTokenService> logger)
        : ProtectedTokenService(settings, "Cotton.Hls.Playback.v2", "cth2.", PayloadLength, logger)
    {
        private const int GuidSize = 16;
        private const int PayloadLength = 4 * GuidSize + sizeof(long);
        internal const string ConsumedShareTokenPrefix = "cth2-consumed-";

        internal string Create(DownloadToken share, Guid manifestId)
        {
            DateTime expires = clock.GetUtcNow().UtcDateTime.AddMinutes(ShareLinkExpiration.DefaultMinutes);
            if (share.ExpiresAt is DateTime deadline && deadline < expires)
            {
                expires = deadline;
            }

            Span<byte> payload = stackalloc byte[PayloadLength];
            share.Id.TryWriteBytes(payload[..GuidSize]);
            share.NodeFileId.TryWriteBytes(payload.Slice(GuidSize, GuidSize));
            share.CreatedByUserId.TryWriteBytes(payload.Slice(2 * GuidSize, GuidSize));
            manifestId.TryWriteBytes(payload.Slice(3 * GuidSize, GuidSize));
            BinaryPrimitives.WriteInt64BigEndian(payload[(4 * GuidSize)..], expires.Ticks);
            return Protect(payload);
        }

        internal static string CreateConsumedShareMarker(Guid shareId) =>
            ConsumedShareTokenPrefix + shareId.ToString("N");

        internal bool TryRead(string token, Guid nodeFileId, out Guid shareId,
            out Guid ownerId, out Guid manifestId)
        {
            shareId = ownerId = manifestId = Guid.Empty;
            Span<byte> payload = stackalloc byte[PayloadLength];
            if (!TryUnprotect(token, payload) || new Guid(payload.Slice(GuidSize, GuidSize)) != nodeFileId
                || BinaryPrimitives.ReadInt64BigEndian(payload[(4 * GuidSize)..]) <= clock.GetUtcNow().UtcTicks)
            {
                return false;
            }

            shareId = new Guid(payload[..GuidSize]);
            ownerId = new Guid(payload.Slice(2 * GuidSize, GuidSize));
            manifestId = new Guid(payload.Slice(3 * GuidSize, GuidSize));
            return true;
        }
    }
}
