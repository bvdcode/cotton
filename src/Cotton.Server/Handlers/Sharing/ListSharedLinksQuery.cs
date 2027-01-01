// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Enums;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Services.Streaming;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    public record ListSharedLinksQuery(Guid UserId, bool IncludeExpired = false) : IRequest<SharedLinksResponseDto>;

    public class ListSharedLinksQueryHandler(CottonDbContext db, IDatabaseIntegrityVerifier integrity)
        : IRequestHandler<ListSharedLinksQuery, SharedLinksResponseDto>
    {
        public async Task<SharedLinksResponseDto> Handle(ListSharedLinksQuery request, CancellationToken ct)
        {
            DateTime now = DateTime.UtcNow;
            List<DownloadToken> fileLinks = await db.DownloadTokens
                .Include(link => link.NodeFile)
                .Where(link => link.CreatedByUserId == request.UserId && link.NodeFile.OwnerId == request.UserId
                    && !link.Token.StartsWith(HlsPlaybackTokenService.ConsumedShareTokenPrefix)
                    && (request.IncludeExpired || link.ExpiresAt == null || link.ExpiresAt > now))
                .ToListAsync(ct);
            List<NodeShareToken> folderLinks = await db.NodeShareTokens
                .Include(link => link.Node)
                .Where(link => link.CreatedByUserId == request.UserId && link.Node.OwnerId == request.UserId
                    && link.Node.Type == NodeType.Default
                    && (request.IncludeExpired || link.ExpiresAt == null || link.ExpiresAt > now))
                .ToListAsync(ct);

            SharedLinkDto[] links = fileLinks.Select(ToDto).Concat(folderLinks.Select(ToDto))
                .OrderByDescending(link => link.CreatedAt).ThenBy(link => link.Id).ToArray();
            return new SharedLinksResponseDto(now, links);
        }

        private SharedLinkDto ToDto(DownloadToken link)
        {
            integrity.RequireValid(db, link, "share-links.list-file");
            integrity.RequireValid(db, link.NodeFile, "share-links.file-target");
            return new SharedLinkDto
            {
                Id = link.Id,
                CreatedAt = link.CreatedAt,
                UpdatedAt = link.UpdatedAt,
                Kind = SharedLinkKind.File,
                TargetId = link.NodeFileId,
                DeleteAfterUse = link.DeleteAfterUse,
                Token = link.Token,
                Name = link.NodeFile.Name,
                SharedName = link.FileName,
                ExpiresAt = link.ExpiresAt,
                ContentType = link.NodeFile.ContentType,
                Metadata = link.NodeFile.Metadata,
            };
        }

        private SharedLinkDto ToDto(NodeShareToken link)
        {
            integrity.RequireValid(db, link, "share-links.list-folder");
            integrity.RequireValid(db, link.Node, "share-links.folder-target");
            return new SharedLinkDto
            {
                Id = link.Id,
                CreatedAt = link.CreatedAt,
                UpdatedAt = link.UpdatedAt,
                Kind = SharedLinkKind.Folder,
                TargetId = link.NodeId,
                AllowUpload = link.AllowUpload,
                HideFolderContent = link.HideFolderContent,
                Token = link.Token,
                Name = link.Node.Name,
                SharedName = link.Name,
                ExpiresAt = link.ExpiresAt,
                Metadata = link.Node.Metadata,
            };
        }
    }
}
