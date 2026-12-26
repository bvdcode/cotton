// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Server.Models.Results;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Cotton.Server.Handlers.Auth
{
    internal static class FactorEnrollmentConflict
    {
        public static bool IsConcurrentUpdate(Exception exception) =>
            exception is DbUpdateConcurrencyException
            || exception.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure };

        public static ApiProblemResult FactorsChanged() =>
            new(StatusCodes.Status409Conflict, "Sign-in factors changed. Try again.", "sign_in_factors_changed");
    }
}
