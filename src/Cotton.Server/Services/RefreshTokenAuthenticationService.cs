// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Models.Results;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.EntityFrameworkCore.Database;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Services
{
    public class RefreshTokenAuthenticationService(
        CottonDbContext _dbContext,
        IDatabaseIntegrityVerifier _integrity)
    {
        public async Task<(ExtendedRefreshToken? Token, User? User, ApiProblemResult? Error)> AuthenticateAsync(
            string? refreshToken,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(refreshToken))
            {
                return (null, null, new ApiProblemResult(StatusCodes.Status404NotFound,
                    "Refresh token was not provided.", "not_found"));
            }

            string refreshTokenHash = AuthSessionIssuer.HashRefreshToken(refreshToken);
            ExtendedRefreshToken? dbToken = await _dbContext.RefreshTokens
                .FirstOrDefaultAsync(x => x.Token == refreshTokenHash, cancellationToken);
            if (dbToken is null || dbToken.RevokedAt is not null)
            {
                return (null, null, new ApiProblemResult(StatusCodes.Status404NotFound,
                    "Refresh token not found or revoked.", "not_found"));
            }

            _integrity.RequireValid(_dbContext, dbToken, "auth.refresh-token");
            User? user = await _dbContext.Users.FindAsync([dbToken.UserId], cancellationToken);
            if (user is null)
            {
                return (null, null, new ApiProblemResult(StatusCodes.Status404NotFound,
                    "Refresh token user not found.", "not_found"));
            }

            _integrity.RequireValid(_dbContext, user, "auth.refresh-user");
            return (dbToken, user, null);
        }
    }
}
