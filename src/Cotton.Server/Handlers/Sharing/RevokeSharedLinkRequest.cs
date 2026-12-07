// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Abstractions;
using Cotton.Server.Models.Enums;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    public record RevokeSharedLinkRequest(Guid UserId, SharedLinkKind Kind, Guid Id) : IRequest<bool>;

    public class RevokeSharedLinkRequestHandler(
        CottonDbContext db,
        IDatabaseIntegrityVerifier integrity,
        ILogger<RevokeSharedLinkRequestHandler> logger)
        : IRequestHandler<RevokeSharedLinkRequest, bool>
    {
        public async Task<bool> Handle(RevokeSharedLinkRequest request, CancellationToken ct)
        {
            IPublicShareToken? link = await FindLinkAsync(request, ct);
            if (link is null)
            {
                return false;
            }

            integrity.RequireValid(db, link, "share-links.revoke");
            DateTime now = DateTime.UtcNow;
            if (link.ExpiresAt <= now)
            {
                return true;
            }

            link.ExpiresAt = now;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException ex) when (ex.Entries.Count == 1 && ReferenceEquals(ex.Entries[0].Entity, link))
            {
                ex.Entries[0].State = EntityState.Detached;
                IPublicShareToken? current = await FindLinkAsync(request, ct);
                if (current is null)
                {
                    return false;
                }

                integrity.RequireValid(db, current, "share-links.revoke");
                if (current.ExpiresAt <= DateTime.UtcNow)
                {
                    return true;
                }

                logger.LogWarning(ex, "Concurrent update left shared link {SharedLinkId} active.", request.Id);
                throw;
            }

            return true;
        }

        private async Task<IPublicShareToken?> FindLinkAsync(RevokeSharedLinkRequest request, CancellationToken ct)
            => request.Kind switch
            {
                SharedLinkKind.File => await db.DownloadTokens.SingleOrDefaultAsync(
                    link => link.Id == request.Id && link.CreatedByUserId == request.UserId, ct),
                SharedLinkKind.Folder => await db.NodeShareTokens.SingleOrDefaultAsync(
                    link => link.Id == request.Id && link.CreatedByUserId == request.UserId, ct),
                _ => throw new BadRequestException("Invalid shared link type."),
            };
    }
}
