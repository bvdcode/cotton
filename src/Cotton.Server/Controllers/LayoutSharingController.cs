// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Files;
using Cotton.Nodes;
using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Cotton.Server.Handlers.Layouts;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Requests;
using Cotton.Server.Services;
using Cotton.Storage.Abstractions;
using Cotton.Storage.Extensions;
using EasyExtensions;
using EasyExtensions.AspNetCore.Extensions;
using EasyExtensions.Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;

namespace Cotton.Server.Controllers
{
    [ApiController]
    [Route(Routes.V1.Layouts)]
    public class LayoutSharingController(
        IMediator _mediator,
        IStoragePipeline _storage,
        PublicShareLookupFailureLimiter _publicShareLookupFailures) : ControllerBase
    {
        [Authorize]
        [HttpGet("shared-with-me")]
        public async Task<IActionResult> GetSharedNodes(CancellationToken cancellationToken)
        {
            IReadOnlyList<ReceivedNodeShareDto> shares = await _mediator.Send(
                new ListSharedNodesQuery(User.GetUserId()),
                cancellationToken);
            return Ok(shares);
        }

        [Authorize]
        [HttpGet("shared-by-me")]
        public async Task<IActionResult> GetGrantedNodeShares(CancellationToken cancellationToken)
        {
            IReadOnlyList<NodeUserShareDto> shares = await _mediator.Send(
                new ListGrantedNodeSharesQuery(User.GetUserId()),
                cancellationToken);
            return Ok(shares);
        }

        [Authorize]
        [HttpGet("nodes/{nodeId:guid}/shares")]
        public async Task<IActionResult> GetNodeUserShares(
            [FromRoute] Guid nodeId,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<NodeUserShareDto> shares = await _mediator.Send(
                new ListNodeUserSharesQuery(User.GetUserId(), nodeId),
                cancellationToken);
            return Ok(shares);
        }

        [Authorize]
        [HttpPut("nodes/{nodeId:guid}/shares")]
        public async Task<IActionResult> GrantNodeUserShare(
            [FromRoute] Guid nodeId,
            [FromBody] GrantNodeUserShareRequestDto request,
            CancellationToken cancellationToken)
        {
            NodeUserShareDto share = await _mediator.Send(
                new GrantNodeUserShareRequest(
                    User.GetUserId(),
                    nodeId,
                    request.Username,
                    request.Permission!.Value),
                cancellationToken);
            return Ok(share);
        }

        [Authorize]
        [HttpDelete("nodes/{nodeId:guid}/shares/{userId:guid}")]
        public async Task<IActionResult> RevokeNodeUserShare(
            [FromRoute] Guid nodeId,
            [FromRoute] Guid userId,
            CancellationToken cancellationToken)
        {
            bool revoked = await _mediator.Send(
                new RevokeNodeUserShareRequest(User.GetUserId(), nodeId, userId),
                cancellationToken);
            return revoked ? NoContent() : NotFound();
        }

        [Authorize]
        [HttpPut("nodes/{nodeId:guid}/mount")]
        public async Task<IActionResult> MountSharedNode(
            [FromRoute] Guid nodeId,
            [FromBody] MountSharedNodeRequestDto request,
            CancellationToken cancellationToken)
        {
            ReceivedNodeShareDto share = await _mediator.Send(
                new MountSharedNodeRequest(User.GetUserId(), nodeId, request.ParentId, request.Name),
                cancellationToken);
            return Ok(share);
        }

        [Authorize]
        [HttpDelete("nodes/{nodeId:guid}/mount")]
        public async Task<IActionResult> UnmountSharedNode(
            [FromRoute] Guid nodeId,
            CancellationToken cancellationToken)
        {
            bool unmounted = await _mediator.Send(
                new UnmountSharedNodeRequest(User.GetUserId(), nodeId),
                cancellationToken);
            return unmounted ? NoContent() : NotFound();
        }

        [Authorize]
        [HttpGet("nodes/{nodeId:guid}/share-link")]
        public async Task<IActionResult> GetNodeShareLink(
            [FromRoute] Guid nodeId,
            [FromQuery] ShareLinkExpirationOptions expiration,
            [FromQuery] string? customToken = "",
            [FromQuery] bool allowUpload = false,
            [FromQuery] bool hideFolderContent = false,
            [FromQuery] string? replacedToken = null)
        {
            Guid userId = User.GetUserId();
            CreateNodeShareLinkRequest request = new(
                userId,
                nodeId,
                expiration.ExpireAfterMinutes,
                customToken,
                allowUpload,
                hideFolderContent,
                replacedToken);
            CreateNodeShareLinkResult result = await _mediator.Send(
                request,
                HttpContext.RequestAborted);

            return result.Status switch
            {
                CreateNodeShareLinkStatus.Created => Ok(result.Link),
                CreateNodeShareLinkStatus.NodeNotFound => CottonResult.NotFound("Node not found."),
                CreateNodeShareLinkStatus.TokenConflict => this.ApiConflict(
                    "The custom token is already in use. Please choose a different one."),
                _ => throw new ArgumentOutOfRangeException(nameof(result.Status)),
            };
        }

        [AllowAnonymous]
        [HttpGet("shared/{token}")]
        public async Task<IActionResult> GetSharedNodeInfo([FromRoute] string token)
        {
            IActionResult? blocked = this.GetPublicShareLookupBlockRejection(
                _publicShareLookupFailures,
                token);
            if (blocked is not null)
            {
                return blocked;
            }

            SharedNodeInfoDto? info = await _mediator.Send(
                new GetSharedNodeInfoQuery(token, HttpContext),
                HttpContext.RequestAborted);
            if (info is null)
            {
                return this.ApiPublicShareNotFound(
                    _publicShareLookupFailures,
                    token,
                    "Shared folder not found.");
            }

            return Ok(info);
        }

        [AllowAnonymous]
        [HttpGet("shared/{token}/stats")]
        public async Task<IActionResult> GetSharedNodeStats(
            [FromRoute] string token,
            [FromQuery] Guid? nodeId = null)
        {
            IActionResult? blocked = this.GetPublicShareLookupBlockRejection(
                _publicShareLookupFailures,
                token);
            if (blocked is not null)
            {
                return blocked;
            }

            FolderStatsDto? stats = await _mediator.Send(
                new GetSharedNodeStatsQuery(token, nodeId),
                HttpContext.RequestAborted);
            return stats is not null
                ? Ok(stats)
                : this.ApiPublicShareNotFound(_publicShareLookupFailures, token, "Shared folder not found.");
        }

        [AllowAnonymous]
        [HttpGet("shared/{token}/children")]
        public async Task<IActionResult> GetSharedNodeChildren(
            [FromRoute] string token,
            [FromQuery] Guid? nodeId = null,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 100)
        {
            IActionResult? blocked = this.GetPublicShareLookupBlockRejection(
                _publicShareLookupFailures,
                token);
            if (blocked is not null)
            {
                return blocked;
            }

            GetSharedNodeChildrenQuery query = new(token, nodeId, page, pageSize);
            GetSharedNodeChildrenResult result = await _mediator.Send(
                query,
                HttpContext.RequestAborted);
            switch (result.Status)
            {
                case GetSharedNodeChildrenStatus.Success:
                    Response.Headers.Append(
                        "X-Total-Count",
                        result.TotalCount.ToString());
                    return Ok(result.Content);
                case GetSharedNodeChildrenStatus.SharedFolderNotFound:
                    return this.ApiPublicShareNotFound(
                        _publicShareLookupFailures,
                        token,
                        "Shared folder not found.");
                case GetSharedNodeChildrenStatus.FolderNotFound:
                    return this.ApiNotFound("Folder not found.");
                default:
                    throw new ArgumentOutOfRangeException(nameof(result.Status));
            }
        }

        [AllowAnonymous]
        [HttpGet("shared/{token}/ancestors/{nodeId:guid}")]
        public async Task<IActionResult> GetSharedNodeAncestors(
            [FromRoute] string token,
            [FromRoute] Guid nodeId)
        {
            IActionResult? blocked = this.GetPublicShareLookupBlockRejection(
                _publicShareLookupFailures,
                token);
            if (blocked is not null)
            {
                return blocked;
            }

            GetSharedNodeAncestorsQuery query = new(token, nodeId);
            GetSharedNodeAncestorsResult result = await _mediator.Send(
                query,
                HttpContext.RequestAborted);
            switch (result.Status)
            {
                case GetSharedNodeAncestorsStatus.Success:
                    return Ok(result.Ancestors);
                case GetSharedNodeAncestorsStatus.SharedFolderNotFound:
                    return this.ApiPublicShareNotFound(
                        _publicShareLookupFailures,
                        token,
                        "Shared folder not found.");
                case GetSharedNodeAncestorsStatus.FolderNotFound:
                    return this.ApiNotFound("Folder not found.");
                case GetSharedNodeAncestorsStatus.InvalidHierarchy:
                    return this.ApiConflict(result.Error!);
                default:
                    throw new ArgumentOutOfRangeException(nameof(result.Status));
            }
        }

        [AllowAnonymous]
        [EnableRateLimiting(AuthRateLimitPolicies.PublicShareArchive)]
        [HttpPost("shared/{token}/archives/download-link")]
        public async Task<IActionResult> CreateSharedArchiveDownloadLink(
            [FromRoute] string token,
            [FromQuery] Guid? nodeId,
            CancellationToken cancellationToken)
        {
            IActionResult? blocked = this.GetPublicShareLookupBlockRejection(
                _publicShareLookupFailures,
                token);
            if (blocked is not null)
            {
                return blocked;
            }

            CreateSharedArchiveDownloadLinkRequest request = new(token, nodeId);
            CreateSharedArchiveDownloadLinkResult result = await _mediator.Send(
                request,
                cancellationToken);
            switch (result.Status)
            {
                case CreateSharedArchiveDownloadLinkStatus.ArchiveResult:
                    CreateArchiveDownloadLinkResult archive = result.Archive!;
                    return archive.StatusCode switch
                    {
                        StatusCodes.Status200OK => Ok(archive.Link),
                        StatusCodes.Status400BadRequest => BadRequest(archive.Error),
                        StatusCodes.Status404NotFound => NotFound(archive.Error),
                        _ => StatusCode(archive.StatusCode, archive.Error),
                    };
                case CreateSharedArchiveDownloadLinkStatus.SharedFolderNotFound:
                    return this.ApiPublicShareNotFound(
                        _publicShareLookupFailures,
                        token,
                        "Shared folder not found.");
                case CreateSharedArchiveDownloadLinkStatus.FolderNotFound:
                    return this.ApiNotFound("Folder not found.");
                default:
                    throw new ArgumentOutOfRangeException(nameof(result.Status));
            }
        }

        [AllowAnonymous]
        [HttpGet("shared/{token}/files/{nodeFileId:guid}/content")]
        public async Task<IActionResult> DownloadSharedNodeFile(
            [FromRoute] string token,
            [FromRoute] Guid nodeFileId,
            [FromQuery] bool download = true,
            [FromQuery] bool preview = false)
        {
            IActionResult? blocked = this.GetPublicShareLookupBlockRejection(
                _publicShareLookupFailures,
                token);
            if (blocked is not null)
            {
                return blocked;
            }

            GetSharedNodeFileContentQuery query = new(token, nodeFileId, preview);
            GetSharedNodeFileContentResult result = await _mediator.Send(
                query,
                HttpContext.RequestAborted);
            switch (result.Status)
            {
                case GetSharedNodeFileContentStatus.Success:
                    NodeFile nodeFile = result.NodeFile!;
                    return result.ServesPreview
                        ? ServeSharedLargePreview(nodeFile)
                        : FileDownloadResultFactory.Create(Response, _storage, nodeFile, download);
                case GetSharedNodeFileContentStatus.SharedFolderNotFound:
                    return this.ApiPublicShareNotFound(
                        _publicShareLookupFailures,
                        token,
                        "File not found.");
                case GetSharedNodeFileContentStatus.FileNotFound:
                    return this.ApiNotFound("File not found.");
                default:
                    throw new ArgumentOutOfRangeException(nameof(result.Status));
            }
        }

        private IActionResult ServeSharedLargePreview(NodeFile nodeFile)
        {
            string previewHashHex = Hasher.ToHexStringHash(nodeFile.FileManifest.LargeFilePreviewHash!);
            EntityTagHeaderValue entityTag = new($"\"sha256-{previewHashHex}\"");
            Response.Headers.ETag = entityTag.ToString();
            Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            if (FileETags.MatchesIfNoneMatchHeader(Request, entityTag))
            {
                return StatusCode(StatusCodes.Status304NotModified);
            }

            Stream previewStream = _storage.GetBlobStream([previewHashHex]);
            return File(previewStream, "image/webp");
        }
    }
}
