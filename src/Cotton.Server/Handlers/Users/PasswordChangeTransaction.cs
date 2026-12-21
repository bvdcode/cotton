// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.AspNetCore.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL;
using System.Data;

namespace Cotton.Server.Handlers.Users
{
    internal class PasswordChangeTransaction(CottonDbContext db, RefreshTokenRevocationService revocations,
        IDatabaseIntegrityVerifier integrity, UserFactors factors, RecentFactorProof proofs, IMemoryCache cache)
        : NpgsqlRetryingExecutionStrategy(db)
    {
        protected override bool ShouldRetryOn(Exception? exception) =>
            exception?.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure };

        public Task<RefreshTokenRevocationResult> ApplyAsync(User original, string newHash, bool reset, CancellationToken ct)
        {
            return this.ExecuteAsync(async cancellationToken =>
            {
                db.ChangeTracker.Clear();
                await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                User? user = await db.Users.SingleOrDefaultAsync(row => row.Id == original.Id, cancellationToken);
                if (user is null || user.PasswordPhc != original.PasswordPhc ||
                    (reset && (user.PasswordResetToken is null || user.PasswordResetToken != original.PasswordResetToken)))
                {
                    throw new BadRequestException<User>("Account changed. Start the password change again.");
                }
                integrity.RequireValid(db, user, "user.password-change");
                user.PasswordPhc = newHash;
                if (reset)
                {
                    user.PasswordResetToken = null;
                    user.PasswordResetTokenSentAt = null;
                    user.IsTotpEnabled = false;
                    user.TotpSecretEncrypted = null;
                    user.TotpEnabledAt = null;
                    user.TotpFailedAttempts = 0;
                }
                await db.SaveChangesAsync(cancellationToken);
                if (reset)
                {
                    factors.InvalidateEnrollment(user.Id);
                    proofs.Invalidate(user.Id);
                    TotpEnrollment.InvalidateAll(cache, user.Id);
                }
                RefreshTokenRevocationResult result = await revocations.RevokeUserSessionsAsync(user.Id, DateTime.UtcNow, cancellationToken);
                await tx.CommitAsync(cancellationToken);
                return result;
            }, ct);
        }
    }
}
