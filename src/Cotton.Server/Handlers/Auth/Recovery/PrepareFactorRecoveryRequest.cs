// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Helpers;
using Cotton.Server.Models;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Results;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;

namespace Cotton.Server.Handlers.Auth.Recovery
{
    public record PrepareFactorRecoveryRequest(User User, string RecoveryCode, string Host) : IRequest<ActionResult<FactorRecoverySetup>>;

    public class PrepareFactorRecoveryRequestHandler(CottonDbContext db, IDatabaseIntegrityVerifier integrity,
        SettingsProvider settings, IMemoryCache cache, UserFactors factors) : IRequestHandler<PrepareFactorRecoveryRequest, ActionResult<FactorRecoverySetup>>
    {
        public async Task<ActionResult<FactorRecoverySetup>> Handle(PrepareFactorRecoveryRequest request, CancellationToken ct)
        {
            User user = request.User;
            await using IAsyncDisposable lease = await factors.EnterAsync(user.Id, ct);
            UserRecoveryCode? code = await RecoveryCodeBatch.FindAsync(db, integrity, user.Id, request.RecoveryCode, ct);
            if (code is null)
            {
                return new ApiProblemResult(403, "Invalid sign-in details or recovery code.", "invalid_recovery_proof");
            }

            string baseUrl = await settings.GetPublicBaseUrlAsync(ct);
            TotpSetup setup = TotpHelpers.CreateSetup(Constants.ShortProductName, $"{user.Username}@{request.Host}",
                new Uri(new Uri(baseUrl + "/"), "assets/icons/icon-192.png"));
            string ticket = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            cache.Set((typeof(PendingFactorRecovery), ticket), new PendingFactorRecovery(user.Id, code.Id, user.PasswordPhc, setup),
                TotpEnrollment.PendingOptions(cache, user.Id));
            return new FactorRecoverySetup(ticket, setup);
        }

    }
}
