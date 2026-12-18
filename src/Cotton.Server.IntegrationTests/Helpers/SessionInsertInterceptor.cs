// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using EasyExtensions.EntityFrameworkCore.Database;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Cotton.Server.IntegrationTests.Helpers
{
    internal class SessionInsertInterceptor(Func<CancellationToken, Task> beforeInsert) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<ExtendedRefreshToken>().Any(row => row.State == EntityState.Added) == true)
            {
                await beforeInsert(cancellationToken);
            }
            return result;
        }
    }
}
