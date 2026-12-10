// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Services.DatabaseIntegrity;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;

namespace Cotton.Server.Handlers.Auth.Recovery
{
    internal static class RecoveryCodeBatch
    {
        private const int Count = 10;
        private const int EntropyBytes = 16;

        public static async Task<string[]> ReplaceAsync(CottonDbContext database, Guid userId, CancellationToken ct)
        {
            await ClearAsync(database, userId, ct);
            string[] codes = new string[Count];
            for (int index = 0; index < codes.Length; index++)
            {
                byte[] bytes = RandomNumberGenerator.GetBytes(EntropyBytes);
                string hex = Convert.ToHexString(bytes);
                codes[index] = string.Join('-', hex.Chunk(8).Select(group => new string(group)));
                database.UserRecoveryCodes.Add(new UserRecoveryCode { UserId = userId, CodeHash = SHA256.HashData(bytes) });
            }
            return codes;
        }

        public static async Task ClearAsync(CottonDbContext database, Guid userId, CancellationToken ct)
        {
            List<UserRecoveryCode> previous = await database.UserRecoveryCodes.Where(row => row.UserId == userId).ToListAsync(ct);
            database.UserRecoveryCodes.RemoveRange(previous);
        }

        public static async Task<UserRecoveryCode?> FindAsync(CottonDbContext database, IDatabaseIntegrityVerifier integrity,
            Guid userId, string code, CancellationToken ct)
        {
            if (code.Length > 64)
            {
                return null;
            }
            string hex = code.Replace("-", string.Empty, StringComparison.Ordinal).Trim();
            byte[] bytes = new byte[EntropyBytes];
            if (hex.Length != EntropyBytes * 2 || Convert.FromHexString(hex, bytes, out _, out _) != System.Buffers.OperationStatus.Done)
            {
                return null;
            }

            byte[] hash = SHA256.HashData(bytes);
            UserRecoveryCode? row = await database.UserRecoveryCodes.SingleOrDefaultAsync(
                candidate => candidate.UserId == userId && candidate.CodeHash == hash, ct);
            if (row is not null)
            {
                integrity.RequireValid(database, row, "auth.recovery-code");
            }
            return row;
        }
    }
}
