// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Cotton.Server.Handlers.Files;
using Cotton.Server.Models;
using Cotton.Server.Models.Requests;
using Cotton.Server.Services.Streaming;
using EasyExtensions.AspNetCore.Extensions;
using EasyExtensions.Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Cotton.Server.Controllers
{
    [ApiController]
    public class FileHlsController(
        HlsPlaybackTokenService _playbackTokens,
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

            string credentialQuery = GetPlaybackQuery(lookup, credentials);
            string playlistUrl = Routes.V1.Files + $"/{nodeFileId}/hls/playlist.m3u8?{credentialQuery}&quality=";
            Response.Headers.CacheControl = "private, no-store, no-transform";
            string manifest = plan.BuildMasterPlaylist(quality => playlistUrl + quality);
            return await CompletePlaybackAsync(lookup, Content(manifest, HlsPlayback.PlaylistContentType, System.Text.Encoding.UTF8));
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

            string credentialQuery = GetPlaybackQuery(lookup, credentials);
            string manifest;
            try
            {
                manifest = await _mediator.Send(new GetHlsPlaylistQuery(lookup.NodeFile!, rendition,
                    index => Routes.V1.Files + $"/{nodeFileId}/hls/seg-{index}.ts?{credentialQuery}&quality={rendition.Quality}"),
                    HttpContext.RequestAborted);
            }
            catch (Exception ex) when (HlsPlayback.IsUnsupportedMedia(ex))
            {
                _logger.LogWarning(ex, "Could not prepare HLS playlist for node file {NodeFileId}", nodeFileId);
                return UnsupportedVideo();
            }

            Response.Headers.CacheControl = "private, no-store, no-transform";
            return await CompletePlaybackAsync(lookup, Content(manifest, HlsPlayback.PlaylistContentType, System.Text.Encoding.UTF8));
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
            if (segmentIndex >= plan.SegmentCount)
            {
                return CottonResult.NotFound("Segment index out of range.");
            }

            try
            {
                byte[] bytes = await _mediator.Send(
                    new GetHlsSegmentQuery(nodeFile, plan, rendition, segmentIndex), HttpContext.RequestAborted);
                return await CompletePlaybackAsync(lookup, ServeHlsSegment(bytes));
            }
            catch (Exception ex) when (HlsPlayback.IsUnsupportedMedia(ex))
            {
                _logger.LogWarning(ex, "HLS segment {SegmentIndex} is unsupported for node file {NodeFileId}",
                    segmentIndex, nodeFileId);
                return UnsupportedVideo();
            }
        }

        private string GetPlaybackQuery(HlsSourceLookup lookup, FileDownloadCredentials credentials)
        {
            if (lookup.DownloadToken is { DeleteAfterUse: true } share)
            {
                credentials = new FileDownloadCredentials
                {
                    DownloadToken = _playbackTokens.Create(share, lookup.NodeFile!.FileManifestId)
                };
            }
            return credentials.ToQueryString();
        }

        private async Task<IActionResult> CompletePlaybackAsync(HlsSourceLookup lookup, IActionResult result)
        {
            if (lookup.DownloadToken is { DeleteAfterUse: true } share
                && !await _mediator.Send(new ConsumeHlsShareCommand(share), HttpContext.RequestAborted))
            {
                return this.ApiNotFound("File not found");
            }
            return result;
        }

        private IActionResult ServeHlsSegment(byte[] bytes)
        {
            Response.Headers.CacheControl = "private, max-age=300";
            Response.Headers.ContentEncoding = "identity";
            return File(bytes, HlsPlayback.SegmentContentType);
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
            catch (Exception ex) when (HlsPlayback.IsUnsupportedMedia(ex))
            {
                _logger.LogWarning(ex, "Could not plan HLS segments for node file {NodeFileId}", nodeFile.Id);
                return null;
            }
        }

        private static IActionResult UnsupportedVideo() =>
            CottonResult.BadRequest("This video cannot be streamed. Download the original file to play it.");
    }
}
