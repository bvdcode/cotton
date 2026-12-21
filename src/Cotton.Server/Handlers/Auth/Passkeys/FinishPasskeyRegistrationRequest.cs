// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Server.Handlers.Auth.Recovery;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
using Cotton.Database.Models;
using Cotton.Localization;
using Cotton.Server.Abstractions;
using Cotton.Server.Auth;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Extensions;
using Cotton.Server.Models.Dto;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.Passkeys;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Passkeys;
using EasyExtensions.Passkeys.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Auth.Passkeys
{
    public record FinishPasskeyRegistrationRequest(
        Guid UserId,
        FinishPasskeyRegistrationRequestDto Credential,
        bool FirstFactorOnly = false,
        string? SessionId = null) : IRequest<ActionResult<PasskeyCredentialDto>>;

    public class FinishPasskeyRegistrationRequestHandler(
        CottonDbContext _dbContext,
        IMemoryCache _cache,
        IPasskeyServerFactory _factory,
        SettingsProvider _settings,
        TwoFactorEnrollmentCache _enrollment,
        RecentFactorProof _proof,
        INotificationsProvider _notifications,
        IDatabaseIntegrityVerifier _integrity,
        ILogger<FinishPasskeyRegistrationRequestHandler> _logger)
        : IRequestHandler<FinishPasskeyRegistrationRequest, ActionResult<PasskeyCredentialDto>>
    {
        private async Task<UserPasskeyCredential> VerifyCredentialAsync(
            Guid userId, FinishPasskeyRegistrationRequestDto request, CancellationToken ct)
        {
            if (!_cache.TryGetValue(PasskeyChallenges.RegistrationCacheKey(request.RequestId), out PasskeyRegistrationState? state)
                || state is null
                || state.UserId != userId)
            {
                throw new BadRequestException<UserPasskeyCredential>("Passkey registration request has expired");
            }

            _cache.Remove(PasskeyChallenges.RegistrationCacheKey(request.RequestId));
            IPasskeyServer server = await _factory.CreateAsync(ct);
            RegistrationResult result;
            try
            {
                RegistrationResponse attestation = PasskeyProtocolMapper.ToAttestationResponse(request.Credential);
                result = server.VerifyRegistration(attestation, state.Options);
            }
            catch (Exception ex) when (PasskeyVerificationErrors.IsInvalidResponse(ex))
            {
                _logger.LogWarning(ex, "Passkey registration verification failed for user {UserId}.", userId);
                throw new BadRequestException<UserPasskeyCredential>("Passkey registration could not be verified");
            }

            if (await _dbContext.UserPasskeyCredentials.AnyAsync(x => x.CredentialId == result.CredentialId, ct))
            {
                throw new BadRequestException<UserPasskeyCredential>("Passkey is already registered");
            }

            string[] transports = PasskeyProtocolMapper.NormalizeTransports(result.Transports);
            return new UserPasskeyCredential
            {
                UserId = userId,
                CredentialId = result.CredentialId,
                PublicKey = result.CosePublicKey,
                UserHandle = result.UserHandle,
                SignatureCounter = result.SignatureCounter,
                Label = PasskeyLabelNormalizer.Normalize(request.Label ?? state.Label),
                Transports = transports,
                AaGuid = result.AaGuid,
                IsBackupEligible = result.IsBackupEligible,
                IsBackedUp = result.IsBackedUp,
                AttestationFormat = result.AttestationFormat
            };
        }

        public async Task<ActionResult<PasskeyCredentialDto>> Handle(FinishPasskeyRegistrationRequest command, CancellationToken ct)
        {
            Guid userId = command.UserId;
            UserPasskeyCredential credential;
            string[]? codes;
            try
            {
                await using IAsyncDisposable lease = await TotpEnrollment.EnterAsync(userId, ct);
                if (!command.FirstFactorOnly && !_proof.Has(userId, command.SessionId))
                {
                    return RequireFactorProofAttribute.ProofRequired();
                }

                credential = await VerifyCredentialAsync(userId, command.Credential, ct);
                await using IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                User user = await FactorEnrollmentUser.ReadAsync(_dbContext, userId, ct)
                    ?? throw new SignInFactorExpiredException();
                _integrity.RequireValid(_dbContext, user, "passkey.registration-user");
                bool firstFactor = !user.IsTotpEnabled
                    && !await _dbContext.UserPasskeyCredentials.AnyAsync(key => key.UserId == userId, ct);
                if (command.FirstFactorOnly && !firstFactor)
                {
                    return FactorEnrollmentConflict.FactorsChanged();
                }
                codes = firstFactor ? await RecoveryCodeBatch.ReplaceAsync(_dbContext, userId, ct) : null;
                await _dbContext.UserPasskeyCredentials.AddAsync(credential, ct);
                await _dbContext.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                await _enrollment.InvalidateAsync(userId);
            }
            catch (Exception ex) when (FactorEnrollmentConflict.IsConcurrentUpdate(ex))
            {
                _logger.LogInformation("Concurrent passkey registration for user {UserId}.", userId);
                return FactorEnrollmentConflict.FactorsChanged();
            }

            await _notifications.SendSecurityEmailAsync(
                _settings,
                _logger,
                userId,
                NotificationTemplates.PasskeyAddedTitle,
                NotificationTemplates.PasskeyAddedContent(PasskeyProtocolMapper.GetAuditName(credential)),
                DateTime.UtcNow);

            PasskeyCredentialDto response = PasskeyProtocolMapper.ToDto(credential);
            response.RecoveryCodes = codes;
            return response;
        }
    }
}
