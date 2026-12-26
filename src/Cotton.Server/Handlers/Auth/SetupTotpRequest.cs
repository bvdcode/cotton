// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Helpers;
using Cotton.Server.Models;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.Extensions.Caching.Memory;

namespace Cotton.Server.Handlers.Auth
{
    public record SetupTotpRequest(TotpEnrollment Enrollment, string? Host) : IRequest<TotpOperationResult>;

    public class SetupTotpRequestHandler(
        CottonDbContext _dbContext,
        IMemoryCache _cache,
        UserFactors factors,
        IDatabaseIntegrityVerifier _integrity,
        SettingsProvider _settings) : IRequestHandler<SetupTotpRequest, TotpOperationResult>
    {
        public async Task<TotpOperationResult> Handle(
            SetupTotpRequest request,
            CancellationToken cancellationToken)
        {
            await using IAsyncDisposable lease = await factors.EnterAsync(request.Enrollment.UserId, cancellationToken);
            User? user = await UserFactors.LoadCurrentUserAsync(_dbContext, request.Enrollment.UserId, cancellationToken);
            if (user is null)
            {
                return new TotpOperationResult(TotpOperationStatus.Unauthorized, "User not found");
            }

            _integrity.RequireValid(_dbContext, user, "auth.setup-totp");
            if (user.IsTotpEnabled)
            {
                return new TotpOperationResult(TotpOperationStatus.Conflict, "TOTP is already enabled for this user");
            }

            string account = string.IsNullOrWhiteSpace(request.Host)
                ? user.Username
                : $"{user.Username}@{request.Host}";
            string publicBaseUrl = await _settings.GetPublicBaseUrlAsync(cancellationToken);
            Uri imageUri = new(
                new Uri(publicBaseUrl + '/', UriKind.Absolute),
                "assets/icons/icon-192.png");
            TotpSetup setup = request.Enrollment.Begin(_cache, () =>
                TotpHelpers.CreateSetup(Constants.ShortProductName, account, imageUri));
            return new TotpOperationResult(TotpOperationStatus.Success, Setup: setup);
        }
    }
}
