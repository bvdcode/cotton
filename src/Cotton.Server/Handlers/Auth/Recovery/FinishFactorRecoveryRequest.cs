// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Crypto;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Abstractions;
using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Cotton.Server.Helpers;
using Cotton.Server.Models.Results;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using System.ComponentModel.DataAnnotations;

namespace Cotton.Server.Handlers.Auth.Recovery
{
    public record FinishFactorRecoveryRequest([Required, MaxLength(64)] string Ticket, [Required, MaxLength(6)] string TwoFactorCode)
        : IRequest<ActionResult>;

    public class FinishFactorRecoveryRequestHandler(CottonDbContext db, IMemoryCache cache, IStreamCipher cipher,
        IDatabaseIntegrityVerifier integrity, TwoFactorEnrollmentCache enrollment, RecentFactorProof proof,
        INotificationsProvider notifications,
        SettingsProvider settings, ILogger<FinishFactorRecoveryRequestHandler> logger)
        : IRequestHandler<FinishFactorRecoveryRequest, ActionResult>
    {
        public async Task<ActionResult> Handle(FinishFactorRecoveryRequest request, CancellationToken ct)
        {
            (Type, string) key = (typeof(PendingFactorRecovery), request.Ticket);
            if (!cache.TryGetValue(key, out PendingFactorRecovery? pending) || pending is null)
            {
                return Expired();
            }
            await using (IAsyncDisposable lease = await TotpEnrollment.EnterAsync(pending.UserId, ct))
            {
                if (cache.Get<PendingFactorRecovery>(key) != pending)
                {
                    return Expired();
                }

                ActionResult? failure = await ReplaceAsync(pending, request.TwoFactorCode, ct);
                if (failure is not null)
                {
                    return failure;
                }
            }
            await notifications.SendOtpRecoveredAsync(settings, logger, pending.UserId);
            return new NoContentResult();
        }

        private async Task<ActionResult?> ReplaceAsync(PendingFactorRecovery pending, string codeValue, CancellationToken ct)
        {
            if (!TotpHelpers.VerifyCode(pending.Setup.SecretBase32, codeValue))
            {
                return new ApiProblemResult(403, "Invalid authenticator code.", "invalid_totp");
            }

            UserRecoveryCode? code = await db.UserRecoveryCodes.Include(row => row.User)
                .SingleOrDefaultAsync(row => row.Id == pending.CodeId && row.UserId == pending.UserId, ct);
            if (code is null)
            {
                return Expired();
            }
            integrity.RequireValid(db, code, "auth.consume-recovery-code");
            User user = code.User;
            integrity.RequireValid(db, user, "auth.replace-factor");
            if (user.PasswordPhc != pending.PasswordHash)
            {
                return Expired();
            }

            db.UserRecoveryCodes.Remove(code);
            user.TotpSecretEncrypted = await cipher.EncryptStringAsync(pending.Setup.SecretBase32, cancellationToken: ct);
            user.IsTotpEnabled = true;
            user.TotpEnabledAt = DateTime.UtcNow;
            user.TotpFailedAttempts = 0;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException ex) when (ex.Entries.All(entry => entry.Entity is User or UserRecoveryCode))
            {
                logger.LogInformation("Account or recovery code changed during factor recovery for user {UserId}.", pending.UserId);
                return Expired();
            }

            proof.Invalidate(user.Id);
            TotpEnrollment.InvalidateAll(cache, user.Id);
            await enrollment.InvalidateAsync(user.Id);
            return null;
        }

        private static ApiProblemResult Expired() => new(409, "Start factor recovery again.", "factor_recovery_expired");
    }
}
