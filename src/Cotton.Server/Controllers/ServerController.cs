// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models.Enums;
using Cotton.Models;
using Cotton.Server.Handlers.Server;
using Cotton.Server.Jobs;
using Cotton.Server.Models.Dto;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using EasyExtensions.AspNetCore.Extensions;
using EasyExtensions.Mediator;
using EasyExtensions.Models.Enums;
using EasyExtensions.Quartz.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Quartz;

namespace Cotton.Server.Controllers
{
    [ApiController]
    [Route(Routes.V1.Server)]
    public class ServerController(
        IMediator _mediator,
        SettingsProvider _settings,
        ISchedulerFactory _scheduler,
        SecurityDiagnosticsService _securityDiagnostics) : ControllerBase
    {
        [HttpPost("emergency-shutdown")]
        [Authorize(Roles = nameof(UserRole.Admin))]
        public async Task<IActionResult> EmergencyShutdown(CancellationToken cancellationToken)
        {
            await _mediator.Send(new EmergencyShutdownRequest(), cancellationToken);
            return Ok();
        }

        [HttpGet("info")]
        public async Task<IActionResult> GetServerInfo()
        {
            ServerSettingsSnapshot settings = _settings.GetServerSettings();
            bool serverHasUsers = await _settings.ServerHasUsersAsync();
            return Ok(new PublicServerInfo()
            {
                InstanceIdHash = settings.GetInstanceIdHash(),
                RequireTwoFactor = settings.AuthenticationPolicy != AuthenticationPolicy.Optional,
                ExemptOpenIdFromTwoFactor = settings.AuthenticationPolicy == AuthenticationPolicy.RequireTwoFactorExceptOpenId,
                CanCreateInitialAdmin = !Constants.IsPublicInstance && !serverHasUsers,
                IsPublicInstance = Constants.IsPublicInstance,
                Product = Constants.ProductName,
            });
        }

        [HttpGet("security/status")]
        [Authorize(Roles = nameof(UserRole.Admin))]
        public async Task<IActionResult> GetSecurityDiagnostics(CancellationToken cancellationToken)
        {
            SecurityDiagnosticsDto snapshot = await _securityDiagnostics.GetSnapshotAsync(cancellationToken);
            return Ok(snapshot);
        }

        [HttpPatch("database-backup/trigger")]
        [Authorize(Roles = nameof(UserRole.Admin))]
        public async Task<IActionResult> TriggerDatabaseBackup(CancellationToken cancellationToken)
        {
            LatestDatabaseBackupDto result = await _mediator.Send(new CreateDatabaseBackupRequest(), cancellationToken);
            return Ok(result);
        }

        [HttpGet("database/extensions/vector")]
        [Authorize(Roles = nameof(UserRole.Admin))]
        public async Task<IActionResult> GetVectorExtensionStatus(CancellationToken cancellationToken)
        {
            VectorExtensionStatusDto status = await _mediator.Send(new GetVectorExtensionStatusQuery(), cancellationToken);
            return Ok(status);
        }

        [HttpPatch("database/extensions/vector")]
        [Authorize(Roles = nameof(UserRole.Admin))]
        public async Task<IActionResult> EnsureVectorExtension(CancellationToken cancellationToken)
        {
            await _mediator.Send(new EnsureVectorExtensionRequest(), cancellationToken);
            return Accepted();
        }

        [HttpPatch("indexing/trigger")]
        [Authorize(Roles = nameof(UserRole.Admin))]
        public async Task<IActionResult> TriggerFileIndexing()
        {
            await _scheduler.TriggerJobAsync<GenerateFileEmbeddingsJob>();
            return Accepted();
        }

        [HttpPatch("gc/trigger")]
        [Authorize(Roles = nameof(UserRole.Admin))]
        public async Task<IActionResult> TriggerGarbageCollector()
        {
            await _scheduler.TriggerJobAsync<GarbageCollectorJob>();
            return Ok();
        }

        [HttpGet("database-backup/latest")]
        [Authorize(Roles = nameof(UserRole.Admin))]
        public async Task<IActionResult> GetLatestDatabaseBackupInfo(CancellationToken cancellationToken)
        {
            LatestDatabaseBackupDto? result = await _mediator.Send(new GetLatestDatabaseBackupInfoQuery(), cancellationToken);
            if (result is null)
            {
                return this.ApiNotFound("Database backup not found.");
            }

            return Ok(result);
        }

        [HttpGet("gc/chunks/timeline")]
        [Authorize(Roles = nameof(UserRole.Admin))]
        public async Task<IActionResult> GetGcChunksTimeline(
            [FromQuery] DateTime? fromUtc,
            [FromQuery] DateTime? toUtc,
            [FromQuery] string bucket = "hour",
            CancellationToken cancellationToken = default)
        {
            string? timezoneId = Request.Headers["X-Timezone"].FirstOrDefault();
            GcChunkTimelineDto result = await _mediator.Send(
                new GetGcChunksTimelineQuery(fromUtc, toUtc, bucket, timezoneId),
                cancellationToken);
            return Ok(result);
        }
    }
}
