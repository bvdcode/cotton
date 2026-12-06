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

    public class RevokeSharedLinkRequestHandler(CottonDbContext db, IDatabaseIntegrityVerifier integrity)
        : IRequestHandler<RevokeSharedLinkRequest, bool>
    {
        public async Task<bool> Handle(RevokeSharedLinkRequest request, CancellationToken ct)
        {
            IPublicShareToken? link = request.Kind switch
            {
                SharedLinkKind.File => await db.DownloadTokens.SingleOrDefaultAsync(
                    link => link.Id == request.Id && link.CreatedByUserId == request.UserId, ct),
                SharedLinkKind.Folder => await db.NodeShareTokens.SingleOrDefaultAsync(
                    link => link.Id == request.Id && link.CreatedByUserId == request.UserId, ct),
                _ => throw new BadRequestException("Invalid shared link type."),
            };
            if (link is null)
            {
                return false;
            }

            integrity.RequireValid(db, link, "share-links.revoke");
            DateTime now = DateTime.UtcNow;
            if (link.ExpiresAt is null || link.ExpiresAt > now)
            {
                link.ExpiresAt = now;
                await db.SaveChangesAsync(ct);
            }
            return true;
        }
    }
}
