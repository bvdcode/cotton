// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Crypto;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Abstractions;
using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Cotton.Server.Handlers.Auth.Recovery;
using Cotton.Server.Helpers;
using Cotton.Server.Models;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;
using System.Data;
using System.Net;

namespace Cotton.Server.Handlers.Auth
{
    public record ConfirmTotpRequest(
        TotpEnrollment Enrollment,
        string? TwoFactorCode,
        IPAddress ClientIpAddress,
        string UserAgent,
        bool FirstFactorOnly = false,
        string? SessionId = null) : IRequest<TotpOperationResult>;

    public class ConfirmTotpRequestHandler(
        CottonDbContext _dbContext,
        IMemoryCache _cache,
        IStreamCipher _crypto,
        IDatabaseIntegrityVerifier _integrity,
        INotificationsProvider _notifications,
        IGeoLookupService _geoLookup,
        SettingsProvider _settings,
        TwoFactorEnrollmentCache _enrollment,
        RecentFactorProof _proof,
        ILogger<ConfirmTotpRequestHandler> _logger) : IRequestHandler<ConfirmTotpRequest, TotpOperationResult>
    {
        public async Task<TotpOperationResult> Handle(
            ConfirmTotpRequest request,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.TwoFactorCode))
            {
                return new TotpOperationResult(
                    TotpOperationStatus.BadRequest,
                    "Two-factor authentication code is required");
            }

            TotpOperationResult result = await CompleteEnrollmentAsync(request, cancellationToken);
            if (result.Status == TotpOperationStatus.Success)
            {
                await _notifications.SendOtpEnabledAsync(
                    _geoLookup, _settings, _logger, request.Enrollment.UserId, request.ClientIpAddress, request.UserAgent);
            }
            return result;
        }

        private async Task<TotpOperationResult> CompleteEnrollmentAsync(ConfirmTotpRequest request, CancellationToken ct)
        {
            await using IAsyncDisposable lease = await TotpEnrollment.EnterAsync(request.Enrollment.UserId, ct);
            if (!request.FirstFactorOnly && !_proof.Has(request.Enrollment.UserId, request.SessionId))
            {
                return new TotpOperationResult(TotpOperationStatus.RecentFactorRequired);
            }

            TotpSetup? setup = request.Enrollment.Read(_cache);
            if (setup is null)
            {
                if (request.Enrollment.HasStarted(_cache))
                {
                    request.Enrollment.Clear(_cache);
                    return new TotpOperationResult(TotpOperationStatus.Conflict, "Sign-in factors changed. Try again.");
                }
                return new TotpOperationResult(TotpOperationStatus.BadRequest, "Start TOTP setup again.");
            }

            TotpOperationResult result;
            try
            {
                result = await ConfirmAsync(request, setup, ct);
            }
            catch (Exception ex) when (FactorEnrollmentConflict.IsConcurrentUpdate(ex))
            {
                _logger.LogInformation("Concurrent TOTP enrollment for user {UserId}.", request.Enrollment.UserId);
                result = new TotpOperationResult(TotpOperationStatus.Conflict, "Sign-in factors changed. Try again.");
            }

            if (result.Status != TotpOperationStatus.Forbidden)
            {
                request.Enrollment.Clear(_cache);
            }
            if (result.Status == TotpOperationStatus.Success)
            {
                TotpEnrollment.InvalidateAll(_cache, request.Enrollment.UserId);
                await _enrollment.InvalidateAsync(request.Enrollment.UserId);
            }
            return result;
        }

        private async Task<TotpOperationResult> ConfirmAsync(ConfirmTotpRequest request, TotpSetup setup, CancellationToken ct)
        {
            await using IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            User? user = await FactorEnrollmentUser.ReadAsync(_dbContext, request.Enrollment.UserId, ct);
            if (user is null)
            {
                return new TotpOperationResult(TotpOperationStatus.Unauthorized, "User not found");
            }

            _integrity.RequireValid(_dbContext, user, "auth.confirm-totp");
            if (user.IsTotpEnabled)
            {
                return new TotpOperationResult(TotpOperationStatus.Conflict, "TOTP is already enabled for this user");
            }

            bool firstFactor = !await _dbContext.UserPasskeyCredentials.AnyAsync(key => key.UserId == user.Id, ct);
            if (request.FirstFactorOnly && !firstFactor)
            {
                return new TotpOperationResult(TotpOperationStatus.Conflict, "Use an existing sign-in factor.");
            }
            if (!TotpHelpers.VerifyCode(setup.SecretBase32, request.TwoFactorCode!))
            {
                return new TotpOperationResult(TotpOperationStatus.Forbidden, "Invalid two-factor authentication code");
            }

            string[]? codes = firstFactor ? await RecoveryCodeBatch.ReplaceAsync(_dbContext, user.Id, ct) : null;
            user.TotpSecretEncrypted = await _crypto.EncryptStringAsync(setup.SecretBase32, cancellationToken: ct);
            user.IsTotpEnabled = true;
            user.TotpEnabledAt = DateTime.UtcNow;
            user.TotpFailedAttempts = 0;
            await _dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new TotpOperationResult(TotpOperationStatus.Success, RecoveryCodes: codes);
        }
    }
}
