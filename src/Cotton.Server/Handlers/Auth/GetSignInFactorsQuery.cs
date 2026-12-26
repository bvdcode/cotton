// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Models.Dto;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Auth
{
    public record GetSignInFactorsQuery : IRequest<SignInFactorsDto>;

    public class GetSignInFactorsQueryHandler(SignInFactorChallenge challenge, CottonDbContext db)
        : IRequestHandler<GetSignInFactorsQuery, SignInFactorsDto>, IRequestHandler<GetUnenrolledSignInQuery, (Guid UserId, string AttemptId)?>
    {
        public async Task<SignInFactorsDto> Handle(GetSignInFactorsQuery query, CancellationToken ct)
        {
            (PendingFactorSignIn pending, User user) = await challenge.ReadAsync(ct);
            return new SignInFactorsDto(user.Username, pending.ReturnUrl, user.IsTotpEnabled, await HasPasskeyAsync(user.Id, ct));
        }

        public async Task<(Guid UserId, string AttemptId)?> Handle(GetUnenrolledSignInQuery query, CancellationToken ct)
        {
            (PendingFactorSignIn pending, User user) = await challenge.ReadAsync(ct);
            if (user.IsTotpEnabled || await HasPasskeyAsync(user.Id, ct))
            {
                return null;
            }
            return (user.Id, pending.AttemptId);
        }

        private Task<bool> HasPasskeyAsync(Guid userId, CancellationToken ct) =>
            db.UserPasskeyCredentials.AnyAsync(key => key.UserId == userId, ct);
    }
}
