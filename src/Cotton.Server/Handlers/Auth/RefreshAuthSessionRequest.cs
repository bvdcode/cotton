// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Auth;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Results;
using Cotton.Server.Services;
using EasyExtensions.EntityFrameworkCore.Database;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Mapster;
using Microsoft.AspNetCore.Mvc;

namespace Cotton.Server.Handlers.Auth
{
    public record RefreshAuthSessionRequest(string? RefreshToken, bool TwoStep = false)
        : IRequest<ActionResult<AuthSessionResponseDto>>;

    public class RefreshAuthSessionRequestHandler(
        CottonDbContext _dbContext,
        AuthSessionIssuer _sessionIssuer,
        RefreshTokenAuthenticationService _authentication)
        : IRequestHandler<RefreshAuthSessionRequest, ActionResult<AuthSessionResponseDto>>
    {
        public async Task<ActionResult<AuthSessionResponseDto>> Handle(
            RefreshAuthSessionRequest request, CancellationToken cancellationToken)
        {
            (ExtendedRefreshToken? dbToken, User? user, ApiProblemResult? error) =
                await _authentication.AuthenticateAsync(request.RefreshToken, cancellationToken);
            if (error is not null)
            {
                return error;
            }

            ExtendedRefreshToken currentToken = dbToken!;
            User currentUser = user!;
            var (newDbToken, accessToken, newRefreshToken) = await _sessionIssuer.RotateSessionAsync(
                currentUser,
                currentToken,
                request.RefreshToken!);
            if (!request.TwoStep || string.IsNullOrWhiteSpace(currentToken.SessionId))
            {
                currentToken.RevokedAt = DateTime.UtcNow;
            }
            await _dbContext.RefreshTokens.AddAsync(newDbToken, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            _sessionIssuer.AddRefreshTokenToCookies(newRefreshToken, currentToken.IsTrusted);
            return new AuthSessionResponseDto
            {
                AccessToken = accessToken,
                RefreshToken = newRefreshToken,
                User = currentUser.Adapt<UserDto>()
            };
        }
    }
}
