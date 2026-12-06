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
using Cotton.Storage.Abstractions;
using Cotton.Storage.Extensions;
using Cotton.Storage.Pipelines;
using EasyExtensions.AspNetCore.Extensions;
using EasyExtensions.Mediator;
using Mediana.Core.Memory;
using Microsoft.AspNetCore.Mvc;

namespace Cotton.Server.Controllers
{
    [ApiController]
    public class FileHlsController(
        IStoragePipeline _storage,
        CottonDbContext _dbContext,
        VideoTranscoder _videoTranscoder,
        HlsTranscodeCoordinator _hlsTranscodes,
        HlsSegmentCache _segmentCache,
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
            (HlsRendition Rendition, string Name, int Bandwidth)[] profiles =
            [
                (HlsRendition.Source, "Source", 12_000_000),
                (HlsRendition.High, "1080p", 7_000_000),
                (HlsRendition.Medium, "720p", 3_000_000),
                (HlsRendition.Low, "480p", 1_400_000),
            ];
            HlsManifestBuilder.HlsVariant[] variants = profiles
                .Where(profile => HlsRenditionProfile.CanAdvertise(
                    profile.Rendition, plan.FrameRate, nodeFile.FileManifest.Metadata))
                .Select(profile => new HlsManifestBuilder.HlsVariant(profile.Name, profile.Bandwidth,
                    Routes.V1.Files + $"/{nodeFileId}/hls/playlist.m3u8?{credentialQuery}"
                        + $"&quality={profile.Rendition.ToString().ToLowerInvariant()}"))
                .ToArray();
            if (variants.Length == 0)
            {
                return UnsupportedVideo();
            }

            Response.Headers.CacheControl = "private, no-store, no-transform";
            Response.RegisterDeleteAfterUse(_dbContext, lookup.DownloadToken);
            return Content(
                HlsManifestBuilder.BuildMaster(variants),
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

            HlsRendition rendition = HlsRenditionProfile.Parse(quality);
            string credentialQuery = credentials.ToQueryString();
            string qualityName = rendition.ToString().ToLowerInvariant();
            string manifest = HlsManifestBuilder.Build(
                plan.Segments,
                segmentIndex => Routes.V1.Files
                    + $"/{nodeFileId}/hls/seg-{segmentIndex}.ts?{credentialQuery}&quality={qualityName}");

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
            DownloadToken? downloadToken = lookup.DownloadToken;
            HlsRendition rendition = HlsRenditionProfile.Parse(quality);
            string qualityName = rendition.ToString().ToLowerInvariant();
            string cacheKey = HlsSegmentCache.BuildKey(
                nodeFile.FileManifest.Id,
                qualityName,
                segmentIndex);

            if (_segmentCache.TryGet(cacheKey, out byte[]? cachedBytes))
            {
                Response.RegisterDeleteAfterUse(_dbContext, downloadToken);
                return ServeCachedHlsSegment(cachedBytes);
            }

            HlsVideoPlan? plan = await GetVideoPlanAsync(nodeFile);
            if (plan is null)
            {
                return UnsupportedVideo();
            }

            if (segmentIndex >= plan.Segments.Count)
            {
                return CottonResult.NotFound("Segment index out of range.");
            }

            Response.RegisterDeleteAfterUse(_dbContext, downloadToken);

            return await TranscodeHlsSegmentAsync(
                nodeFile,
                nodeFileId,
                segmentIndex,
                cacheKey,
                plan,
                rendition);
        }

        private async Task<IActionResult> TranscodeHlsSegmentAsync(
            NodeFile nodeFile,
            Guid nodeFileId,
            int segmentIndex,
            string cacheKey,
            HlsVideoPlan plan,
            HlsRendition rendition)
        {
            await using IAsyncDisposable segmentLease = await _hlsTranscodes.EnterSegmentAsync(
                cacheKey,
                HttpContext.RequestAborted);
            if (_segmentCache.TryGet(cacheKey, out byte[]? cachedBytes))
            {
                return ServeCachedHlsSegment(cachedBytes);
            }

            Guid manifestId = nodeFile.FileManifest.Id;
            await using IAsyncDisposable manifestLease = await _hlsTranscodes.EnterManifestAsync(
                manifestId, HttpContext.RequestAborted);
            await using IAsyncDisposable transcodeLease = await _hlsTranscodes.EnterTranscodeAsync(
                HttpContext.RequestAborted);
            HlsIndexedInput? input = null;
            try
            {
                input = _segmentCache.TakeIndexedInput(manifestId);
                if (input is null)
                {
                    input = await _videoTranscoder.OpenInputAsync(new HlsByteSource(OpenSource(nodeFile)), HttpContext.RequestAborted);
                }
                else
                {
                    input.Attach(OpenSource(nodeFile));
                }

                byte[] bytes = await _videoTranscoder.TranscodeSegmentAsync(
                    input, plan, segmentIndex, rendition, HttpContext.RequestAborted);
                await input.DetachAsync();
                _segmentCache.Set(cacheKey, bytes);
                _segmentCache.ReturnIndexedInput(manifestId, input);
                input = null;
                return ServeCachedHlsSegment(bytes);
            }
            catch (Exception ex) when (IsUnsupportedMedia(ex))
            {
                _logger.LogWarning(ex, "HLS segment {SegmentIndex} is unsupported for node file {NodeFileId}",
                    segmentIndex, nodeFileId);
                return UnsupportedVideo();
            }
            finally
            {
                if (input is not null)
                {
                    await input.DisposeAsync();
                }
            }
        }

        private IActionResult ServeCachedHlsSegment(byte[] cachedBytes)
        {
            Response.Headers.CacheControl = "private, max-age=300";
            Response.Headers.ContentEncoding = "identity";
            return File(cachedBytes, VideoTranscoder.SegmentContentType);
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

        private Stream OpenSource(NodeFile nodeFile)
        {
            FileManifest manifest = nodeFile.FileManifest;
            string[] uids = manifest.FileManifestChunks.GetChunkHashes();
            PipelineContext context = new()
            {
                FileSizeBytes = manifest.SizeBytes,
                ChunkLengths = manifest.FileManifestChunks.GetChunkLengths(),
            };

            return _storage.GetBlobStream(uids, context);
        }

        private async Task<HlsVideoPlan?> GetVideoPlanAsync(NodeFile nodeFile)
        {
            Guid manifestId = nodeFile.FileManifest.Id;
            if (_segmentCache.TryGetPlan(manifestId, out HlsVideoPlan? cached))
            {
                return cached;
            }

            CancellationToken ct = HttpContext.RequestAborted;
            await using IAsyncDisposable manifestLease = await _hlsTranscodes.EnterManifestAsync(manifestId, ct);
            if (_segmentCache.TryGetPlan(manifestId, out cached))
            {
                return cached;
            }

            await using IAsyncDisposable probeLease = await _hlsTranscodes.EnterProbeAsync(ct);
            HlsIndexedInput? input = null;
            try
            {
                input = await _videoTranscoder.OpenInputAsync(new HlsByteSource(OpenSource(nodeFile)), ct);
                HlsVideoPlan plan = await _videoTranscoder.PlanAsync(input, ct);
                await input.DetachAsync();
                _segmentCache.SetPlan(manifestId, plan);
                _segmentCache.ReturnIndexedInput(manifestId, input);
                input = null;
                return plan;
            }
            catch (Exception ex) when (IsUnsupportedMedia(ex))
            {
                _logger.LogWarning(ex, "Could not plan HLS segments for node file {NodeFileId}", nodeFile.Id);
                return null;
            }
            finally
            {
                if (input is not null)
                {
                    await input.DisposeAsync();
                }
            }
        }

        private static bool IsUnsupportedMedia(Exception exception) =>
            exception is InvalidDataException or NotSupportedException or MediaMemoryLimitException;

        private static IActionResult UnsupportedVideo() =>
            CottonResult.BadRequest("This video cannot be streamed. Download the original file to play it.");
    }
}
