// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.ContentTypes;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Models.Requests;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Services.Streaming;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Files
{
    public record ResolveHlsSourceQuery(
        Guid NodeFileId,
        FileDownloadCredentials Credentials) : IRequest<ResolveHlsSourceResult>;

    public class ResolveHlsSourceQueryHandler(
        CottonDbContext _dbContext,
        IMediator _mediator,
        HlsPlaybackTokenService playbackTokens,
        FileGraphIntegrityVerifier _fileGraphIntegrity,
        IDatabaseIntegrityVerifier _integrity)
        : IRequestHandler<ResolveHlsSourceQuery, ResolveHlsSourceResult>
    {
        public async Task<ResolveHlsSourceResult> Handle(
            ResolveHlsSourceQuery request,
            CancellationToken ct)
        {
            Guid? playbackManifest = null;
            FileDownloadAccess? access;
            if (request.Credentials.IsValid && request.Credentials.DownloadToken is string token
                && playbackTokens.TryRead(token, request.NodeFileId, out Guid shareId,
                    out Guid ownerId, out Guid manifestId))
            {
                DateTime now = DateTime.UtcNow;
                string consumedShareMarker = HlsPlaybackTokenService.CreateConsumedShareMarker(shareId);
                DownloadToken? consumedShare = await _dbContext.DownloadTokens.SingleOrDefaultAsync(
                    x => x.Id == shareId
                        && x.NodeFileId == request.NodeFileId
                        && x.CreatedByUserId == ownerId
                        && x.DeleteAfterUse
                        && x.Token == consumedShareMarker
                        && (x.ExpiresAt == null || x.ExpiresAt > now), ct);
                if (consumedShare is null)
                {
                    return Failure(ResolveHlsSourceStatus.TokenNotFound);
                }

                _integrity.RequireValid(_dbContext, consumedShare, "file.hls-playback-token");
                access = new FileDownloadAccess(ownerId);
                playbackManifest = manifestId;
            }
            else
            {
                access = await _mediator.Send(
                    new ResolveFileDownloadAccessQuery(request.NodeFileId, request.Credentials), ct);
            }
            if (access is null)
            {
                return Failure(ResolveHlsSourceStatus.TokenNotFound);
            }

            NodeFile? nodeFile = await _dbContext.NodeFiles
                .Include(x => x.Node)
                .Include(x => x.FileManifest)
                .ThenInclude(x => x.FileManifestChunks)
                .ThenInclude(x => x.Chunk)
                .SingleOrDefaultAsync(x => x.Id == request.NodeFileId && x.OwnerId == access.UserId, ct);
            if (nodeFile is null || (playbackManifest.HasValue && nodeFile.FileManifestId != playbackManifest.Value))
            {
                return Failure(ResolveHlsSourceStatus.FileNotFound);
            }

            _fileGraphIntegrity.RequireValidContent(
                _dbContext,
                nodeFile,
                "file.hls-source");
            if (nodeFile.Node.Type != NodeType.Default)
            {
                return Failure(ResolveHlsSourceStatus.FileNotFound);
            }

            if (!VideoContentTypes.RequiresHls(nodeFile.ContentType))
            {
                return Failure(ResolveHlsSourceStatus.NotTranscodable);
            }

            return new ResolveHlsSourceResult(
                ResolveHlsSourceStatus.Success,
                nodeFile,
                access.ShareToken);
        }

        private static ResolveHlsSourceResult Failure(
            ResolveHlsSourceStatus status) => new(status);
    }
}
