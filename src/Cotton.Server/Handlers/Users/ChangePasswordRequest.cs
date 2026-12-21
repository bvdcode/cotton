// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Localization;
using Cotton.Server.Abstractions;
using Cotton.Server.Extensions;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Abstractions;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.Extensions.Caching.Memory;

namespace Cotton.Server.Handlers.Users
{
    public class ChangePasswordRequest(Guid userId, string oldPassword, string newPassword) : IRequest
    {
        public Guid UserId { get; } = userId;

        public string OldPassword { get; } = oldPassword;

        public string NewPassword { get; } = newPassword;
    }

    public class ChangePasswordRequestHandler(
        CottonDbContext _dbContext,
        IPasswordHashService _hasher,
        RefreshTokenRevocationService _refreshTokenRevocations,
        IDatabaseIntegrityVerifier _integrity,
        UserFactors _factors,
        RecentFactorProof _proofs,
        IMemoryCache _cache,
        SessionRevocationNotifier _sessionRevocationNotifier,
        INotificationsProvider _notifications,
        SettingsProvider _settings,
        ILogger<ChangePasswordRequestHandler> _logger) : IRequestHandler<ChangePasswordRequest>
    {
        public async Task Handle(ChangePasswordRequest request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.OldPassword))
            {
                throw new BadRequestException<User>("Old password is required");
            }

            if (string.IsNullOrWhiteSpace(request.NewPassword))
            {
                throw new BadRequestException<User>("New password is required");
            }

            User user = await _dbContext.Users.FindAsync([request.UserId], cancellationToken)
                ?? throw new EntityNotFoundException<User>("Current user not found.");

            if (!_hasher.Verify(request.OldPassword, user.PasswordPhc))
            {
                throw new BadRequestException<User>("Old password is incorrect");
            }

            PasswordChangeTransaction transaction = new(
                _dbContext, _refreshTokenRevocations, _integrity, _factors, _proofs, _cache);
            RefreshTokenRevocationResult revocation = await transaction.ApplyAsync(
                user, _hasher.Hash(request.NewPassword), reset: false, cancellationToken);

            await _sessionRevocationNotifier.NotifyRevokedAsync(
                user.Id,
                revocation.SessionIds,
                CancellationToken.None);
            await _notifications.SendSecurityEmailAsync(
                _settings,
                _logger,
                user.Id,
                NotificationTemplates.PasswordChangedTitle,
                NotificationTemplates.PasswordChangedContent,
                DateTime.UtcNow);
        }
    }
}
