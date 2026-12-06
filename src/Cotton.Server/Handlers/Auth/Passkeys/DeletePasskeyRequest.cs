// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Localization;
using Cotton.Server.Abstractions;
using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Cotton.Server.Providers;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Services.Passkeys;
using EasyExtensions.AspNetCore.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using System.Data;

namespace Cotton.Server.Handlers.Auth.Passkeys
{
    public record DeletePasskeyRequest(Guid UserId, Guid CredentialId) : IRequest;

    public class DeletePasskeyRequestHandler(
        CottonDbContext _dbContext,
        IDatabaseIntegrityVerifier _integrity,
        InstanceAuthenticationPolicy _policy,
        HardwarePasskeyPolicy _hardware,
        SettingsProvider _settings,
        INotificationsProvider _notifications,
        ILogger<DeletePasskeyRequestHandler> _logger)
        : IRequestHandler<DeletePasskeyRequest>
    {
        public async Task Handle(DeletePasskeyRequest command, CancellationToken ct)
        {
            Guid userId = command.UserId;
            Guid credentialId = command.CredentialId;
            await using IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            UserPasskeyCredential credential = await _dbContext.UserPasskeyCredentials
                .Include(x => x.User)
                .FirstOrDefaultAsync(x => x.UserId == userId && x.Id == credentialId, ct)
                ?? throw new EntityNotFoundException<UserPasskeyCredential>("Passkey not found.");
            _integrity.RequireValid(_dbContext, credential, "passkey.delete");

            AuthenticationPolicy mode = await _policy.GetAsync(ct);
            _integrity.RequireValid(_dbContext, credential.User, "passkey.delete-user");
            if (NeedsReplacement(credential, mode) && !await _policy.HasEligiblePasskeyAsync(userId, mode, credentialId, ct))
            {
                throw new BadRequestException<UserPasskeyCredential>("Register another eligible sign-in method before removing this passkey.");
            }

            _dbContext.UserPasskeyCredentials.Remove(credential);
            await _dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            await _notifications.SendSecurityEmailAsync(
                _settings,
                _logger,
                userId,
                NotificationTemplates.PasskeyRemovedTitle,
                NotificationTemplates.PasskeyRemovedContent(PasskeyProtocolMapper.GetAuditName(credential)),
                DateTime.UtcNow);
        }

        private bool NeedsReplacement(UserPasskeyCredential credential, AuthenticationPolicy mode) => mode switch
        {
            AuthenticationPolicy.Optional => false,
            AuthenticationPolicy.RequireTwoFactor => !credential.User.IsTotpEnabled
                || credential.User.TotpSecretEncrypted is null || string.IsNullOrEmpty(credential.User.PasswordPhc),
            AuthenticationPolicy.RequireHardwareKey => _hardware.Accepts(credential),
            _ => throw new InvalidOperationException("Unknown instance authentication policy."),
        };
    }
}
