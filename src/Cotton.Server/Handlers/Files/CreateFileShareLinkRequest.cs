// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Extensions;
using Cotton.Server.Models;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Files
{
    public record CreateFileShareLinkRequest(
        Guid UserId,
        Guid NodeFileId,
        int? ExpireAfterMinutes,
        string? CustomToken,
        bool DeleteAfterUse,
        string? ReplacedToken = null) : IRequest<CreateFileShareLinkResult>;

    public class CreateFileShareLinkRequestHandler(
        CottonDbContext _dbContext,
        PublicShareTokenGenerator _publicShareTokens,
        IDatabaseIntegrityVerifier _integrity)
        : IRequestHandler<CreateFileShareLinkRequest, CreateFileShareLinkResult>
    {
        public async Task<CreateFileShareLinkResult> Handle(
            CreateFileShareLinkRequest request,
            CancellationToken ct)
        {
            DateTime? expiresAt = ShareLinkExpiration.FromMinutes(request.ExpireAfterMinutes);
            NodeFile? nodeFile = await _dbContext.NodeFiles
                .Where(x => x.Id == request.NodeFileId && x.OwnerId == request.UserId)
                .Include(x => x.Node)
                .SingleOrDefaultAsync(ct);
            if (nodeFile is null || nodeFile.Node.Type != NodeType.Default)
            {
                return new CreateFileShareLinkResult(CreateFileShareLinkStatus.FileNotFound);
            }

            DownloadToken token = new()
            {
                FileName = nodeFile.Name,
                DeleteAfterUse = request.DeleteAfterUse,
                CreatedByUserId = request.UserId,
                NodeFileId = nodeFile.Id,
                ExpiresAt = expiresAt,
                Token = !string.IsNullOrWhiteSpace(request.CustomToken)
                    ? request.CustomToken
                    : await _publicShareTokens.CreateUniqueAsync(ct),
            };
            DownloadToken? replaced = await FindReplacedLinkAsync(request, ct);
            bool created = await _dbContext.TryCreatePublicShareTokenAsync(token, replaced, ct);
            if (!created)
            {
                return new CreateFileShareLinkResult(CreateFileShareLinkStatus.TokenConflict);
            }
            return new CreateFileShareLinkResult(
                CreateFileShareLinkStatus.Created,
                Routes.V1.Files + $"/{nodeFile.Id}/download?token={token.Token}");
        }

        private async Task<DownloadToken?> FindReplacedLinkAsync(CreateFileShareLinkRequest request, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(request.ReplacedToken))
            {
                return null;
            }

            DateTime now = DateTime.UtcNow;
            DownloadToken? link = await _dbContext.DownloadTokens.SingleOrDefaultAsync(
                x => x.Token == request.ReplacedToken
                    && x.NodeFileId == request.NodeFileId
                    && x.CreatedByUserId == request.UserId
                    && (x.ExpiresAt == null || x.ExpiresAt > now), ct);
            if (link is not null)
            {
                _integrity.RequireValid(_dbContext, link, "share-links.replace");
            }
            return link;
        }
    }
}
