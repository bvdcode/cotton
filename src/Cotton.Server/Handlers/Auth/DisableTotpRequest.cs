// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Server.Handlers.Auth.Recovery;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore;
using System.Data;
using Cotton.Database.Models;
using Cotton.Server.Abstractions;
using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Abstractions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.Extensions.Caching.Memory;
using System.Net;

namespace Cotton.Server.Handlers.Auth
{
    public record DisableTotpRequest(
        Guid UserId,
        string? SessionId,
        string? Password,
        IPAddress ClientIpAddress,
        string UserAgent) : IRequest<TotpOperationResult>;

    public class DisableTotpRequestHandler(
        CottonDbContext _dbContext,
        IPasswordHashService _hasher,
        IDatabaseIntegrityVerifier _integrity,
        INotificationsProvider _notifications,
        IGeoLookupService _geoLookup,
        SettingsProvider _settings,
        TwoFactorEnrollmentCache _enrollment,
        RecentFactorProof _proof,
        IMemoryCache _cache,
        ILogger<DisableTotpRequestHandler> _logger) : IRequestHandler<DisableTotpRequest, TotpOperationResult>
    {
        public async Task<TotpOperationResult> Handle(
            DisableTotpRequest request,
            CancellationToken cancellationToken)
        {
            TotpOperationResult result = await DisableAsync(request, cancellationToken);
            if (result.Status == TotpOperationStatus.Success)
            {
                await _notifications.SendOtpDisabledAsync(
                    _geoLookup, _settings, _logger, request.UserId, request.ClientIpAddress, request.UserAgent);
            }
            return result;
        }

        private async Task<TotpOperationResult> DisableAsync(DisableTotpRequest request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.Password))
            {
                return new TotpOperationResult(TotpOperationStatus.BadRequest, "Password is required");
            }

            await using IAsyncDisposable lease = await TotpEnrollment.EnterAsync(request.UserId, cancellationToken);
            if (!_proof.Has(request.UserId, request.SessionId))
            {
                return new TotpOperationResult(TotpOperationStatus.RecentFactorRequired);
            }

            await using IDbContextTransaction tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            User? user = await FactorEnrollmentUser.ReadAsync(_dbContext, request.UserId, cancellationToken);
            if (user is null)
            {
                return new TotpOperationResult(TotpOperationStatus.Unauthorized, "User not found");
            }

            _integrity.RequireValid(_dbContext, user, "auth.disable-totp");
            if (string.IsNullOrEmpty(user.PasswordPhc) || !_hasher.Verify(request.Password, user.PasswordPhc))
            {
                return new TotpOperationResult(TotpOperationStatus.Forbidden, "Invalid password");
            }

            if (!user.IsTotpEnabled)
            {
                return new TotpOperationResult(TotpOperationStatus.Conflict, "TOTP is not enabled for this user");
            }

            if (!await _dbContext.UserPasskeyCredentials.AnyAsync(key => key.UserId == user.Id, cancellationToken))
            {
                await RecoveryCodeBatch.ClearAsync(_dbContext, user.Id, cancellationToken);
            }
            user.IsTotpEnabled = false;
            user.TotpSecretEncrypted = null;
            user.TotpEnabledAt = null;
            user.TotpFailedAttempts = 0;
            await _dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            TotpEnrollment.InvalidateAll(_cache, user.Id);
            _proof.Invalidate(user.Id);
            await _enrollment.InvalidateAsync(user.Id);
            return new TotpOperationResult(TotpOperationStatus.Success);
        }
    }
}
