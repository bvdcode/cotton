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
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Abstractions;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace Cotton.Server.Handlers.Users
{
    public class ConfirmPasswordResetRequest(string token, string newPassword) : IRequest
    {
        /// <summary>
        /// Gets the opaque token.
        /// </summary>
        public string Token { get; } = token;

        public string NewPassword { get; } = newPassword;
    }

    public class ConfirmPasswordResetRequestHandler(
        CottonDbContext _dbContext,
        IPasswordHashService _hasher,
        RefreshTokenRevocationService _refreshTokenRevocations,
        SessionRevocationNotifier _sessionRevocationNotifier,
        IDatabaseIntegrityVerifier _integrity,
        INotificationsProvider _notifications,
        SettingsProvider _settings,
        InstanceAuthenticationPolicy _policy,
        ILogger<ConfirmPasswordResetRequestHandler> _logger) : IRequestHandler<ConfirmPasswordResetRequest>
    {
        private static readonly TimeSpan TokenExpiration = TimeSpan.FromHours(1);

        public async Task Handle(ConfirmPasswordResetRequest request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.Token))
            {
                throw new BadRequestException<User>("Token is required");
            }

            if (string.IsNullOrWhiteSpace(request.NewPassword))
            {
                throw new BadRequestException<User>("New password is required");
            }

            string tokenHash = AuthSessionIssuer.HashRefreshToken(request.Token);
            User user = await _dbContext.Users
                .FirstOrDefaultAsync(x => x.PasswordResetToken == tokenHash, cancellationToken)
                ?? throw new BadRequestException<User>("Invalid or expired token");
            _integrity.RequireValid(_dbContext, user, "user.password-reset");

            if (user.PasswordResetTokenSentAt is null ||
                DateTime.UtcNow - user.PasswordResetTokenSentAt.Value > TokenExpiration)
            {
                user.PasswordResetToken = null;
                user.PasswordResetTokenSentAt = null;
                await _dbContext.SaveChangesAsync(cancellationToken);
                throw new BadRequestException<User>("Token has expired");
            }

            await using IDbContextTransaction tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

            user.PasswordPhc = _hasher.Hash(request.NewPassword);
            user.PasswordResetToken = null;
            user.PasswordResetTokenSentAt = null;

            if (await _policy.GetAsync(cancellationToken) == AuthenticationPolicy.Optional)
            {
                user.IsTotpEnabled = false;
                user.TotpSecretEncrypted = null;
                user.TotpEnabledAt = null;
            }
            user.TotpFailedAttempts = 0;

            await _dbContext.SaveChangesAsync(cancellationToken);

            RefreshTokenRevocationResult revocation = await _refreshTokenRevocations.RevokeUserSessionsAsync(
                user.Id,
                DateTime.UtcNow,
                cancellationToken);

            await tx.CommitAsync(cancellationToken);

            await _sessionRevocationNotifier.NotifyRevokedAsync(
                user.Id,
                revocation.SessionIds,
                CancellationToken.None);
            await _notifications.SendSecurityEmailAsync(
                _settings,
                _logger,
                user.Id,
                NotificationTemplates.PasswordResetCompletedTitle,
                NotificationTemplates.PasswordResetCompletedContent,
                DateTime.UtcNow);
        }
    }
}
