// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Cotton.Server.Handlers.Files;
using Cotton.Server.Models;
using Cotton.Server.Models.Requests;
using Cotton.Server.Services;
using EasyExtensions.AspNetCore.Extensions;
using EasyExtensions.Mediator;
using Mediana.Core.Memory;
using Microsoft.AspNetCore.Mvc;

namespace Cotton.Server.Controllers
{
    [ApiController]
    public class FileHlsController(
        CottonDbContext _dbContext,
        IMediator _mediator,
        PublicShareLookupFailureLimiter _publicShareLookupFailures,
        ILogger<FileHlsController> _logger) : ControllerBase
    {
        [HttpGet(Routes.V1.Files + "/{nodeFileId:guid}/hls/master.m3u8")]
        public async Task<IActionResult> HlsMasterPlaylistByToken(
            [FromRoute] Guid nodeFileId,
            [FromQuery] FileDownloadCredentials credentials)
        {
            HlsSourceLookup lookup = await ResolveTranscodableSourceAsync(nodeFileId, credentials);
            if (lookup.Failure is not null)
            {
                return lookup.Failure;
            }

            NodeFile nodeFile = lookup.NodeFile!;
            HlsVideoPlan? plan = await GetVideoPlanAsync(nodeFile);
            if (plan is null)
            {
                return UnsupportedVideo();
            }

            string credentialQuery = credentials.ToQueryString();
            string playlistUrl = Routes.V1.Files + $"/{nodeFileId}/hls/playlist.m3u8?{credentialQuery}&quality=";
            HlsManifestBuilder.HlsVariant[] variants = plan.Renditions
                .Select(rendition => new HlsManifestBuilder.HlsVariant(
                    rendition.Name, rendition.Bandwidth, playlistUrl + rendition.Quality))
                .ToArray();
            Response.Headers.CacheControl = "private, no-store, no-transform";
            Response.RegisterDeleteAfterUse(_dbContext, lookup.DownloadToken);
            return Content(
                HlsManifestBuilder.BuildMaster(variants, plan.Renditions.Any(r => r.ResetTransport)),
                HlsManifestBuilder.ContentType,
                System.Text.Encoding.UTF8);
        }

        [HttpGet(Routes.V1.Files + "/{nodeFileId:guid}/hls/playlist.m3u8")]
        public async Task<IActionResult> HlsVodPlaylistByToken(
            [FromRoute] Guid nodeFileId,
            [FromQuery] FileDownloadCredentials credentials,
            [FromQuery] string? quality = null)
        {
            HlsSourceLookup lookup = await ResolveTranscodableSourceAsync(nodeFileId, credentials);
            if (lookup.Failure is not null)
            {
                return lookup.Failure;
            }

            HlsVideoPlan? plan = await GetVideoPlanAsync(lookup.NodeFile!);
            if (plan is null)
            {
                return UnsupportedVideo();
            }

            HlsRenditionPlan? rendition = plan.ResolveRendition(quality);
            if (rendition is null)
            {
                return CottonResult.NotFound("HLS rendition not available.");
            }

            string credentialQuery = credentials.ToQueryString();
            string manifest = HlsManifestBuilder.Build(rendition.Segments,
                segmentIndex => Routes.V1.Files
                    + $"/{nodeFileId}/hls/seg-{segmentIndex}.ts?{credentialQuery}&quality={rendition.Quality}",
                rendition.ResetTransport);

            Response.Headers.CacheControl = "private, no-store, no-transform";
            Response.RegisterDeleteAfterUse(_dbContext, lookup.DownloadToken);
            return Content(manifest, HlsManifestBuilder.ContentType, System.Text.Encoding.UTF8);
        }

        [HttpGet(Routes.V1.Files + "/{nodeFileId:guid}/hls/seg-{segmentIndex:int}.ts")]
        public async Task<IActionResult> HlsSegmentByToken(
            [FromRoute] Guid nodeFileId,
            [FromRoute] int segmentIndex,
            [FromQuery] FileDownloadCredentials credentials,
            [FromQuery] string? quality = null)
        {
            if (segmentIndex < 0)
            {
                return CottonResult.BadRequest("Segment index must be non-negative.");
            }

            HlsSourceLookup lookup = await ResolveTranscodableSourceAsync(nodeFileId, credentials);
            if (lookup.Failure is not null)
            {
                return lookup.Failure;
            }

            NodeFile nodeFile = lookup.NodeFile!;
            HlsVideoPlan? plan = await GetVideoPlanAsync(nodeFile);
            if (plan is null)
            {
                return UnsupportedVideo();
            }

            HlsRenditionPlan? rendition = plan.ResolveRendition(quality);
            if (rendition is null)
            {
                return CottonResult.NotFound("HLS rendition not available.");
            }
            if (segmentIndex >= rendition.Segments.Count)
            {
                return CottonResult.NotFound("Segment index out of range.");
            }

            Response.RegisterDeleteAfterUse(_dbContext, lookup.DownloadToken);
            try
            {
                byte[] bytes = await _mediator.Send(
                    new GetHlsSegmentQuery(nodeFile, plan, rendition, segmentIndex), HttpContext.RequestAborted);
                return ServeHlsSegment(bytes);
            }
            catch (Exception ex) when (IsUnsupportedMedia(ex))
            {
                _logger.LogWarning(ex, "HLS segment {SegmentIndex} is unsupported for node file {NodeFileId}",
                    segmentIndex, nodeFileId);
                return UnsupportedVideo();
            }
        }

        private IActionResult ServeHlsSegment(byte[] bytes)
        {
            Response.Headers.CacheControl = "private, max-age=300";
            Response.Headers.ContentEncoding = "identity";
            return File(bytes, VideoTranscoder.SegmentContentType);
        }

        private async Task<HlsSourceLookup> ResolveTranscodableSourceAsync(
            Guid nodeFileId,
            FileDownloadCredentials credentials)
        {
            if (!credentials.IsValid)
            {
                return new HlsSourceLookup(
                    null,
                    null,
                    this.ApiNotFound("File not found"));
            }

            IActionResult? blocked = this.GetPublicShareLookupBlockRejection(
                _publicShareLookupFailures,
                credentials.Value);
            if (blocked is not null)
            {
                return new HlsSourceLookup(null, null, blocked);
            }

            ResolveHlsSourceResult result = await _mediator.Send(
                new ResolveHlsSourceQuery(nodeFileId, credentials),
                HttpContext.RequestAborted);
            switch (result.Status)
            {
                case ResolveHlsSourceStatus.Success:
                    return new HlsSourceLookup(
                        result.NodeFile,
                        result.DownloadToken,
                        null);
                case ResolveHlsSourceStatus.TokenNotFound:
                    return new HlsSourceLookup(
                        null,
                        null,
                        this.ApiPublicShareNotFound(
                            _publicShareLookupFailures,
                            credentials.Value,
                            "File not found"));
                case ResolveHlsSourceStatus.FileNotFound:
                    return new HlsSourceLookup(
                        null,
                        null,
                        CottonResult.NotFound("File not found"));
                case ResolveHlsSourceStatus.NotTranscodable:
                    return new HlsSourceLookup(
                        null,
                        null,
                        CottonResult.BadRequest(
                            "This file is not eligible for on-the-fly transcoding."));
                default:
                    throw new ArgumentOutOfRangeException(nameof(result.Status));
            }
        }

        private async Task<HlsVideoPlan?> GetVideoPlanAsync(NodeFile nodeFile)
        {
            try
            {
                return await _mediator.Send(new GetHlsVideoPlanQuery(nodeFile), HttpContext.RequestAborted);
            }
            catch (Exception ex) when (IsUnsupportedMedia(ex))
            {
                _logger.LogWarning(ex, "Could not plan HLS segments for node file {NodeFileId}", nodeFile.Id);
                return null;
            }
        }

        private static bool IsUnsupportedMedia(Exception exception) =>
            exception is InvalidDataException or NotSupportedException or MediaMemoryLimitException;

        private static IActionResult UnsupportedVideo() =>
            CottonResult.BadRequest("This video cannot be streamed. Download the original file to play it.");
    }
}
