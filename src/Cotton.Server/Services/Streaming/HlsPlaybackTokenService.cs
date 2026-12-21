// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Models;
using System.Buffers.Binary;

namespace Cotton.Server.Services.Streaming
{
    public class HlsPlaybackTokenService(CottonEncryptionSettings settings, TimeProvider clock,
        ILogger<HlsPlaybackTokenService> logger)
        : ProtectedTokenService(settings, "Cotton.Hls.Playback.v1", "cth1.", PayloadLength, logger)
    {
        private const int GuidSize = 16;
        private const int PayloadLength = 3 * GuidSize + sizeof(long);

        internal string Create(DownloadToken share, Guid manifestId)
        {
            DateTime expires = clock.GetUtcNow().UtcDateTime.AddMinutes(ShareLinkExpiration.DefaultMinutes);
            if (share.ExpiresAt is DateTime deadline && deadline < expires)
            {
                expires = deadline;
            }

            Span<byte> payload = stackalloc byte[PayloadLength];
            share.NodeFileId.TryWriteBytes(payload[..GuidSize]);
            share.CreatedByUserId.TryWriteBytes(payload.Slice(GuidSize, GuidSize));
            manifestId.TryWriteBytes(payload.Slice(2 * GuidSize, GuidSize));
            BinaryPrimitives.WriteInt64BigEndian(payload[(3 * GuidSize)..], expires.Ticks);
            return Protect(payload);
        }

        internal bool TryRead(string token, Guid nodeFileId, out Guid ownerId, out Guid manifestId)
        {
            ownerId = manifestId = Guid.Empty;
            Span<byte> payload = stackalloc byte[PayloadLength];
            if (!TryUnprotect(token, payload) || new Guid(payload[..GuidSize]) != nodeFileId
                || BinaryPrimitives.ReadInt64BigEndian(payload[(3 * GuidSize)..]) <= clock.GetUtcNow().UtcTicks)
            {
                return false;
            }

            ownerId = new Guid(payload.Slice(GuidSize, GuidSize));
            manifestId = new Guid(payload.Slice(2 * GuidSize, GuidSize));
            return true;
        }
    }
}
