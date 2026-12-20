// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Server.Handlers.Auth.Recovery;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
using Cotton.Database.Models;
using Cotton.Localization;
using Cotton.Server.Abstractions;
using Cotton.Server.Extensions;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Services.Passkeys;
using EasyExtensions.AspNetCore.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Auth.Passkeys
{
    public record DeletePasskeyRequest(Guid UserId, Guid CredentialId) : IRequest<ActionResult>;

    public class DeletePasskeyRequestHandler(
        CottonDbContext _dbContext,
        IDatabaseIntegrityVerifier _integrity,
        SettingsProvider _settings,
        TwoFactorEnrollmentCache _enrollment,
        RecentFactorProof _proof,
        INotificationsProvider _notifications,
        ILogger<DeletePasskeyRequestHandler> _logger)
        : IRequestHandler<DeletePasskeyRequest, ActionResult>
    {
        public async Task<ActionResult> Handle(DeletePasskeyRequest command, CancellationToken ct)
        {
            Guid userId = command.UserId;
            UserPasskeyCredential credential;
            try
            {
                credential = await DeleteAsync(userId, command.CredentialId, ct);
            }
            catch (Exception ex) when (FactorEnrollmentConflict.IsConcurrentUpdate(ex))
            {
                _logger.LogInformation("Concurrent passkey deletion for user {UserId}.", userId);
                return FactorEnrollmentConflict.FactorsChanged();
            }
            _proof.Invalidate(userId);
            await _enrollment.InvalidateAsync(userId);
            await _notifications.SendSecurityEmailAsync(
                _settings,
                _logger,
                userId,
                NotificationTemplates.PasskeyRemovedTitle,
                NotificationTemplates.PasskeyRemovedContent(PasskeyProtocolMapper.GetAuditName(credential)),
                DateTime.UtcNow);
            return new OkResult();
        }

        private async Task<UserPasskeyCredential> DeleteAsync(Guid userId, Guid credentialId, CancellationToken ct)
        {
            await using IDbContextTransaction tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            UserPasskeyCredential credential = await _dbContext.UserPasskeyCredentials
                .FirstOrDefaultAsync(x => x.UserId == userId && x.Id == credentialId, ct)
                ?? throw new EntityNotFoundException<UserPasskeyCredential>("Passkey not found.");
            _integrity.RequireValid(_dbContext, credential, "passkey.delete");

            if (!await _dbContext.Users.AnyAsync(user => user.Id == userId && user.IsTotpEnabled, ct)
                && !await _dbContext.UserPasskeyCredentials.AnyAsync(key => key.UserId == userId && key.Id != credential.Id, ct))
            {
                await RecoveryCodeBatch.ClearAsync(_dbContext, userId, ct);
            }
            _dbContext.UserPasskeyCredentials.Remove(credential);
            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return credential;
        }
    }
}
