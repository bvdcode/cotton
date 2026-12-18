// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Auth
{
    internal static class FactorEnrollmentUser
    {
        public static async Task<User?> ReadAsync(CottonDbContext db, Guid userId, CancellationToken ct)
        {
            User? tracked = db.Users.Local.FirstOrDefault(user => user.Id == userId);
            if (tracked is null)
            {
                return await db.Users.FindAsync([userId], ct);
            }

            string passwordHash = tracked.PasswordPhc;
            await db.Entry(tracked).ReloadAsync(ct);
            if (db.Entry(tracked).State == EntityState.Detached || tracked.PasswordPhc != passwordHash)
            {
                return null;
            }
            return tracked;
        }
    }
}
