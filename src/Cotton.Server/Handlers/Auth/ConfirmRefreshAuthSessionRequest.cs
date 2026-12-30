// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Models.Results;
using Cotton.Server.Services;
using EasyExtensions.EntityFrameworkCore.Database;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Cotton.Server.Handlers.Auth
{
    public record ConfirmRefreshAuthSessionRequest(string? RefreshToken) : IRequest<ActionResult>;

    public class ConfirmRefreshAuthSessionRequestHandler(
        RefreshTokenAuthenticationService _authentication,
        RefreshTokenRevocationService _revocations)
        : IRequestHandler<ConfirmRefreshAuthSessionRequest, ActionResult>
    {
        public async Task<ActionResult> Handle(
            ConfirmRefreshAuthSessionRequest request,
            CancellationToken cancellationToken)
        {
            (ExtendedRefreshToken? dbToken, User? _, ApiProblemResult? error) =
                await _authentication.AuthenticateAsync(request.RefreshToken, cancellationToken);
            if (error is not null)
            {
                return error;
            }

            ExtendedRefreshToken currentToken = dbToken!;
            if (string.IsNullOrWhiteSpace(currentToken.SessionId))
            {
                return new NoContentResult();
            }

            await _revocations.RevokeOlderSessionTokensAsync(
                currentToken.UserId,
                currentToken.SessionId,
                currentToken.CreatedAt,
                DateTime.UtcNow,
                cancellationToken);
            return new NoContentResult();
        }
    }
}
