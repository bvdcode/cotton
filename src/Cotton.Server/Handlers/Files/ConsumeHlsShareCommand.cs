// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Services.Streaming;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Files
{
    public record ConsumeHlsShareCommand(DownloadToken Share) : IRequest<bool>;

    public class ConsumeHlsShareCommandHandler(CottonDbContext db, TimeProvider clock,
        ILogger<ConsumeHlsShareCommandHandler> logger) : IRequestHandler<ConsumeHlsShareCommand, bool>
    {
        public async Task<bool> Handle(ConsumeHlsShareCommand request, CancellationToken ct)
        {
            DownloadToken share = request.Share;
            if (!share.DeleteAfterUse || share.ExpiresAt <= clock.GetUtcNow().UtcDateTime)
            {
                return false;
            }

            share.Token = HlsPlaybackTokenService.CreateConsumedShareMarker(share.Id);
            try
            {
                await db.SaveChangesAsync(ct);
                return true;
            }
            catch (DbUpdateConcurrencyException ex) when (ex.Entries.Count == 1 && ReferenceEquals(ex.Entries[0].Entity, share))
            {
                ex.Entries[0].State = EntityState.Detached;
                logger.LogDebug(ex, "One-time HLS share {ShareId} was already consumed or revoked.", share.Id);
                return false;
            }
        }
    }
}
