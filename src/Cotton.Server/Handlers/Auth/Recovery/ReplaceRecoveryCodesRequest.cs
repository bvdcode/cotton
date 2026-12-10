// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Models.Results;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace Cotton.Server.Handlers.Auth.Recovery
{
    public record ReplaceRecoveryCodesRequest(Guid UserId, string? SessionId) : IRequest<ActionResult<string[]>>;

    public class ReplaceRecoveryCodesRequestHandler(CottonDbContext db, RecentFactorProof proof,
        IDatabaseIntegrityVerifier integrity, ILogger<ReplaceRecoveryCodesRequestHandler> logger)
        : IRequestHandler<ReplaceRecoveryCodesRequest, ActionResult<string[]>>
    {
        public async Task<ActionResult<string[]>> Handle(ReplaceRecoveryCodesRequest request, CancellationToken ct)
        {
            if (!proof.Has(request.UserId, request.SessionId))
            {
                return new ApiProblemResult(403, "Sign in again with an authenticator or passkey.", "recent_factor_required");
            }

            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            try
            {
                User user = await db.Users.SingleAsync(item => item.Id == request.UserId, ct);
                integrity.RequireValid(db, user, "auth.reissue-recovery-codes");
                if (!user.IsTotpEnabled && !await db.UserPasskeyCredentials.AnyAsync(item => item.UserId == user.Id, ct))
                {
                    return new ApiProblemResult(409, "Set up a sign-in factor first.", "factor_required");
                }

                string[] codes = await RecoveryCodeBatch.ReplaceAsync(db, user.Id, ct);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return codes;
            }
            catch (Exception ex) when (ex is DbUpdateConcurrencyException
                || ex.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure })
            {
                logger.LogInformation("Concurrent recovery-code replacement for user {UserId}.", request.UserId);
                return new ApiProblemResult(409, "Recovery codes changed. Try again.", "recovery_codes_changed");
            }
        }
    }
}
